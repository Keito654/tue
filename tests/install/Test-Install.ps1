Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$installScriptPath = Join-Path $repoRoot 'install.ps1'
$pwshExe = (Get-Process -Id $PID).Path
$isWinHost = ([System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT)

. $installScriptPath

$passed = 0
$failed = 0
$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("tue-install-tests-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempRoot -Force | Out-Null

function Assert-Equal {
    param(
        $Expected,
        $Actual,
        [string]$Context = 'Value mismatch'
    )
    if ($Expected -cne $Actual) {
        throw "${Context}: expected '$Expected', got '$Actual'"
    }
}

function Assert-True {
    param(
        [bool]$Condition,
        [string]$Message
    )
    if (-not $Condition) {
        throw "Assertion failed: $Message"
    }
}

function Assert-Throws {
    param(
        [scriptblock]$ScriptBlock,
        [string]$Pattern
    )
    $threw = $false
    $message = ''
    try {
        & $ScriptBlock
    } catch {
        $threw = $true
        $message = $_.Exception.Message
    }
    if (-not $threw) {
        throw "Expected script block to throw matching '$Pattern', but it succeeded."
    }
    if ($Pattern -and ($message -notmatch $Pattern)) {
        throw "Expected error matching '$Pattern', got '$message'"
    }
}

function Invoke-TestCase {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][scriptblock]$Body
    )
    try {
        & $Body
        $script:passed++
        Write-Host "PASS $Name"
    } catch {
        $script:failed++
        Write-Host "FAIL $Name"
        Write-Host "  $($_.Exception.Message)"
    }
}

function Start-MockGitHubServer {
    $state = [hashtable]::Synchronized(@{
        Routes   = @{}
        Requests = (New-Object System.Collections.ArrayList)
    })

    $http = $null
    $baseUrl = $null

    for ($attempt = 0; $attempt -lt 5; $attempt++) {
        $probe = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
        $probe.Start()
        $port = ([System.Net.IPEndPoint]$probe.LocalEndpoint).Port
        $probe.Stop()

        $hostsToTry = if ($isWinHost) { @('127.0.0.1', 'localhost') } else { @('127.0.0.1') }
        foreach ($hostName in $hostsToTry) {
            $candidate = New-Object System.Net.HttpListener
            $prefix = "http://${hostName}:${port}/"
            $candidate.Prefixes.Add($prefix)
            try {
                $candidate.Start()
                $http = $candidate
                $baseUrl = "http://${hostName}:${port}"
                break
            } catch {
                $candidate.Close()
            }
        }
        if ($null -ne $http) {
            break
        }
    }

    if ($null -eq $http) {
        throw 'Failed to start local HttpListener for tests.'
    }

    $runspace = [runspacefactory]::CreateRunspace()
    $runspace.Open()
    $ps = [powershell]::Create()
    $ps.Runspace = $runspace
    $null = $ps.AddScript({
        param($listener, $shared)
        while ($listener.IsListening) {
            try {
                $ctx = $listener.GetContext()
            } catch {
                break
            }
            try {
                $reqPath = $ctx.Request.Url.AbsolutePath
                $null = $shared.Requests.Add("$($ctx.Request.HttpMethod) $reqPath")
                $route = $shared.Routes[$reqPath]
                if ($null -eq $route) {
                    $ctx.Response.StatusCode = 404
                    $ctx.Response.ContentLength64 = 0
                } else {
                    $ctx.Response.StatusCode = [int]$route.StatusCode
                    if ($route.ContainsKey('Location') -and $route.Location) {
                        $ctx.Response.RedirectLocation = [string]$route.Location
                    }
                    if ($route.ContainsKey('FilePath') -and $route.FilePath) {
                        $bytes = [System.IO.File]::ReadAllBytes([string]$route.FilePath)
                        $ctx.Response.ContentLength64 = $bytes.Length
                        if ($ctx.Request.HttpMethod -ne 'HEAD' -and $bytes.Length -gt 0) {
                            $ctx.Response.OutputStream.Write($bytes, 0, $bytes.Length)
                        }
                    } elseif ($route.ContainsKey('Body') -and $null -ne $route.Body) {
                        $bytes = [System.Text.Encoding]::UTF8.GetBytes([string]$route.Body)
                        $ctx.Response.ContentLength64 = $bytes.Length
                        if ($ctx.Request.HttpMethod -ne 'HEAD' -and $bytes.Length -gt 0) {
                            $ctx.Response.OutputStream.Write($bytes, 0, $bytes.Length)
                        }
                    } else {
                        $ctx.Response.ContentLength64 = 0
                    }
                }
            } finally {
                try { $ctx.Response.Close() } catch {}
            }
        }
    }).AddArgument($http).AddArgument($state)

    $handle = $ps.BeginInvoke()

    return [pscustomobject]@{
        BaseUrl    = $baseUrl
        Listener   = $http
        State      = $state
        Runspace   = $runspace
        PowerShell = $ps
        Handle     = $handle
    }
}

function Stop-MockGitHubServer {
    param($Server)
    if ($null -eq $Server) {
        return
    }
    try { $Server.Listener.Stop() } catch {}
    try { $Server.Listener.Close() } catch {}
    try { $null = $Server.PowerShell.EndInvoke($Server.Handle) } catch {}
    try { $Server.PowerShell.Dispose() } catch {}
    try { $Server.Runspace.Close() } catch {}
    try { $Server.Runspace.Dispose() } catch {}
}

function Reset-MockServerRoutes {
    param(
        $Server,
        [hashtable]$Routes = @{}
    )
    $Server.State.Routes = $Routes
    $Server.State.Requests.Clear()
}

function New-WindowsStubExecutable {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$ReportedVersion,
        [int]$ExitCode = 0
    )

    $cscCandidates = @(
        'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe',
        'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
    )
    $csc = $cscCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $csc) {
        throw 'Could not locate csc.exe to compile Windows test stub executable.'
    }

    $srcFile = Join-Path $tempRoot ("stub-" + [guid]::NewGuid().ToString('N') + '.cs')
    $code = @"
using System;
class Program {
    static int Main(string[] args) {
        if (args.Length == 1 && args[0] == "--version") {
            Console.WriteLine("tue $ReportedVersion");
            return $ExitCode;
        }
        return 1;
    }
}
"@
    [System.IO.File]::WriteAllText($srcFile, $code, (New-Object System.Text.UTF8Encoding($false)))
    try {
        $output = & $csc -nologo -out:$Path $srcFile 2>&1
        if ($LASTEXITCODE -ne 0) {
            throw "csc.exe failed: $($output -join "`n")"
        }
    } finally {
        Remove-Item -LiteralPath $srcFile -Force -ErrorAction SilentlyContinue
    }
}

function New-RawZipWithEntries {
    param(
        [Parameter(Mandatory)][string]$ZipPath,
        [Parameter(Mandatory)][System.Collections.IDictionary]$Entries
    )

    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem

    $parent = Split-Path -Parent $ZipPath
    if (-not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    if (Test-Path -LiteralPath $ZipPath) {
        Remove-Item -LiteralPath $ZipPath -Force
    }

    $stream = [System.IO.File]::Open($ZipPath, [System.IO.FileMode]::CreateNew)
    try {
        $archive = New-Object System.IO.Compression.ZipArchive($stream, [System.IO.Compression.ZipArchiveMode]::Create, $false)
        try {
            foreach ($key in $Entries.Keys) {
                $entry = $archive.CreateEntry([string]$key)
                $val = $Entries[$key]
                $bytes = if ($val -is [byte[]]) { $val } else { [System.Text.Encoding]::UTF8.GetBytes([string]$val) }
                $es = $entry.Open()
                try {
                    if ($bytes.Length -gt 0) {
                        $es.Write($bytes, 0, $bytes.Length)
                    }
                } finally {
                    $es.Dispose()
                }
            }
        } finally {
            $archive.Dispose()
        }
    } finally {
        $stream.Dispose()
    }
}

function New-TueZipFixture {
    param(
        [Parameter(Mandatory)][string]$OutputDir,
        [Parameter(Mandatory)][string]$Version,
        [string]$ReportedAssemblyVersion,
        [string]$Marker = '',
        [switch]$OmitConpty,
        [switch]$OmitOpenConsole,
        [switch]$CorruptChecksum
    )

    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

    $spec = Resolve-TueVersionSpec -Version $Version
    $reported = if ([string]::IsNullOrWhiteSpace($ReportedAssemblyVersion)) { $spec.AssemblyVersion } else { $ReportedAssemblyVersion }
    $tagMarker = if ([string]::IsNullOrWhiteSpace($Marker)) { $spec.Version } else { $Marker }

    $archiveName = "tue-$($spec.Version)-win-x64.zip"
    $checksumName = "$archiveName.sha256"
    $archivePath = Join-Path $OutputDir $archiveName
    $checksumPath = Join-Path $OutputDir $checksumName

    $entries = [ordered]@{}
    if ($isWinHost) {
        $stubExe = Join-Path $tempRoot ("tue-stub-" + [guid]::NewGuid().ToString('N') + '.exe')
        New-WindowsStubExecutable -Path $stubExe -ReportedVersion $reported
        $entries['tue.exe'] = [System.IO.File]::ReadAllBytes($stubExe)
        Remove-Item -LiteralPath $stubExe -Force -ErrorAction SilentlyContinue
    } else {
        $entries['tue.exe'] = "tue $reported`n"
    }

    if (-not $OmitConpty) {
        $entries['conpty.dll'] = "conpty-payload-$tagMarker"
    }
    if (-not $OmitOpenConsole) {
        $entries['x64/OpenConsole.exe'] = "openconsole-payload-$tagMarker"
    }

    New-RawZipWithEntries -ZipPath $archivePath -Entries $entries

    $hash = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($CorruptChecksum) {
        $hash = ('0' * 64)
    }
    [System.IO.File]::WriteAllText($checksumPath, "$hash  $archiveName`n", (New-Object System.Text.UTF8Encoding($false)))

    return [pscustomobject]@{
        Version      = $spec.Version
        Tag          = $spec.Tag
        ArchiveName  = $archiveName
        ChecksumName = $checksumName
        ArchivePath  = $archivePath
        ChecksumPath = $checksumPath
        Sha256       = $hash
    }
}

function New-FakeGhEnvironment {
    param([Parameter(Mandatory)][string]$BaseDir)

    $shimDir = Join-Path $BaseDir 'gh-shim'
    New-Item -ItemType Directory -Path $shimDir -Force | Out-Null

    $fakeGhScript = Join-Path $shimDir 'fake-gh.ps1'
    $ghBody = @'
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$rawArgs = [System.Environment]::GetCommandLineArgs()
$fileIdx = [Array]::IndexOf($rawArgs, '-File')
$cliArgs = if ($fileIdx -ge 0 -and ($fileIdx + 2) -lt $rawArgs.Length) {
    $rawArgs[($fileIdx + 2)..($rawArgs.Length - 1)]
} else {
    @()
}

if ($env:FAKE_GH_LOG_FILE) {
    $entry = ([pscustomobject]@{ args = @($cliArgs) } | ConvertTo-Json -Compress)
    [System.IO.File]::AppendAllText($env:FAKE_GH_LOG_FILE, "$entry`n")
}

if ($cliArgs.Count -ge 2 -and $cliArgs[0] -eq 'release' -and $cliArgs[1] -eq 'list') {
    $code = if ($env:FAKE_GH_LIST_EXIT) { [int]$env:FAKE_GH_LIST_EXIT } else { 0 }
    if ($code -ne 0) {
        if ($env:FAKE_GH_LIST_STDERR) {
            [Console]::Error.WriteLine($env:FAKE_GH_LIST_STDERR)
        }
        exit $code
    }
    if ($env:FAKE_GH_LIST_STDOUT) {
        [Console]::Out.WriteLine($env:FAKE_GH_LIST_STDOUT)
    }
    exit 0
}

if ($cliArgs.Count -ge 3 -and $cliArgs[0] -eq 'release' -and $cliArgs[1] -eq 'download') {
    $code = if ($env:FAKE_GH_DOWNLOAD_EXIT) { [int]$env:FAKE_GH_DOWNLOAD_EXIT } else { 0 }
    if ($code -ne 0) {
        if ($env:FAKE_GH_DOWNLOAD_STDERR) {
            [Console]::Error.WriteLine($env:FAKE_GH_DOWNLOAD_STDERR)
        }
        exit $code
    }

    $tag = $cliArgs[2]
    $destDir = '.'
    $patterns = New-Object System.Collections.Generic.List[string]
    for ($i = 3; $i -lt $cliArgs.Count; $i++) {
        if ($cliArgs[$i] -eq '--dir' -and ($i + 1) -lt $cliArgs.Count) {
            $destDir = $cliArgs[++$i]
        } elseif ($cliArgs[$i] -eq '--pattern' -and ($i + 1) -lt $cliArgs.Count) {
            $patterns.Add($cliArgs[++$i])
        }
    }

    $sourceDir = Join-Path $env:FAKE_GH_ASSETS_DIR $tag
    if (-not (Test-Path -LiteralPath $sourceDir -PathType Container)) {
        [Console]::Error.WriteLine("release not found: $tag")
        exit 1
    }

    New-Item -ItemType Directory -Path $destDir -Force | Out-Null
    foreach ($pattern in $patterns) {
        $matches = @(Get-ChildItem -LiteralPath $sourceDir -Filter $pattern -File)
        foreach ($file in $matches) {
            Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $destDir $file.Name) -Force
        }
    }
    exit 0
}

[Console]::Error.WriteLine("Unexpected fake-gh args: $($cliArgs -join ' ')")
exit 2
'@

    [System.IO.File]::WriteAllText($fakeGhScript, $ghBody, (New-Object System.Text.UTF8Encoding($false)))

    if ($isWinHost) {
        $cmdPath = Join-Path $shimDir 'gh.cmd'
        $cmdContent = "@`"$pwshExe`" -NoProfile -ExecutionPolicy Bypass -File `"%~dp0fake-gh.ps1`" %*`r`n"
        [System.IO.File]::WriteAllText($cmdPath, $cmdContent, (New-Object System.Text.UTF8Encoding($false)))
    } else {
        $shPath = Join-Path $shimDir 'gh'
        $shContent = "#!/bin/sh`nexec `"$pwshExe`" -NoProfile -File `"`$(dirname `"`$0`")/fake-gh.ps1`" `"`$@`"`n"
        [System.IO.File]::WriteAllText($shPath, $shContent, (New-Object System.Text.UTF8Encoding($false)))
        & chmod +x $shPath
        if ($LASTEXITCODE -ne 0) {
            throw "chmod +x failed for $shPath"
        }
    }

    return $shimDir
}

function Invoke-WithScopedEnv {
    param(
        [Parameter(Mandatory)][hashtable]$Overrides,
        [Parameter(Mandatory)][scriptblock]$Body
    )

    $saved = @{}
    foreach ($key in $Overrides.Keys) {
        $exists = Test-Path -LiteralPath "Env:$key"
        $saved[$key] = [pscustomobject]@{
            Exists = $exists
            Value  = if ($exists) { (Get-Item -LiteralPath "Env:$key").Value } else { $null }
        }
        if ($null -eq $Overrides[$key]) {
            if ($exists) {
                Remove-Item -LiteralPath "Env:$key"
            }
        } else {
            Set-Item -LiteralPath "Env:$key" -Value ([string]$Overrides[$key])
        }
    }

    try {
        & $Body
    } finally {
        foreach ($key in $saved.Keys) {
            if ($saved[$key].Exists) {
                Set-Item -LiteralPath "Env:$key" -Value $saved[$key].Value
            } else {
                if (Test-Path -LiteralPath "Env:$key") {
                    Remove-Item -LiteralPath "Env:$key"
                }
            }
        }
    }
}

function Format-ProcessArgument {
    param(
        [AllowNull()][AllowEmptyString()][string]$Value
    )

    if ($null -eq $Value) {
        $Value = ''
    }

    if ($Value.Length -gt 0 -and $Value -notmatch '[\s"]') {
        return $Value
    }

    $sb = New-Object System.Text.StringBuilder
    $null = $sb.Append([char]34)
    $i = 0
    while ($i -lt $Value.Length) {
        $ch = $Value[$i]
        if ($ch -eq [char]92) {
            $bsCount = 0
            while ($i -lt $Value.Length -and $Value[$i] -eq [char]92) {
                $bsCount++
                $i++
            }
            if ($i -eq $Value.Length) {
                $null = $sb.Append([char]92, $bsCount * 2)
            } elseif ($Value[$i] -eq [char]34) {
                $null = $sb.Append([char]92, $bsCount * 2 + 1)
                $null = $sb.Append([char]34)
                $i++
            } else {
                $null = $sb.Append([char]92, $bsCount)
            }
        } elseif ($ch -eq [char]34) {
            $null = $sb.Append([char]92)
            $null = $sb.Append([char]34)
            $i++
        } else {
            $null = $sb.Append($ch)
            $i++
        }
    }
    $null = $sb.Append([char]34)
    return $sb.ToString()
}

function Invoke-PwshSubprocess {
    param(
        [Parameter(Mandatory)][string[]]$Arguments,
        [hashtable]$EnvVars = @{}
    )

    $effectiveArgs = New-Object System.Collections.Generic.List[string]
    $hasExecutionPolicy = $false
    $stopScanning = $false
    foreach ($arg in $Arguments) {
        if (-not $stopScanning) {
            if ($arg -match '^-e(xecutionpolicy|p)$') {
                $hasExecutionPolicy = $true
            } elseif ($arg -match '^-c(ommand)?$') {
                $stopScanning = $true
            } elseif ($arg -ieq '-File') {
                if ($isWinHost -and (-not $hasExecutionPolicy)) {
                    $effectiveArgs.Add('-ExecutionPolicy')
                    $effectiveArgs.Add('Bypass')
                }
                $stopScanning = $true
            }
        }
        $effectiveArgs.Add($arg)
    }

    $formattedArgs = New-Object System.Collections.Generic.List[string]
    foreach ($arg in $effectiveArgs) {
        $formattedArgs.Add((Format-ProcessArgument -Value $arg))
    }

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $pwshExe
    $psi.Arguments = ($formattedArgs.ToArray() -join ' ')
    $psi.WorkingDirectory = $repoRoot
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.UseShellExecute = $false
    foreach ($key in @('TUE_VERSION', 'TUE_INSTALL_DIR', 'TUE_REPO', 'TUE_GITHUB_URL', 'TUE_NO_MODIFY_PATH')) {
        $null = $psi.Environment.Remove($key)
    }
    foreach ($kv in $EnvVars.GetEnumerator()) {
        if ($null -eq $kv.Value) {
            $null = $psi.Environment.Remove($kv.Key)
        } else {
            $psi.Environment[$kv.Key] = [string]$kv.Value
        }
    }

    $proc = [System.Diagnostics.Process]::Start($psi)
    try {
        $stdoutTask = $proc.StandardOutput.ReadToEndAsync()
        $stderrTask = $proc.StandardError.ReadToEndAsync()
        $proc.WaitForExit()
        $exitCode = $proc.ExitCode
        $stdout = $stdoutTask.GetAwaiter().GetResult()
        $stderr = $stderrTask.GetAwaiter().GetResult()
    } finally {
        $proc.Dispose()
    }

    return [pscustomobject]@{
        ExitCode = $exitCode
        StdOut   = $stdout
        StdErr   = $stderr
    }
}

function Invoke-TestInstall {
    param(
        [hashtable]$Params
    )

    $callParams = @{}
    foreach ($kv in $Params.GetEnumerator()) {
        $callParams[$kv.Key] = $kv.Value
    }
    $callParams['NoModifyPath'] = $true

    if (-not $isWinHost) {
        $callParams['TargetPlatform'] = 'Windows'
        $callParams['TargetArchitecture'] = 'X64'
        $callParams['VersionVerifier'] = {
            param($exePath, $expectedAssemblyVersion)
            $actual = ([System.IO.File]::ReadAllText($exePath)).Trim()
            $expected = "tue $expectedAssemblyVersion"
            if ($actual -cne $expected) {
                throw "Version check failed for '$exePath': expected '$expected', got '$actual'."
            }
        }
    }

    return Invoke-TueInstall @callParams
}

function Assert-NoLeftoverTempDirs {
    param(
        [Parameter(Mandatory)][string]$DirPath
    )

    if (-not (Test-Path -LiteralPath $DirPath -PathType Container)) {
        return
    }
    $leftovers = @(Get-ChildItem -LiteralPath $DirPath -Force -Directory | Where-Object {
        $_.Name -like '.tue-stage-*' -or $_.Name -like '.tue-backup-*'
    })
    Assert-Equal 0 $leftovers.Count "Unexpected leftover stage/backup directories in $DirPath"
}

$server = $null
try {
    Invoke-TestCase 'Get-TueInstallTarget resolves Windows X64 and AMD64 to win-x64' {
        foreach ($arch in @('X64', 'AMD64', 'x86_64')) {
            $target = Get-TueInstallTarget -Platform 'Windows' -Architecture $arch
            Assert-Equal 'win-x64' $target.Rid "Rid for $arch"
            Assert-Equal 'zip' $target.ArchiveFormat "ArchiveFormat for $arch"
            Assert-Equal 'tue.exe' $target.Executable "Executable for $arch"
            Assert-Equal 'conpty.dll,x64/OpenConsole.exe' ($target.RuntimeFiles -join ',') "RuntimeFiles for $arch"
        }
    }

    Invoke-TestCase 'Get-TueInstallTarget rejects Windows Arm64 and X86 with architecture and win-x64' {
        Assert-Throws { Get-TueInstallTarget -Platform 'Windows' -Architecture 'Arm64' } 'Arm64.*win-x64'
        Assert-Throws { Get-TueInstallTarget -Platform 'Windows' -Architecture 'X86' } 'X86.*win-x64'
    }

    Invoke-TestCase 'Get-TueInstallTarget rejects macOS and Linux pointing to install.sh' {
        $expectedPattern = 'curl -sSfL https://raw\.githubusercontent\.com/Keito654/tue/main/install\.sh \| sh'
        Assert-Throws { Get-TueInstallTarget -Platform 'OSX' -Architecture 'Arm64' } $expectedPattern
        Assert-Throws { Get-TueInstallTarget -Platform 'Linux' -Architecture 'X64' } $expectedPattern
    }

    Invoke-TestCase 'Resolve-TueVersionSpec normalizes plain, v-prefixed, and prerelease SemVer' {
        $v1 = Resolve-TueVersionSpec -Version '1.0.0'
        Assert-Equal '1.0.0' $v1.Version 'Version'
        Assert-Equal 'v1.0.0' $v1.Tag 'Tag'
        Assert-Equal '1.0.0' $v1.AssemblyVersion 'AssemblyVersion'

        $v2 = Resolve-TueVersionSpec -Version 'v1.0.0'
        Assert-Equal '1.0.0' $v2.Version 'v-prefixed Version'
        Assert-Equal 'v1.0.0' $v2.Tag 'v-prefixed Tag'
        Assert-Equal '1.0.0' $v2.AssemblyVersion 'v-prefixed AssemblyVersion'

        $v3 = Resolve-TueVersionSpec -Version 'v1.4.0-rc.1'
        Assert-Equal '1.4.0-rc.1' $v3.Version 'Prerelease Version'
        Assert-Equal 'v1.4.0-rc.1' $v3.Tag 'Prerelease Tag'
        Assert-Equal '1.4.0' $v3.AssemblyVersion 'Prerelease AssemblyVersion'
    }

    Invoke-TestCase 'Resolve-TueVersionSpec rejects invalid SemVer strings' {
        foreach ($bad in @('', '   ', '1.0', '1.2.3.4', 'vv1.0.0', 'V1.0.0', '1.0.0-', 'not-a-version')) {
            Assert-Throws { Resolve-TueVersionSpec -Version $bad } 'Invalid SemVer'
        }
    }

    Invoke-TestCase 'Assert-TueRepoFormat accepts valid owner/repo and rejects malformed inputs' {
        Assert-TueRepoFormat -Repo 'Keito654/tue'
        Assert-TueRepoFormat -Repo 'my.org_1/my-repo.2'

        foreach ($bad in @('', '   ', 'single', 'a/b/c', '../evil', 'owner/..', 'owner/repo?x=1', 'owner repo/name')) {
            Assert-Throws { Assert-TueRepoFormat -Repo $bad } 'Invalid GitHub repository'
        }
    }

    Invoke-TestCase 'Get-TueExpectedSha256 parses strict checksum entries and rejects malformed ones' {
        $hexLower = 'a1b2c3d4' * 8
        $hexUpper = $hexLower.ToUpperInvariant()

        Assert-Equal $hexLower (Get-TueExpectedSha256 -Content "$hexLower  tue-1.0.0-win-x64.zip`n" -ExpectedFileName 'tue-1.0.0-win-x64.zip') 'Two-space format'
        Assert-Equal $hexLower (Get-TueExpectedSha256 -Content "$hexUpper  tue-1.0.0-win-x64.zip`r`n" -ExpectedFileName 'tue-1.0.0-win-x64.zip') 'Uppercase + CRLF'
        Assert-Equal $hexLower (Get-TueExpectedSha256 -Content "$hexLower *tue-1.0.0-win-x64.zip`n" -ExpectedFileName 'tue-1.0.0-win-x64.zip') 'Binary asterisk format'
        Assert-Equal $hexLower (Get-TueExpectedSha256 -Content "$hexLower  *tue-1.0.0-win-x64.zip`n" -ExpectedFileName 'tue-1.0.0-win-x64.zip') 'Two-space asterisk format'

        Assert-Throws { Get-TueExpectedSha256 -Content "$hexLower  other.zip`n" -ExpectedFileName 'tue-1.0.0-win-x64.zip' } 'Checksum filename mismatch'
        Assert-Throws { Get-TueExpectedSha256 -Content "$hexLower tue-1.0.0-win-x64.zip`n" -ExpectedFileName 'tue-1.0.0-win-x64.zip' } 'Malformed SHA-256'
        Assert-Throws { Get-TueExpectedSha256 -Content "zzzz  tue-1.0.0-win-x64.zip`n" -ExpectedFileName 'tue-1.0.0-win-x64.zip' } 'Malformed SHA-256'
        Assert-Throws { Get-TueExpectedSha256 -Content '' -ExpectedFileName 'tue-1.0.0-win-x64.zip' } 'empty'
        Assert-Throws { Get-TueExpectedSha256 -Content "$hexLower  tue-1.0.0-win-x64.zip`n$hexLower  tue-1.0.0-win-x64.zip`n" -ExpectedFileName 'tue-1.0.0-win-x64.zip' } 'expected exactly 1 entry'
    }

    Invoke-TestCase 'Assert-TueArchiveChecksum validates real SHA-256 and rejects mismatches' {
        $sampleFile = Join-Path $tempRoot 'checksum-sample.bin'
        [System.IO.File]::WriteAllText($sampleFile, 'hello-tue-archive')
        $realHash = (Get-FileHash -LiteralPath $sampleFile -Algorithm SHA256).Hash

        Assert-TueArchiveChecksum -ArchivePath $sampleFile -ExpectedSha256 $realHash.ToLowerInvariant()
        Assert-TueArchiveChecksum -ArchivePath $sampleFile -ExpectedSha256 $realHash.ToUpperInvariant()

        Assert-Throws { Assert-TueArchiveChecksum -ArchivePath $sampleFile -ExpectedSha256 ('0' * 64) } 'SHA-256 checksum mismatch'
    }

    Invoke-TestCase 'Expand-TueZipSafely extracts nested layout across forward and backslash entries' {
        $zipPath = Join-Path $tempRoot 'valid-layout.zip'
        $destDir = Join-Path $tempRoot 'valid-layout-out'
        New-RawZipWithEntries -ZipPath $zipPath -Entries ([ordered]@{
            'tue.exe'             = 'exe-bytes'
            'conpty.dll'          = 'dll-bytes'
            'x64\OpenConsole.exe' = 'console-bytes'
        })

        Expand-TueZipSafely -ArchivePath $zipPath -DestinationDir $destDir

        Assert-Equal 'exe-bytes' ([System.IO.File]::ReadAllText((Join-Path $destDir 'tue.exe'))) 'tue.exe content'
        Assert-Equal 'dll-bytes' ([System.IO.File]::ReadAllText((Join-Path $destDir 'conpty.dll'))) 'conpty.dll content'
        $openConsole = Join-Path (Join-Path $destDir 'x64') 'OpenConsole.exe'
        Assert-True (Test-Path -LiteralPath $openConsole -PathType Leaf) 'x64/OpenConsole.exe must exist'
        Assert-Equal 'console-bytes' ([System.IO.File]::ReadAllText($openConsole)) 'OpenConsole.exe content'
    }

    Invoke-TestCase 'Expand-TueZipSafely rejects Zip Slip traversal and rooted entries' {
        $evilCases = @('../evil.txt', '..\evil.txt', 'sub/../../evil.txt', '/evil.txt', 'C:\evil.txt')
        $idx = 0
        foreach ($evilEntry in $evilCases) {
            $idx++
            $caseDir = Join-Path $tempRoot "zipslip-$idx"
            $zipPath = Join-Path $caseDir 'evil.zip'
            $destDir = Join-Path $caseDir 'stage'
            New-RawZipWithEntries -ZipPath $zipPath -Entries ([ordered]@{
                $evilEntry = 'pwned'
            })

            Assert-Throws { Expand-TueZipSafely -ArchivePath $zipPath -DestinationDir $destDir } 'unsafe rooted path|traverses outside|resolves outside'
            Assert-True (-not (Test-Path -LiteralPath (Join-Path $caseDir 'evil.txt'))) "Escaped file must not exist for entry '$evilEntry'"
        }
    }

    Invoke-TestCase 'Merge-TuePathValue handles empty, appends preserving unexpanded vars, and is idempotent' {
        $r1 = Merge-TuePathValue -ExistingPath '' -Directory 'C:\Users\me\AppData\Local\Programs\tue'
        Assert-True $r1.Changed 'Empty PATH must mark Changed=$true'
        Assert-Equal 'C:\Users\me\AppData\Local\Programs\tue' $r1.Value 'Empty PATH result'

        $r2 = Merge-TuePathValue -ExistingPath '%USERPROFILE%\bin;C:\Tools' -Directory 'C:\Programs\tue'
        Assert-True $r2.Changed 'Missing directory must mark Changed=$true'
        Assert-Equal '%USERPROFILE%\bin;C:\Tools;C:\Programs\tue' $r2.Value 'Must preserve %USERPROFILE% verbatim'

        $r3 = Merge-TuePathValue -ExistingPath '%USERPROFILE%\bin;c:\programs\tue\' -Directory 'C:\Programs\tue'
        Assert-True (-not $r3.Changed) 'Case-insensitive trailing-backslash match must be idempotent'
        Assert-Equal '%USERPROFILE%\bin;c:\programs\tue\' $r3.Value 'Existing PATH must stay verbatim when unchanged'

        $r4 = Merge-TuePathValue -ExistingPath 'C:\Tools;C:\Programs\tue/' -Directory 'C:\Programs\tue\'
        Assert-True (-not $r4.Changed) 'Trailing forward-slash match must be idempotent'

        $r5 = Merge-TuePathValue -ExistingPath 'C:\Tools;;' -Directory 'C:\Programs\tue'
        Assert-True $r5.Changed 'Appending to path with empty segments must mark Changed=$true'
        Assert-Equal 'C:\Tools;C:\Programs\tue' $r5.Value 'Empty segments dropped on append'
    }

    Invoke-TestCase 'Assert-TueExecutableVersion verifies real subprocess stdout and fails on mismatch' {
        $binDir = Join-Path $tempRoot 'ver-bin'
        New-Item -ItemType Directory -Path $binDir -Force | Out-Null

        if ($isWinHost) {
            $goodExe = Join-Path $binDir 'tue-good.exe'
            $badExe = Join-Path $binDir 'tue-bad.exe'
            $failExe = Join-Path $binDir 'tue-fail.exe'
            New-WindowsStubExecutable -Path $goodExe -ReportedVersion '1.2.3'
            New-WindowsStubExecutable -Path $badExe -ReportedVersion '9.9.9'
            New-WindowsStubExecutable -Path $failExe -ReportedVersion '1.2.3' -ExitCode 2
        } else {
            $goodExe = Join-Path $binDir 'tue-good'
            $badExe = Join-Path $binDir 'tue-bad'
            $failExe = Join-Path $binDir 'tue-fail'
            [System.IO.File]::WriteAllText($goodExe, "#!/bin/sh`nif [ `"`$1`" = `"--version`" ]; then echo `"tue 1.2.3`"; exit 0; fi`nexit 1`n", (New-Object System.Text.UTF8Encoding($false)))
            [System.IO.File]::WriteAllText($badExe, "#!/bin/sh`necho `"tue 9.9.9`"`nexit 0`n", (New-Object System.Text.UTF8Encoding($false)))
            [System.IO.File]::WriteAllText($failExe, "#!/bin/sh`necho `"boom`" >&2`nexit 2`n", (New-Object System.Text.UTF8Encoding($false)))
            & chmod +x $goodExe $badExe $failExe
        }

        Assert-TueExecutableVersion -ExecutablePath $goodExe -ExpectedAssemblyVersion '1.2.3'
        Assert-Throws { Assert-TueExecutableVersion -ExecutablePath $badExe -ExpectedAssemblyVersion '1.2.3' } 'Version check failed'
        Assert-Throws { Assert-TueExecutableVersion -ExecutablePath $failExe -ExpectedAssemblyVersion '1.2.3' } 'failed with exit code 2'
    }

    Invoke-TestCase 'Format-ProcessArgument quotes spaces, empty strings, embedded quotes, and backslashes' {
        Assert-Equal 'plain' (Format-ProcessArgument -Value 'plain') 'Plain token'
        Assert-Equal '""' (Format-ProcessArgument -Value '') 'Empty string'
        Assert-Equal '"with spaces"' (Format-ProcessArgument -Value 'with spaces') 'Spaces'
        Assert-Equal '"C:\dir with space\\"' (Format-ProcessArgument -Value 'C:\dir with space\') 'Trailing backslash in quoted string'
        Assert-Equal '"say \"hi\""' (Format-ProcessArgument -Value 'say "hi"') 'Embedded double quotes'
        Assert-Equal '"a\\\"b"' (Format-ProcessArgument -Value 'a\"b') 'Backslash before double quote'
    }

    if (-not $isWinHost) {
        Invoke-TestCase 'Update-TueUserPath is a safe no-op on non-Windows hosts' {
            $beforePath = $env:PATH
            $res = Update-TueUserPath -Directory '/tmp/tue-non-windows-test'
            Assert-True (-not $res.RegistryChanged) 'RegistryChanged must be false on non-Windows'
            Assert-True (-not $res.SessionChanged) 'SessionChanged must be false on non-Windows'
            Assert-Equal $beforePath $env:PATH 'Non-Windows PATH must not be mutated'
        }
    }

    $server = Start-MockGitHubServer
    $fixturesRoot = Join-Path $tempRoot 'fixtures'
    $ghShimDir = New-FakeGhEnvironment -BaseDir $tempRoot
    $emptyPathDir = Join-Path $tempRoot 'empty-path'
    New-Item -ItemType Directory -Path $emptyPathDir -Force | Out-Null

    Invoke-TestCase 'Integration: installs published latest release via HTTP /releases/latest redirect' {
        $fix = New-TueZipFixture -OutputDir (Join-Path $fixturesRoot 'pub-latest') -Version '1.0.0'
        Reset-MockServerRoutes -Server $server -Routes @{
            '/octo/tue/releases/latest'                                   = @{ StatusCode = 302; Location = '/octo/tue/releases/tag/v1.0.0' }
            '/octo/tue/releases/tag/v1.0.0'                               = @{ StatusCode = 200; Body = '' }
            "/octo/tue/releases/download/v1.0.0/$($fix.ArchiveName)"      = @{ StatusCode = 200; FilePath = $fix.ArchivePath }
            "/octo/tue/releases/download/v1.0.0/$($fix.ChecksumName)"     = @{ StatusCode = 200; FilePath = $fix.ChecksumPath }
        }

        $caseParent = Join-Path $tempRoot 'int-pub-latest'
        $installDir = Join-Path $caseParent 'tue'
        $result = Invoke-TestInstall -Params @{
            Repo       = 'octo/tue'
            BaseUrl    = $server.BaseUrl
            InstallDir = $installDir
        }

        Assert-Equal '1.0.0' $result.Version 'Installed version'
        Assert-Equal 'https' $result.Transport 'Transport'
        Assert-True (Test-Path -LiteralPath (Join-Path $installDir 'tue.exe') -PathType Leaf) 'tue.exe must exist'
        Assert-Equal 'conpty-payload-1.0.0' ([System.IO.File]::ReadAllText((Join-Path $installDir 'conpty.dll'))) 'conpty.dll content'
        Assert-Equal 'openconsole-payload-1.0.0' ([System.IO.File]::ReadAllText((Join-Path (Join-Path $installDir 'x64') 'OpenConsole.exe'))) 'OpenConsole.exe content'
        Assert-NoLeftoverTempDirs -DirPath $caseParent
        Assert-NoLeftoverTempDirs -DirPath $installDir
    }

    Invoke-TestCase 'Integration: installs explicit versions (1.2.3, v1.2.3, and prerelease 1.2.3-rc.1)' {
        $fixStable = New-TueZipFixture -OutputDir (Join-Path $fixturesRoot 'exp-123') -Version '1.2.3'
        $fixPre = New-TueZipFixture -OutputDir (Join-Path $fixturesRoot 'exp-123-rc1') -Version '1.2.3-rc.1'

        Reset-MockServerRoutes -Server $server -Routes @{
            "/octo/tue/releases/download/v1.2.3/$($fixStable.ArchiveName)"       = @{ StatusCode = 200; FilePath = $fixStable.ArchivePath }
            "/octo/tue/releases/download/v1.2.3/$($fixStable.ChecksumName)"      = @{ StatusCode = 200; FilePath = $fixStable.ChecksumPath }
            "/octo/tue/releases/download/v1.2.3-rc.1/$($fixPre.ArchiveName)"     = @{ StatusCode = 200; FilePath = $fixPre.ArchivePath }
            "/octo/tue/releases/download/v1.2.3-rc.1/$($fixPre.ChecksumName)"    = @{ StatusCode = 200; FilePath = $fixPre.ChecksumPath }
        }

        $dir1 = Join-Path $tempRoot 'int-exp-plain/tue'
        $res1 = Invoke-TestInstall -Params @{ Version = '1.2.3'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $dir1 }
        Assert-Equal '1.2.3' $res1.Version 'Plain 1.2.3'

        $dir2 = Join-Path $tempRoot 'int-exp-v/tue'
        $res2 = Invoke-TestInstall -Params @{ Version = 'v1.2.3'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $dir2 }
        Assert-Equal '1.2.3' $res2.Version 'v-prefixed 1.2.3'

        $dir3 = Join-Path $tempRoot 'int-exp-rc/tue'
        $res3 = Invoke-TestInstall -Params @{ Version = '1.2.3-rc.1'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $dir3 }
        Assert-Equal '1.2.3-rc.1' $res3.Version 'Prerelease version'
        Assert-Equal '1.2.3' $res3.AssemblyVersion 'Prerelease core AssemblyVersion'
        Assert-Equal 'conpty-payload-1.2.3-rc.1' ([System.IO.File]::ReadAllText((Join-Path $dir3 'conpty.dll'))) 'Prerelease conpty.dll'
    }

    Invoke-TestCase 'Integration: draft fallback for latest release uses gh when /releases/latest redirects to /releases' {
        $ghAssetsRoot = Join-Path $fixturesRoot 'gh-latest-assets'
        $fix = New-TueZipFixture -OutputDir (Join-Path $ghAssetsRoot 'v1.5.0') -Version '1.5.0'
        $ghLog = Join-Path $tempRoot 'gh-latest.jsonl'

        Reset-MockServerRoutes -Server $server -Routes @{
            '/octo/tue/releases/latest' = @{ StatusCode = 302; Location = '/octo/tue/releases' }
            '/octo/tue/releases'        = @{ StatusCode = 200; Body = 'no published releases' }
        }

        $caseParent = Join-Path $tempRoot 'int-draft-latest'
        $installDir = Join-Path $caseParent 'tue'
        $pathSep = [System.IO.Path]::PathSeparator

        $result = Invoke-WithScopedEnv -Overrides @{
            PATH                  = "$ghShimDir$pathSep$($env:PATH)"
            FAKE_GH_LOG_FILE      = $ghLog
            FAKE_GH_LIST_EXIT     = '0'
            FAKE_GH_LIST_STDOUT   = 'v1.5.0'
            FAKE_GH_DOWNLOAD_EXIT = '0'
            FAKE_GH_ASSETS_DIR    = $ghAssetsRoot
        } -Body {
            Invoke-TestInstall -Params @{
                Repo       = 'octo/tue'
                BaseUrl    = $server.BaseUrl
                InstallDir = $installDir
            }
        }

        Assert-Equal '1.5.0' $result.Version 'Draft latest version'
        Assert-Equal 'gh' $result.Transport 'Draft latest transport'
        Assert-Equal 'conpty-payload-1.5.0' ([System.IO.File]::ReadAllText((Join-Path $installDir 'conpty.dll'))) 'Draft latest conpty.dll'
        Assert-Equal 'openconsole-payload-1.5.0' ([System.IO.File]::ReadAllText((Join-Path (Join-Path $installDir 'x64') 'OpenConsole.exe'))) 'Draft latest OpenConsole.exe'
        Assert-NoLeftoverTempDirs -DirPath $caseParent
        Assert-NoLeftoverTempDirs -DirPath $installDir
    }

    Invoke-TestCase 'Integration: draft fallback for explicit version falls back to gh on HTTP 404' {
        $ghAssetsRoot = Join-Path $fixturesRoot 'gh-explicit-assets'
        $null = New-TueZipFixture -OutputDir (Join-Path $ghAssetsRoot 'v2.0.0') -Version '2.0.0'
        $ghLog = Join-Path $tempRoot 'gh-explicit.jsonl'

        Reset-MockServerRoutes -Server $server -Routes @{}

        $caseParent = Join-Path $tempRoot 'int-draft-explicit'
        $installDir = Join-Path $caseParent 'tue'
        $pathSep = [System.IO.Path]::PathSeparator

        $result = Invoke-WithScopedEnv -Overrides @{
            PATH                  = "$ghShimDir$pathSep$($env:PATH)"
            FAKE_GH_LOG_FILE      = $ghLog
            FAKE_GH_DOWNLOAD_EXIT = '0'
            FAKE_GH_ASSETS_DIR    = $ghAssetsRoot
        } -Body {
            Invoke-TestInstall -Params @{
                Version    = '2.0.0'
                Repo       = 'octo/tue'
                BaseUrl    = $server.BaseUrl
                InstallDir = $installDir
            }
        }

        Assert-Equal '2.0.0' $result.Version 'Draft explicit version'
        Assert-Equal 'gh' $result.Transport 'Draft explicit transport'
        Assert-Equal 'conpty-payload-2.0.0' ([System.IO.File]::ReadAllText((Join-Path $installDir 'conpty.dll'))) 'Draft explicit conpty.dll'
        Assert-NoLeftoverTempDirs -DirPath $caseParent
        Assert-NoLeftoverTempDirs -DirPath $installDir
    }

    Invoke-TestCase 'Integration: draft release errors guide user to gh auth login when gh is missing or unauthenticated' {
        Reset-MockServerRoutes -Server $server -Routes @{
            '/octo/tue/releases/latest' = @{ StatusCode = 302; Location = '/octo/tue/releases' }
            '/octo/tue/releases'        = @{ StatusCode = 200; Body = '' }
        }

        $installDir = Join-Path $tempRoot 'int-no-gh/tue'
        Invoke-WithScopedEnv -Overrides @{ PATH = $emptyPathDir } -Body {
            Assert-Throws {
                Invoke-TestInstall -Params @{
                    Repo       = 'octo/tue'
                    BaseUrl    = $server.BaseUrl
                    InstallDir = $installDir
                }
            } 'gh auth login'

            Assert-Throws {
                Invoke-TestInstall -Params @{
                    Version    = '2.0.0'
                    Repo       = 'octo/tue'
                    BaseUrl    = $server.BaseUrl
                    InstallDir = $installDir
                }
            } 'gh auth login'
        }

        $pathSep = [System.IO.Path]::PathSeparator
        Invoke-WithScopedEnv -Overrides @{
            PATH                    = "$ghShimDir$pathSep$($env:PATH)"
            FAKE_GH_LIST_EXIT       = '1'
            FAKE_GH_LIST_STDERR     = 'To get started with GitHub CLI, please run: gh auth login'
            FAKE_GH_DOWNLOAD_EXIT   = '1'
            FAKE_GH_DOWNLOAD_STDERR = 'HTTP 401: Unauthorized'
        } -Body {
            Assert-Throws {
                Invoke-TestInstall -Params @{
                    Repo       = 'octo/tue'
                    BaseUrl    = $server.BaseUrl
                    InstallDir = $installDir
                }
            } 'gh auth login'

            Assert-Throws {
                Invoke-TestInstall -Params @{
                    Version    = '2.0.0'
                    Repo       = 'octo/tue'
                    BaseUrl    = $server.BaseUrl
                    InstallDir = $installDir
                }
            } 'gh auth login'
        }
        Assert-True (-not (Test-Path -LiteralPath $installDir)) 'Install dir must not be created on failed download'
    }

    Invoke-TestCase 'Integration: HTTP 500 fails directly without falling back to gh' {
        $ghLog = Join-Path $tempRoot 'gh-http500.jsonl'
        Reset-MockServerRoutes -Server $server -Routes @{
            '/octo/tue/releases/download/v2.9.0/tue-2.9.0-win-x64.zip.sha256' = @{ StatusCode = 500; Body = 'Internal Server Error' }
        }

        $installDir = Join-Path $tempRoot 'int-http500/tue'
        $pathSep = [System.IO.Path]::PathSeparator
        Invoke-WithScopedEnv -Overrides @{
            PATH                  = "$ghShimDir$pathSep$($env:PATH)"
            FAKE_GH_LOG_FILE      = $ghLog
            FAKE_GH_DOWNLOAD_EXIT = '0'
        } -Body {
            Assert-Throws {
                Invoke-TestInstall -Params @{
                    Version    = '2.9.0'
                    Repo       = 'octo/tue'
                    BaseUrl    = $server.BaseUrl
                    InstallDir = $installDir
                }
            } 'Failed to download release assets'
        }
        Assert-True (-not (Test-Path -LiteralPath $ghLog)) 'HTTP 500 must not invoke gh fallback'
    }

    Invoke-TestCase 'Integration: validates install directory boundary conditions and trailing slash' {
        $fix = New-TueZipFixture -OutputDir (Join-Path $fixturesRoot 'dir-edge') -Version '1.0.1'
        Reset-MockServerRoutes -Server $server -Routes @{
            "/octo/tue/releases/download/v1.0.1/$($fix.ArchiveName)"  = @{ StatusCode = 200; FilePath = $fix.ArchivePath }
            "/octo/tue/releases/download/v1.0.1/$($fix.ChecksumName)" = @{ StatusCode = 200; FilePath = $fix.ChecksumPath }
        }

        $blockingFile = Join-Path $tempRoot 'blocking-file'
        [System.IO.File]::WriteAllText($blockingFile, 'not-a-dir')
        Assert-Throws {
            Invoke-TestInstall -Params @{ Version = '1.0.1'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $blockingFile }
        } 'already exists as a file'

        Invoke-WithScopedEnv -Overrides @{ LOCALAPPDATA = $null } -Body {
            Assert-Throws {
                Invoke-TestInstall -Params @{ Version = '1.0.1'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl }
            } 'LOCALAPPDATA is not set'
        }

        $caseParent = Join-Path $tempRoot 'int-trailing-slash'
        $trailingDir = (Join-Path $caseParent 'tue') + [System.IO.Path]::DirectorySeparatorChar
        $res = Invoke-TestInstall -Params @{ Version = '1.0.1'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $trailingDir }
        Assert-Equal (Join-Path $caseParent 'tue') $res.InstallDir 'Trailing separator should be trimmed'
        Assert-NoLeftoverTempDirs -DirPath $caseParent
        Assert-NoLeftoverTempDirs -DirPath $res.InstallDir
    }

    Invoke-TestCase 'Integration: checksum mismatch fails before extraction and preserves existing install' {
        $fix = New-TueZipFixture -OutputDir (Join-Path $fixturesRoot 'bad-sha') -Version '2.1.0' -CorruptChecksum
        Reset-MockServerRoutes -Server $server -Routes @{
            "/octo/tue/releases/download/v2.1.0/$($fix.ArchiveName)"  = @{ StatusCode = 200; FilePath = $fix.ArchivePath }
            "/octo/tue/releases/download/v2.1.0/$($fix.ChecksumName)" = @{ StatusCode = 200; FilePath = $fix.ChecksumPath }
        }

        $caseParent = Join-Path $tempRoot 'int-bad-sha'
        $installDir = Join-Path $caseParent 'tue'
        New-Item -ItemType Directory -Path $installDir -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $installDir 'sentinel.txt'), 'keep-existing')

        Assert-Throws {
            Invoke-TestInstall -Params @{
                Version    = '2.1.0'
                Repo       = 'octo/tue'
                BaseUrl    = $server.BaseUrl
                InstallDir = $installDir
            }
        } 'SHA-256 checksum mismatch'

        Assert-Equal 'keep-existing' ([System.IO.File]::ReadAllText((Join-Path $installDir 'sentinel.txt'))) 'Existing install must stay intact'
        Assert-NoLeftoverTempDirs -DirPath $caseParent
        Assert-NoLeftoverTempDirs -DirPath $installDir
    }

    Invoke-TestCase 'Integration: missing conpty.dll or x64/OpenConsole.exe fails before swapping' {
        $fixNoConpty = New-TueZipFixture -OutputDir (Join-Path $fixturesRoot 'miss-conpty') -Version '2.2.0' -OmitConpty
        $fixNoConsole = New-TueZipFixture -OutputDir (Join-Path $fixturesRoot 'miss-console') -Version '2.2.1' -OmitOpenConsole

        Reset-MockServerRoutes -Server $server -Routes @{
            "/octo/tue/releases/download/v2.2.0/$($fixNoConpty.ArchiveName)"   = @{ StatusCode = 200; FilePath = $fixNoConpty.ArchivePath }
            "/octo/tue/releases/download/v2.2.0/$($fixNoConpty.ChecksumName)"  = @{ StatusCode = 200; FilePath = $fixNoConpty.ChecksumPath }
            "/octo/tue/releases/download/v2.2.1/$($fixNoConsole.ArchiveName)"  = @{ StatusCode = 200; FilePath = $fixNoConsole.ArchivePath }
            "/octo/tue/releases/download/v2.2.1/$($fixNoConsole.ChecksumName)" = @{ StatusCode = 200; FilePath = $fixNoConsole.ChecksumPath }
        }

        $caseParent = Join-Path $tempRoot 'int-missing-rt'
        $installDir = Join-Path $caseParent 'tue'
        New-Item -ItemType Directory -Path $installDir -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $installDir 'sentinel.txt'), 'keep-existing')

        Assert-Throws {
            Invoke-TestInstall -Params @{ Version = '2.2.0'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $installDir }
        } 'missing required file.*conpty\.dll'

        Assert-Throws {
            Invoke-TestInstall -Params @{ Version = '2.2.1'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $installDir }
        } 'missing required file.*x64/OpenConsole\.exe'

        Assert-Equal 'keep-existing' ([System.IO.File]::ReadAllText((Join-Path $installDir 'sentinel.txt'))) 'Existing install preserved'
        Assert-NoLeftoverTempDirs -DirPath $caseParent
        Assert-NoLeftoverTempDirs -DirPath $installDir
    }

    Invoke-TestCase 'Integration: binary --version mismatch fails before swapping and preserves existing install' {
        $fix = New-TueZipFixture -OutputDir (Join-Path $fixturesRoot 'bad-ver') -Version '2.3.0' -ReportedAssemblyVersion '9.9.9'
        Reset-MockServerRoutes -Server $server -Routes @{
            "/octo/tue/releases/download/v2.3.0/$($fix.ArchiveName)"  = @{ StatusCode = 200; FilePath = $fix.ArchivePath }
            "/octo/tue/releases/download/v2.3.0/$($fix.ChecksumName)" = @{ StatusCode = 200; FilePath = $fix.ChecksumPath }
        }

        $caseParent = Join-Path $tempRoot 'int-bad-ver'
        $installDir = Join-Path $caseParent 'tue'
        New-Item -ItemType Directory -Path $installDir -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $installDir 'sentinel.txt'), 'keep-existing')

        Assert-Throws {
            Invoke-TestInstall -Params @{
                Version    = '2.3.0'
                Repo       = 'octo/tue'
                BaseUrl    = $server.BaseUrl
                InstallDir = $installDir
            }
        } 'Version check failed'

        Assert-Equal 'keep-existing' ([System.IO.File]::ReadAllText((Join-Path $installDir 'sentinel.txt'))) 'Existing install preserved on version mismatch'
        Assert-NoLeftoverTempDirs -DirPath $caseParent
        Assert-NoLeftoverTempDirs -DirPath $installDir
    }

    Invoke-TestCase 'Integration: idempotent upgrade and re-run (1.0.0 -> 1.1.0 -> 1.1.0) leaves clean install' {
        $fix100 = New-TueZipFixture -OutputDir (Join-Path $fixturesRoot 'idem-100') -Version '1.0.0' -Marker 'v100'
        $fix110 = New-TueZipFixture -OutputDir (Join-Path $fixturesRoot 'idem-110') -Version '1.1.0' -Marker 'v110'

        Reset-MockServerRoutes -Server $server -Routes @{
            "/octo/tue/releases/download/v1.0.0/$($fix100.ArchiveName)"  = @{ StatusCode = 200; FilePath = $fix100.ArchivePath }
            "/octo/tue/releases/download/v1.0.0/$($fix100.ChecksumName)" = @{ StatusCode = 200; FilePath = $fix100.ChecksumPath }
            "/octo/tue/releases/download/v1.1.0/$($fix110.ArchiveName)"  = @{ StatusCode = 200; FilePath = $fix110.ArchivePath }
            "/octo/tue/releases/download/v1.1.0/$($fix110.ChecksumName)" = @{ StatusCode = 200; FilePath = $fix110.ChecksumPath }
        }

        $caseParent = Join-Path $tempRoot 'int-idempotent'
        $installDir = Join-Path $caseParent 'tue'

        $null = Invoke-TestInstall -Params @{ Version = '1.0.0'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $installDir }
        Assert-Equal 'conpty-payload-v100' ([System.IO.File]::ReadAllText((Join-Path $installDir 'conpty.dll'))) 'Initial 1.0.0 install'
        Assert-NoLeftoverTempDirs -DirPath $caseParent
        Assert-NoLeftoverTempDirs -DirPath $installDir

        $null = Invoke-TestInstall -Params @{ Version = '1.1.0'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $installDir }
        Assert-Equal 'conpty-payload-v110' ([System.IO.File]::ReadAllText((Join-Path $installDir 'conpty.dll'))) 'Upgraded 1.1.0 install'
        Assert-NoLeftoverTempDirs -DirPath $caseParent
        Assert-NoLeftoverTempDirs -DirPath $installDir

        $null = Invoke-TestInstall -Params @{ Version = '1.1.0'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $installDir }
        Assert-Equal 'conpty-payload-v110' ([System.IO.File]::ReadAllText((Join-Path $installDir 'conpty.dll'))) 'Re-run 1.1.0 install'
        Assert-Equal 'openconsole-payload-v110' ([System.IO.File]::ReadAllText((Join-Path (Join-Path $installDir 'x64') 'OpenConsole.exe'))) 'Re-run OpenConsole.exe'
        Assert-NoLeftoverTempDirs -DirPath $caseParent
        Assert-NoLeftoverTempDirs -DirPath $installDir
    }

    Invoke-TestCase 'Integration: shared InstallDir preserves unrelated files across install, upgrade, and failed-install rollback' {
        $fix100 = New-TueZipFixture -OutputDir (Join-Path $fixturesRoot 'shared-100') -Version '1.0.0' -Marker 'shared100'
        $fix110 = New-TueZipFixture -OutputDir (Join-Path $fixturesRoot 'shared-110') -Version '1.1.0' -Marker 'shared110'
        $fixBadVer = New-TueZipFixture -OutputDir (Join-Path $fixturesRoot 'shared-bad') -Version '1.2.0' -ReportedAssemblyVersion '9.9.9'

        Reset-MockServerRoutes -Server $server -Routes @{
            "/octo/tue/releases/download/v1.0.0/$($fix100.ArchiveName)"     = @{ StatusCode = 200; FilePath = $fix100.ArchivePath }
            "/octo/tue/releases/download/v1.0.0/$($fix100.ChecksumName)"    = @{ StatusCode = 200; FilePath = $fix100.ChecksumPath }
            "/octo/tue/releases/download/v1.1.0/$($fix110.ArchiveName)"     = @{ StatusCode = 200; FilePath = $fix110.ArchivePath }
            "/octo/tue/releases/download/v1.1.0/$($fix110.ChecksumName)"    = @{ StatusCode = 200; FilePath = $fix110.ChecksumPath }
            "/octo/tue/releases/download/v1.2.0/$($fixBadVer.ArchiveName)"  = @{ StatusCode = 200; FilePath = $fixBadVer.ArchivePath }
            "/octo/tue/releases/download/v1.2.0/$($fixBadVer.ChecksumName)" = @{ StatusCode = 200; FilePath = $fixBadVer.ChecksumPath }
        }

        $caseParent = Join-Path $tempRoot 'int-shared-dir'
        $sharedDir = Join-Path $caseParent 'Tools'
        $sharedX64 = Join-Path $sharedDir 'x64'
        New-Item -ItemType Directory -Path $sharedX64 -Force | Out-Null

        $unrelatedRootFile = Join-Path $sharedDir 'other-tool.exe'
        $unrelatedX64File = Join-Path $sharedX64 'other-helper.dll'
        [System.IO.File]::WriteAllText($unrelatedRootFile, 'unrelated-tool-bytes')
        [System.IO.File]::WriteAllText($unrelatedX64File, 'unrelated-x64-bytes')

        $null = Invoke-TestInstall -Params @{ Version = '1.0.0'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $sharedDir }
        Assert-Equal 'unrelated-tool-bytes' ([System.IO.File]::ReadAllText($unrelatedRootFile)) 'Unrelated root file preserved on initial install'
        Assert-Equal 'unrelated-x64-bytes' ([System.IO.File]::ReadAllText($unrelatedX64File)) 'Unrelated x64 file preserved on initial install'
        Assert-Equal 'conpty-payload-shared100' ([System.IO.File]::ReadAllText((Join-Path $sharedDir 'conpty.dll'))) '1.0.0 conpty.dll installed'
        Assert-NoLeftoverTempDirs -DirPath $sharedDir

        $null = Invoke-TestInstall -Params @{ Version = '1.1.0'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $sharedDir }
        Assert-Equal 'unrelated-tool-bytes' ([System.IO.File]::ReadAllText($unrelatedRootFile)) 'Unrelated root file preserved on upgrade'
        Assert-Equal 'unrelated-x64-bytes' ([System.IO.File]::ReadAllText($unrelatedX64File)) 'Unrelated x64 file preserved on upgrade'
        Assert-Equal 'conpty-payload-shared110' ([System.IO.File]::ReadAllText((Join-Path $sharedDir 'conpty.dll'))) '1.1.0 conpty.dll upgraded'
        Assert-NoLeftoverTempDirs -DirPath $sharedDir

        Assert-Throws {
            Invoke-TestInstall -Params @{ Version = '1.2.0'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $sharedDir }
        } 'Version check failed'
        Assert-Equal 'unrelated-tool-bytes' ([System.IO.File]::ReadAllText($unrelatedRootFile)) 'Unrelated root file preserved on pre-swap failure'
        Assert-Equal 'unrelated-x64-bytes' ([System.IO.File]::ReadAllText($unrelatedX64File)) 'Unrelated x64 file preserved on pre-swap failure'
        Assert-Equal 'conpty-payload-shared110' ([System.IO.File]::ReadAllText((Join-Path $sharedDir 'conpty.dll'))) '1.1.0 conpty.dll preserved on pre-swap failure'
        Assert-NoLeftoverTempDirs -DirPath $sharedDir

        $tueExeBefore = [System.IO.File]::ReadAllBytes((Join-Path $sharedDir 'tue.exe'))
        $conptyPath = Join-Path $sharedDir 'conpty.dll'
        Remove-Item -LiteralPath $conptyPath -Force
        New-Item -ItemType Directory -Path $conptyPath -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $conptyPath 'marker.txt'), 'blocking-dir')

        Assert-Throws {
            Invoke-TestInstall -Params @{ Version = '1.0.0'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $sharedDir }
        } 'Cannot replace.*conpty\.dll.*existing directory'

        $tueExeAfter = [System.IO.File]::ReadAllBytes((Join-Path $sharedDir 'tue.exe'))
        Assert-Equal ([System.Convert]::ToBase64String($tueExeBefore)) ([System.Convert]::ToBase64String($tueExeAfter)) 'Mid-swap rollback must restore backed-up tue.exe'
        Assert-Equal 'unrelated-tool-bytes' ([System.IO.File]::ReadAllText($unrelatedRootFile)) 'Unrelated root file preserved on mid-swap rollback'
        Assert-Equal 'unrelated-x64-bytes' ([System.IO.File]::ReadAllText($unrelatedX64File)) 'Unrelated x64 file preserved on mid-swap rollback'
        Assert-NoLeftoverTempDirs -DirPath $sharedDir
        Assert-NoLeftoverTempDirs -DirPath $caseParent

        if ($isWinHost) {
            Remove-Item -LiteralPath $conptyPath -Recurse -Force
            [System.IO.File]::WriteAllText($conptyPath, 'conpty-payload-shared110')
            $lockStream = [System.IO.File]::Open((Join-Path $sharedDir 'tue.exe'), [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::None)
            try {
                Assert-Throws {
                    Invoke-TestInstall -Params @{ Version = '1.0.0'; Repo = 'octo/tue'; BaseUrl = $server.BaseUrl; InstallDir = $sharedDir }
                } 'Close any running'
            } finally {
                $lockStream.Dispose()
            }
            Assert-Equal 'conpty-payload-shared110' ([System.IO.File]::ReadAllText($conptyPath)) 'Locked file error must preserve existing conpty.dll'
            Assert-Equal 'unrelated-tool-bytes' ([System.IO.File]::ReadAllText($unrelatedRootFile)) 'Locked file error must preserve unrelated files'
            Assert-NoLeftoverTempDirs -DirPath $sharedDir
        }
    }

    if ($isWinHost) {
        Invoke-TestCase 'Windows E2E: install.ps1 runs via -File, Invoke-Expression, and scriptblock::Create' {
            $fix = New-TueZipFixture -OutputDir (Join-Path $fixturesRoot 'win-e2e') -Version '3.0.0'
            Reset-MockServerRoutes -Server $server -Routes @{
                '/octo/tue/releases/latest'                                   = @{ StatusCode = 302; Location = '/octo/tue/releases/tag/v3.0.0' }
                '/octo/tue/releases/tag/v3.0.0'                               = @{ StatusCode = 200; Body = '' }
                "/octo/tue/releases/download/v3.0.0/$($fix.ArchiveName)"      = @{ StatusCode = 200; FilePath = $fix.ArchivePath }
                "/octo/tue/releases/download/v3.0.0/$($fix.ChecksumName)"     = @{ StatusCode = 200; FilePath = $fix.ChecksumPath }
            }

            $dirFile = Join-Path $tempRoot 'win-e2e-file/tue'
            $resFile = Invoke-PwshSubprocess -Arguments @(
                '-NoProfile', '-File', $installScriptPath,
                '-Repo', 'octo/tue',
                '-BaseUrl', $server.BaseUrl,
                '-InstallDir', $dirFile,
                '-NoModifyPath'
            )
            Assert-Equal 0 $resFile.ExitCode "-File exit code (stderr: $($resFile.StdErr))"
            $verOut1 = (& (Join-Path $dirFile 'tue.exe') --version).Trim()
            Assert-Equal 'tue 3.0.0' $verOut1 'Installed tue.exe --version via -File'

            $dirIex = Join-Path $tempRoot 'win-e2e-iex/tue'
            $iexCmd = "Get-Content -Raw -LiteralPath '$installScriptPath' | Invoke-Expression; Write-Output `"EAP=`$ErrorActionPreference`""
            $resIex = Invoke-PwshSubprocess -Arguments @('-NoProfile', '-Command', $iexCmd) -EnvVars @{
                TUE_REPO           = 'octo/tue'
                TUE_GITHUB_URL     = $server.BaseUrl
                TUE_INSTALL_DIR    = $dirIex
                TUE_NO_MODIFY_PATH = '1'
            }
            Assert-Equal 0 $resIex.ExitCode "iex exit code (stderr: $($resIex.StdErr))"
            Assert-True ($resIex.StdOut -match 'EAP=Continue') 'iex must not leak ErrorActionPreference to caller'
            $verOut2 = (& (Join-Path $dirIex 'tue.exe') --version).Trim()
            Assert-Equal 'tue 3.0.0' $verOut2 'Installed tue.exe --version via iex'

            $dirSb = Join-Path $tempRoot 'win-e2e-sb/tue'
            $sbCmd = "& ([scriptblock]::Create((Get-Content -Raw -LiteralPath '$installScriptPath'))) -Version '3.0.0' -Repo 'octo/tue' -BaseUrl '$($server.BaseUrl)' -InstallDir '$dirSb' -NoModifyPath"
            $resSb = Invoke-PwshSubprocess -Arguments @('-NoProfile', '-Command', $sbCmd)
            Assert-Equal 0 $resSb.ExitCode "scriptblock exit code (stderr: $($resSb.StdErr))"
            $verOut3 = (& (Join-Path $dirSb 'tue.exe') --version).Trim()
            Assert-Equal 'tue 3.0.0' $verOut3 'Installed tue.exe --version via scriptblock::Create'
        }
    } else {
        Invoke-TestCase 'Non-Windows CLI: install.ps1 rejects non-Windows host across -File, iex, and scriptblock modes' {
            $expectedPattern = 'curl -sSfL https://raw\.githubusercontent\.com/Keito654/tue/main/install\.sh \| sh'
            $unwrap = {
                param([string]$text)
                (($text -replace '\x1b\[[0-9;?]*[ -/]*[@-~]', '') -replace '\r?\n\s*\|\s*', ' ')
            }
            $ansiEnv = @{ TERM = 'xterm'; NO_COLOR = $null }

            $resFile = Invoke-PwshSubprocess -Arguments @('-NoProfile', '-File', $installScriptPath) -EnvVars $ansiEnv
            $outFile = & $unwrap ($resFile.StdErr + $resFile.StdOut)
            Assert-True ($resFile.ExitCode -ne 0) "-File (ANSI) must exit non-zero on non-Windows (output: $outFile)"
            Assert-True ($outFile -match $expectedPattern) "-File (ANSI) error must point to install.sh (output: $outFile)"

            $resFilePlain = Invoke-PwshSubprocess -Arguments @('-NoProfile', '-File', $installScriptPath) -EnvVars @{ TERM = 'dumb' }
            $outFilePlain = & $unwrap ($resFilePlain.StdErr + $resFilePlain.StdOut)
            Assert-True ($resFilePlain.ExitCode -ne 0) "-File (TERM=dumb) must exit non-zero on non-Windows (output: $outFilePlain)"
            Assert-True ($outFilePlain -match $expectedPattern) "-File (TERM=dumb) error must point to install.sh (output: $outFilePlain)"

            $iexCmd = "Get-Content -Raw -LiteralPath '$installScriptPath' | Invoke-Expression"
            $resIex = Invoke-PwshSubprocess -Arguments @('-NoProfile', '-Command', $iexCmd) -EnvVars $ansiEnv
            $outIex = & $unwrap ($resIex.StdErr + $resIex.StdOut)
            Assert-True ($resIex.ExitCode -ne 0) "iex must exit non-zero on non-Windows (output: $outIex)"
            Assert-True ($outIex -match $expectedPattern) "iex error must point to install.sh (output: $outIex)"

            $sbCmd = "& ([scriptblock]::Create((Get-Content -Raw -LiteralPath '$installScriptPath'))) -Version '1.0.0'"
            $resSb = Invoke-PwshSubprocess -Arguments @('-NoProfile', '-Command', $sbCmd) -EnvVars $ansiEnv
            $outSb = & $unwrap ($resSb.StdErr + $resSb.StdOut)
            Assert-True ($resSb.ExitCode -ne 0) "scriptblock::Create must exit non-zero on non-Windows (output: $outSb)"
            Assert-True ($outSb -match $expectedPattern) "scriptblock::Create error must point to install.sh (output: $outSb)"
        }
    }
} finally {
    Stop-MockGitHubServer -Server $server
    if (Test-Path -LiteralPath $tempRoot) {
        Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host ""
Write-Host "Summary: $passed passed, $failed failed"
if ($failed -gt 0) {
    exit 1
}
exit 0
