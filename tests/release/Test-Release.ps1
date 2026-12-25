#Requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$modulePath = Join-Path $repoRoot 'scripts/Release.psm1'
$scriptPath = Join-Path $repoRoot 'scripts/release.ps1'
$pwshExe = (Get-Process -Id $PID).Path

Import-Module $modulePath -Force

$passed = 0
$failed = 0
$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("tue-release-tests-" + [guid]::NewGuid().ToString('N'))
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

function New-StubExecutable {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$AssemblyVersion
    )

    $parent = Split-Path -Parent $Path
    if (-not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }

    if ($IsWindows) {
        $cscCandidates = @(
            'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe',
            'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
        )
        $csc = $cscCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if (-not $csc) {
            throw 'Could not locate csc.exe to build Windows test stub executable.'
        }
        $srcFile = Join-Path $tempRoot ("stub-" + [guid]::NewGuid().ToString('N') + '.cs')
        $code = @"
using System;
using System.Reflection;
[assembly: AssemblyVersion("$AssemblyVersion.0")]
class Program {
    static int Main(string[] args) {
        if (args.Length == 1 && args[0] == "--version") {
            Console.WriteLine("tue " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            return 0;
        }
        return 1;
    }
}
"@
        [System.IO.File]::WriteAllText($srcFile, $code, [System.Text.UTF8Encoding]::new($false))
        $output = & $csc -nologo -out:$Path $srcFile 2>&1
        if ($LASTEXITCODE -ne 0) {
            throw "csc.exe failed: $($output -join "`n")"
        }
        Remove-Item -LiteralPath $srcFile -Force -ErrorAction SilentlyContinue
    } else {
        $shCode = "#!/bin/sh`nif [ `"`$1`" = `"--version`" ]; then echo `"tue $AssemblyVersion`"; exit 0; fi`nexit 1`n"
        [System.IO.File]::WriteAllText($Path, $shCode, [System.Text.UTF8Encoding]::new($false))
        & chmod +x $Path
        if ($LASTEXITCODE -ne 0) {
            throw "chmod +x failed for $Path"
        }
    }
}

function Write-FakePublishDir {
    param(
        [Parameter(Mandatory)][string]$PublishDir,
        [Parameter(Mandatory)][string]$Rid,
        [Parameter(Mandatory)][string]$AssemblyVersion,
        [string]$PayloadMarker = 'v1',
        [switch]$OmitRuntimeFile
    )

    if (Test-Path -LiteralPath $PublishDir) {
        Remove-Item -LiteralPath $PublishDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $PublishDir -Force | Out-Null

    $target = $TargetSpecs[$Rid]
    $exePath = Join-Path $PublishDir $target.Executable
    if ($Rid -eq (Get-HostRid)) {
        New-StubExecutable -Path $exePath -AssemblyVersion $AssemblyVersion
    } else {
        [System.IO.File]::WriteAllText($exePath, "fake-exe-$Rid-$PayloadMarker")
    }

    if (-not $OmitRuntimeFile) {
        foreach ($rt in $target.RuntimeFiles) {
            $rtPath = Join-Path $PublishDir $rt
            $rtParent = Split-Path -Parent $rtPath
            if (-not (Test-Path -LiteralPath $rtParent)) {
                New-Item -ItemType Directory -Path $rtParent -Force | Out-Null
            }
            [System.IO.File]::WriteAllText($rtPath, "runtime-$rt-$PayloadMarker")
        }
    }

    [System.IO.File]::WriteAllText((Join-Path $PublishDir 'tue.pdb'), 'debug-symbols')
    [System.IO.File]::WriteAllText((Join-Path $PublishDir 'tue.dbg'), 'unix-debug-symbols')
    if ($Rid -eq 'win-x64') {
        $wrongArchDir = Join-Path $PublishDir 'arm64'
        New-Item -ItemType Directory -Path $wrongArchDir -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $wrongArchDir 'OpenConsole.exe'), 'wrong-arch')
    }
}

function New-ShimEnvironment {
    param([Parameter(Mandatory)][string]$BaseDir)

    $shimDir = Join-Path $BaseDir 'shims'
    New-Item -ItemType Directory -Path $shimDir -Force | Out-Null

    $fakeDotnetScript = Join-Path $shimDir 'fake-dotnet.ps1'
    $fakeGhScript = Join-Path $shimDir 'fake-gh.ps1'
    $fakeGitScript = Join-Path $shimDir 'fake-git.ps1'

    $dotnetBody = @'
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$rawArgs = [System.Environment]::GetCommandLineArgs()
$fileIdx = [Array]::IndexOf($rawArgs, '-File')
$cliArgs = if ($fileIdx -ge 0 -and ($fileIdx + 2) -lt $rawArgs.Length) {
    $rawArgs[($fileIdx + 2)..($rawArgs.Length - 1)]
} else {
    @()
}

if ($env:FAKE_LOG_FILE) {
    $entry = ([pscustomobject]@{ tool = 'dotnet'; args = @($cliArgs) } | ConvertTo-Json -Compress)
    [System.IO.File]::AppendAllText($env:FAKE_LOG_FILE, "$entry`n")
}

if ($cliArgs.Count -gt 0 -and $cliArgs[0] -eq 'publish') {
    $rid = $null
    $outDir = $null
    $ver = '0.0.0'
    for ($i = 1; $i -lt $cliArgs.Count; $i++) {
        $tok = $cliArgs[$i]
        if ($tok -eq '-r' -and ($i + 1) -lt $cliArgs.Count) {
            $rid = $cliArgs[++$i]
        } elseif ($tok -eq '-o' -and ($i + 1) -lt $cliArgs.Count) {
            $outDir = $cliArgs[++$i]
        } elseif ($tok -match '^-p:Version=(.+)$') {
            $ver = $Matches[1]
        }
    }

    $asmVer = if ($ver -match '^(\d+\.\d+\.\d+)') { $Matches[1] } else { '0.0.0' }
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null

    $exeName = if ($rid -like 'win-*') { 'tue.exe' } else { 'tue' }
    $runtimeFiles = switch ($rid) {
        'win-x64'   { @('conpty.dll', 'x64/OpenConsole.exe', 'ttt-LICENSE.txt') }
        'linux-x64' { @('libporta_pty.so', 'ttt-LICENSE.txt') }
        'osx-arm64' { @('libporta_pty.dylib', 'ttt-LICENSE.txt') }
        default     { throw "Fake dotnet: unknown RID $rid" }
    }

    $exePath = Join-Path $outDir $exeName
    if ($env:FAKE_HOST_RID -eq $rid) {
        if ($IsWindows) {
            $csc = @('C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe', 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe') |
                Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
            $csPath = Join-Path $outDir 'stub.cs'
            $csCode = @"
using System;
using System.Reflection;
[assembly: AssemblyVersion("$asmVer.0")]
class Program {
    static int Main(string[] args) {
        if (args.Length == 1 && args[0] == "--version") {
            Console.WriteLine("tue " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            return 0;
        }
        return 1;
    }
}
"@
            [System.IO.File]::WriteAllText($csPath, $csCode, [System.Text.UTF8Encoding]::new($false))
            & $csc -nologo -out:$exePath $csPath | Out-Null
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
            Remove-Item -LiteralPath $csPath -Force
        } else {
            $shCode = "#!/bin/sh`nif [ `"`$1`" = `"--version`" ]; then echo `"tue $asmVer`"; exit 0; fi`nexit 1`n"
            [System.IO.File]::WriteAllText($exePath, $shCode, [System.Text.UTF8Encoding]::new($false))
            & chmod +x $exePath
        }
    } else {
        [System.IO.File]::WriteAllText($exePath, "fake-exe-$rid-$ver")
    }

    foreach ($rt in $runtimeFiles) {
        $rtPath = Join-Path $outDir $rt
        $rtParent = Split-Path -Parent $rtPath
        if (-not (Test-Path -LiteralPath $rtParent)) {
            New-Item -ItemType Directory -Path $rtParent -Force | Out-Null
        }
        [System.IO.File]::WriteAllText($rtPath, "runtime-$rt-$ver")
    }

    [System.IO.File]::WriteAllText((Join-Path $outDir 'tue.pdb'), 'should-not-be-packaged')
    if ($rid -eq 'win-x64') {
        $wrongDir = Join-Path $outDir 'arm64'
        New-Item -ItemType Directory -Path $wrongDir -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $wrongDir 'OpenConsole.exe'), 'wrong-arch')
    }
    [Console]::Out.WriteLine("  Tue -> $outDir")
} elseif ($cliArgs.Count -gt 0 -and $cliArgs[0] -eq 'test') {
    [Console]::Out.WriteLine('Test run succeeded.')
}
exit 0
'@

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

if ($env:FAKE_LOG_FILE) {
    $entry = ([pscustomobject]@{ tool = 'gh'; args = @($cliArgs) } | ConvertTo-Json -Compress)
    [System.IO.File]::AppendAllText($env:FAKE_LOG_FILE, "$entry`n")
}

if ($cliArgs.Count -ge 2 -and $cliArgs[0] -eq 'auth' -and $cliArgs[1] -eq 'status') {
    $code = if ($env:FAKE_GH_AUTH_EXIT) { [int]$env:FAKE_GH_AUTH_EXIT } else { 0 }
    if ($code -ne 0) {
        [Console]::Error.WriteLine('You are not logged into any GitHub hosts.')
    }
    exit $code
}

if ($cliArgs.Count -ge 2 -and $cliArgs[0] -eq 'release' -and $cliArgs[1] -eq 'view') {
    $code = if ($env:FAKE_GH_VIEW_EXIT) { [int]$env:FAKE_GH_VIEW_EXIT } else { 0 }
    if ($env:FAKE_GH_VIEW_OUTPUT) {
        if ($code -eq 0) {
            [Console]::Out.WriteLine($env:FAKE_GH_VIEW_OUTPUT)
        } else {
            [Console]::Error.WriteLine($env:FAKE_GH_VIEW_OUTPUT)
        }
    }
    exit $code
}

if ($cliArgs.Count -ge 2 -and $cliArgs[0] -eq 'release' -and $cliArgs[1] -eq 'create') {
    [Console]::Out.WriteLine("https://github.com/octo/tue/releases/tag/$($cliArgs[2])")
}

exit 0
'@

    $gitBody = @'
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$rawArgs = [System.Environment]::GetCommandLineArgs()
$fileIdx = [Array]::IndexOf($rawArgs, '-File')
$cliArgs = if ($fileIdx -ge 0 -and ($fileIdx + 2) -lt $rawArgs.Length) {
    $rawArgs[($fileIdx + 2)..($rawArgs.Length - 1)]
} else {
    @()
}

if ($env:FAKE_LOG_FILE) {
    $entry = ([pscustomobject]@{ tool = 'git'; args = @($cliArgs) } | ConvertTo-Json -Compress)
    [System.IO.File]::AppendAllText($env:FAKE_LOG_FILE, "$entry`n")
}

if ($env:FAKE_GIT_STATUS) {
    [Console]::Out.WriteLine($env:FAKE_GIT_STATUS)
}
$code = if ($env:FAKE_GIT_EXIT) { [int]$env:FAKE_GIT_EXIT } else { 0 }
exit $code
'@

    $shBody = @'
#!/bin/sh
printf '{"tool":"sh","args":["%s"]}\n' "$1" >>"$FAKE_LOG_FILE"
'@

    [System.IO.File]::WriteAllText($fakeDotnetScript, $dotnetBody, [System.Text.UTF8Encoding]::new($false))
    [System.IO.File]::WriteAllText($fakeGhScript, $ghBody, [System.Text.UTF8Encoding]::new($false))
    [System.IO.File]::WriteAllText($fakeGitScript, $gitBody, [System.Text.UTF8Encoding]::new($false))

    foreach ($name in @('dotnet', 'gh', 'git')) {
        if ($IsWindows) {
            $cmdPath = Join-Path $shimDir "$name.cmd"
            $cmdContent = "@`"$pwshExe`" -NoProfile -File `"%~dp0fake-$name.ps1`" %*`r`n"
            [System.IO.File]::WriteAllText($cmdPath, $cmdContent, [System.Text.UTF8Encoding]::new($false))
        } else {
            $shPath = Join-Path $shimDir $name
            $shContent = "#!/bin/sh`nexec `"$pwshExe`" -NoProfile -File `"`$(dirname `"`$0`")/fake-$name.ps1`" `"`$@`"`n"
            [System.IO.File]::WriteAllText($shPath, $shContent, [System.Text.UTF8Encoding]::new($false))
            & chmod +x $shPath
        }
    }
    if (-not $IsWindows) {
        $shPath = Join-Path $shimDir 'sh'
        [System.IO.File]::WriteAllText($shPath, $shBody, [System.Text.UTF8Encoding]::new($false))
        & chmod +x $shPath
    }

    return $shimDir
}

function Invoke-ReleaseCli {
    param(
        [Parameter(Mandatory)][string]$ShimDir,
        [Parameter(Mandatory)][string[]]$Arguments,
        [hashtable]$EnvVars = @{}
    )

    $logFile = Join-Path $tempRoot ("invocations-" + [guid]::NewGuid().ToString('N') + '.jsonl')

    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = $pwshExe
    $psi.ArgumentList.Add('-NoProfile')
    $psi.ArgumentList.Add('-File')
    $psi.ArgumentList.Add($scriptPath)
    foreach ($arg in $Arguments) {
        $psi.ArgumentList.Add($arg)
    }
    $psi.WorkingDirectory = $repoRoot
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.UseShellExecute = $false

    $pathSep = [System.IO.Path]::PathSeparator
    $psi.Environment['PATH'] = "$ShimDir$pathSep$($env:PATH)"
    $psi.Environment['FAKE_LOG_FILE'] = $logFile
    $psi.Environment['FAKE_HOST_RID'] = (Get-HostRid)
    foreach ($key in @('FAKE_GIT_STATUS', 'FAKE_GIT_EXIT', 'FAKE_GH_AUTH_EXIT', 'FAKE_GH_VIEW_EXIT', 'FAKE_GH_VIEW_OUTPUT')) {
        $null = $psi.Environment.Remove($key)
    }
    foreach ($kv in $EnvVars.GetEnumerator()) {
        $psi.Environment[$kv.Key] = [string]$kv.Value
    }

    $proc = [System.Diagnostics.Process]::Start($psi)
    try {
        $stdout = $proc.StandardOutput.ReadToEnd()
        $stderr = $proc.StandardError.ReadToEnd()
        $proc.WaitForExit()
        $exitCode = $proc.ExitCode
    } finally {
        $proc.Dispose()
    }

    $invocations = @()
    if (Test-Path -LiteralPath $logFile) {
        $invocations = @(
            Get-Content -LiteralPath $logFile |
                Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
                ForEach-Object { $_ | ConvertFrom-Json }
        )
    }

    return [pscustomobject]@{
        ExitCode    = $exitCode
        StdOut      = $stdout
        StdErr      = $stderr
        Invocations = $invocations
    }
}

try {
    Invoke-TestCase 'Resolve-ReleaseSpec normalizes v-prefixed SemVer' {
        $spec = Resolve-ReleaseSpec -Version 'v0.1.0'
        Assert-Equal '0.1.0' $spec.Version 'Version'
        Assert-Equal '0.1.0' $spec.AssemblyVersion 'AssemblyVersion'
        Assert-Equal 'v0.1.0' $spec.Tag 'Tag'
        Assert-Equal 'tue v0.1.0' $spec.Title 'Title'
        Assert-Equal 'Publish' $spec.Mode 'Mode'
        Assert-True (-not $spec.IsPrerelease) 'Expected IsPrerelease=$false'
        Assert-True (-not $spec.IsDraft) 'Expected IsDraft=$false'
        Assert-Equal (Get-HostRid) $spec.Rids[0] 'Default RID'
    }

    Invoke-TestCase 'Resolve-ReleaseSpec detects prerelease and deduplicates RIDs' {
        $notesFile = Join-Path $tempRoot 'notes.md'
        [System.IO.File]::WriteAllText($notesFile, "Release notes`n")

        $spec = Resolve-ReleaseSpec `
            -Version '0.1.0-rc.1' `
            -Rid @('Win-X64', 'linux-x64', 'win-x64') `
            -Tag 'custom-tag' `
            -Title 'Custom Title' `
            -NotesFile $notesFile `
            -Repo 'owner/repo' `
            -Target 'main' `
            -Draft

        Assert-Equal '0.1.0-rc.1' $spec.Version 'Version'
        Assert-Equal '0.1.0' $spec.AssemblyVersion 'AssemblyVersion'
        Assert-Equal 'custom-tag' $spec.Tag 'Tag'
        Assert-Equal 'Custom Title' $spec.Title 'Title'
        Assert-True $spec.IsPrerelease 'Expected prerelease from hyphenated version'
        Assert-True $spec.IsDraft 'Expected draft'
        Assert-Equal 2 $spec.Rids.Count 'Deduplicated RID count'
        Assert-Equal 'win-x64' $spec.Rids[0] 'First RID'
        Assert-Equal 'linux-x64' $spec.Rids[1] 'Second RID'
        Assert-Equal (Resolve-Path -LiteralPath $notesFile).Path $spec.NotesFile 'NotesFile'
        Assert-Equal 'owner/repo' $spec.Repo 'Repo'
        Assert-Equal 'main' $spec.Target 'Target'
    }

    Invoke-TestCase 'Resolve-ReleaseSpec rejects invalid SemVer' {
        Assert-Throws { Resolve-ReleaseSpec -Version '1.0' } 'Invalid SemVer'
        Assert-Throws { Resolve-ReleaseSpec -Version 'not-a-version' } 'Invalid SemVer'
        Assert-Throws { Resolve-ReleaseSpec -Version '1.2.3.4' } 'Invalid SemVer'
    }

    Invoke-TestCase 'Resolve-ReleaseSpec rejects unsupported RIDs' {
        foreach ($rid in 'osx-x64', 'linux-arm64', 'win-arm64') {
            Assert-Throws { Resolve-ReleaseSpec -Version '0.1.0' -Rid @($rid) } 'Unsupported RID'
        }
    }

    Invoke-TestCase 'Resolve-ReleaseSpec rejects combining -DryRun and -LocalOnly' {
        Assert-Throws { Resolve-ReleaseSpec -Version '0.1.0' -DryRun -LocalOnly } 'Cannot combine -DryRun and -LocalOnly'
    }

    Invoke-TestCase 'Resolve-ReleaseSpec rejects missing -NotesFile' {
        $missing = Join-Path $tempRoot 'does-not-exist.md'
        Assert-Throws { Resolve-ReleaseSpec -Version '0.1.0' -NotesFile $missing } 'NotesFile not found'
    }

    Invoke-TestCase 'New-ReleasePackage stages only manifest files into zip and writes matching sha256' {
        $caseDir = Join-Path $tempRoot 'pkg-zip'
        $publishDir = Join-Path $caseDir 'publish'
        $outputDir = Join-Path $caseDir 'out'

        Write-FakePublishDir -PublishDir $publishDir -Rid 'win-x64' -AssemblyVersion '0.1.0'

        $artifact = New-ReleasePackage `
            -Rid 'win-x64' `
            -Version '0.1.0' `
            -AssemblyVersion '0.1.0' `
            -PublishDir $publishDir `
            -OutputDir $outputDir

        Assert-Equal 'win-x64' $artifact.Rid 'Rid'
        Assert-True (Test-Path -LiteralPath $artifact.ArchivePath) 'Archive must exist'
        Assert-True (Test-Path -LiteralPath $artifact.ChecksumPath) 'Checksum file must exist'
        Assert-True (-not (Test-Path -LiteralPath (Join-Path $outputDir 'stage/win-x64'))) 'Stage dir should be cleaned up'

        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [System.IO.Compression.ZipFile]::OpenRead($artifact.ArchivePath)
        try {
            $entries = @($zip.Entries | ForEach-Object { $_.FullName -replace '\\', '/' } | Sort-Object)
        } finally {
            $zip.Dispose()
        }

        $expectedEntries = @('conpty.dll', 'ttt-LICENSE.txt', 'tue.exe', 'x64/OpenConsole.exe')
        Assert-Equal ($expectedEntries -join ',') ($entries -join ',') 'Zip entries must match manifest exactly'

        $actualHash = (Get-FileHash -LiteralPath $artifact.ArchivePath -Algorithm SHA256).Hash.ToLowerInvariant()
        Assert-Equal $actualHash $artifact.Sha256 'Returned Sha256'

        $checksumRaw = [System.IO.File]::ReadAllText($artifact.ChecksumPath)
        $expectedChecksum = "$actualHash  tue-0.1.0-win-x64.zip`n"
        Assert-Equal $expectedChecksum $checksumRaw 'Checksum file content'
    }

    $ptyLibraries = [ordered]@{ 'linux-x64' = 'libporta_pty.so'; 'osx-arm64' = 'libporta_pty.dylib' }
    foreach ($rid in $ptyLibraries.Keys) {
        Invoke-TestCase "New-ReleasePackage stages only manifest files for $rid into tar.gz and writes matching sha256" {
            $caseDir = Join-Path $tempRoot "pkg-targz-$rid"
            $publishDir = Join-Path $caseDir 'publish'
            $outputDir = Join-Path $caseDir 'out'

            Write-FakePublishDir -PublishDir $publishDir -Rid $rid -AssemblyVersion '0.1.0'

            $artifact = New-ReleasePackage `
                -Rid $rid `
                -Version '0.1.0' `
                -AssemblyVersion '0.1.0' `
                -PublishDir $publishDir `
                -OutputDir $outputDir

            Assert-True (Test-Path -LiteralPath $artifact.ArchivePath) 'tar.gz archive must exist'
            $tarEntries = @(& tar -tzf $artifact.ArchivePath | ForEach-Object { $_.Trim() -replace '^\./', '' } | Sort-Object)
            Assert-Equal "$($ptyLibraries[$rid]),ttt-LICENSE.txt,tue" ($tarEntries -join ',') 'tar.gz entries must match manifest exactly'

            $actualHash = (Get-FileHash -LiteralPath $artifact.ArchivePath -Algorithm SHA256).Hash.ToLowerInvariant()
            Assert-Equal "$actualHash  tue-0.1.0-$rid.tar.gz`n" ([System.IO.File]::ReadAllText($artifact.ChecksumPath)) 'tar.gz checksum'
        }
    }

    Invoke-TestCase 'New-ReleasePackage fails when a required runtime file is missing' {
        $caseDir = Join-Path $tempRoot 'pkg-missing'
        $publishDir = Join-Path $caseDir 'publish'
        $outputDir = Join-Path $caseDir 'out'

        Write-FakePublishDir -PublishDir $publishDir -Rid 'win-x64' -AssemblyVersion '0.1.0' -OmitRuntimeFile

        Assert-Throws {
            New-ReleasePackage `
                -Rid 'win-x64' `
                -Version '0.1.0' `
                -AssemblyVersion '0.1.0' `
                -PublishDir $publishDir `
                -OutputDir $outputDir
        } 'Required file missing'

        Assert-True (-not (Test-Path -LiteralPath (Join-Path $outputDir 'tue-0.1.0-win-x64.zip'))) 'No partial archive should exist'
    }

    Invoke-TestCase 'New-ReleasePackage fails when host executable reports wrong version' {
        $caseDir = Join-Path $tempRoot 'pkg-badver'
        $publishDir = Join-Path $caseDir 'publish'
        $outputDir = Join-Path $caseDir 'out'
        $hostRid = Get-HostRid

        Write-FakePublishDir -PublishDir $publishDir -Rid $hostRid -AssemblyVersion '9.9.9'

        Assert-Throws {
            New-ReleasePackage `
                -Rid $hostRid `
                -Version '0.1.0' `
                -AssemblyVersion '0.1.0' `
                -PublishDir $publishDir `
                -OutputDir $outputDir
        } 'Version check failed'
    }

    Invoke-TestCase 'New-ReleasePackage overwrites cleanly on rerun' {
        $caseDir = Join-Path $tempRoot 'pkg-rerun'
        $publishDir = Join-Path $caseDir 'publish'
        $outputDir = Join-Path $caseDir 'out'

        Write-FakePublishDir -PublishDir $publishDir -Rid 'win-x64' -AssemblyVersion '0.2.0' -PayloadMarker 'first'
        $first = New-ReleasePackage -Rid 'win-x64' -Version '0.2.0' -AssemblyVersion '0.2.0' -PublishDir $publishDir -OutputDir $outputDir

        Write-FakePublishDir -PublishDir $publishDir -Rid 'win-x64' -AssemblyVersion '0.2.0' -PayloadMarker 'second-different-payload'
        $second = New-ReleasePackage -Rid 'win-x64' -Version '0.2.0' -AssemblyVersion '0.2.0' -PublishDir $publishDir -OutputDir $outputDir

        Assert-True ($first.Sha256 -cne $second.Sha256) 'Updated payload should yield updated archive hash'
        $actualHash = (Get-FileHash -LiteralPath $second.ArchivePath -Algorithm SHA256).Hash.ToLowerInvariant()
        Assert-Equal "$actualHash  tue-0.2.0-win-x64.zip`n" ([System.IO.File]::ReadAllText($second.ChecksumPath)) 'Checksum should match overwritten archive'
        $tmpFiles = @(Get-ChildItem -LiteralPath $outputDir -Filter '*.tmp')
        Assert-Equal 0 $tmpFiles.Count 'No leftover .tmp files'
    }

    $shimDir = New-ShimEnvironment -BaseDir $tempRoot

    Invoke-TestCase 'CLI -DryRun prints plan without invoking dotnet, git, or gh' {
        $outDir = Join-Path $tempRoot 'cli-dryrun'
        $res = Invoke-ReleaseCli -ShimDir $shimDir -Arguments @('-Version', '0.3.0-rc.1', '-DryRun', '-OutputDir', $outDir)

        Assert-Equal 0 $res.ExitCode "DryRun exit code (stderr: $($res.StdErr))"
        Assert-True ($res.StdOut -match '0\.3\.0-rc\.1') 'DryRun output should include version'
        Assert-True ($res.StdOut -match 'v0\.3\.0-rc\.1') 'DryRun output should include tag'
        Assert-Equal 0 $res.Invocations.Count 'DryRun must not invoke dotnet, git, or gh'
        Assert-True (-not (Test-Path -LiteralPath $outDir)) 'DryRun must not create output directory'
    }

    Invoke-TestCase 'CLI -LocalOnly builds via dotnet, verifies --version, packages, and skips gh' {
        $outDir = Join-Path $tempRoot 'cli-localonly'
        $hostRid = Get-HostRid
        $target = $TargetSpecs[$hostRid]

        $res = Invoke-ReleaseCli -ShimDir $shimDir -Arguments @('-Version', '0.4.0', '-LocalOnly', '-OutputDir', $outDir)

        Assert-Equal 0 $res.ExitCode "LocalOnly exit code (stderr: $($res.StdErr))"

        $ghCalls = @($res.Invocations | Where-Object { $_.tool -eq 'gh' })
        Assert-Equal 0 $ghCalls.Count 'LocalOnly must not invoke gh'

        $testCalls = @($res.Invocations | Where-Object {
            if ($IsWindows) { $_.tool -eq 'dotnet' -and $_.args[0] -eq 'test' } else { $_.tool -eq 'sh' -and $_.args[0] -like '*/tests/unit.sh' }
        })
        Assert-Equal 1 $testCalls.Count 'Expected one unit test run'

        $publishCalls = @($res.Invocations | Where-Object { $_.tool -eq 'dotnet' -and $_.args[0] -eq 'publish' })
        Assert-Equal 1 $publishCalls.Count 'Expected one dotnet publish call'
        Assert-True ($publishCalls[0].args -contains '-p:Version=0.4.0') 'dotnet publish must receive -p:Version=0.4.0'

        $archivePath = Join-Path $outDir "tue-0.4.0-$hostRid.$($target.ArchiveFormat)"
        $checksumPath = "$archivePath.sha256"
        Assert-True (Test-Path -LiteralPath $archivePath) 'Archive must exist'
        Assert-True (Test-Path -LiteralPath $checksumPath) 'Checksum must exist'

        $actualHash = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
        Assert-Equal "$actualHash  tue-0.4.0-$hostRid.$($target.ArchiveFormat)`n" ([System.IO.File]::ReadAllText($checksumPath)) 'Checksum must match archive'
    }

    Invoke-TestCase 'CLI publish creates GitHub release when release does not exist' {
        $outDir = Join-Path $tempRoot 'cli-publish-create'
        $hostRid = Get-HostRid
        $target = $TargetSpecs[$hostRid]
        $notesFile = Join-Path $tempRoot 'cli-notes.md'
        [System.IO.File]::WriteAllText($notesFile, "Changes`n")

        $res = Invoke-ReleaseCli -ShimDir $shimDir -Arguments @(
            '-Version', '0.5.0-beta.1',
            '-OutputDir', $outDir,
            '-NotesFile', $notesFile,
            '-Draft',
            '-Repo', 'octo/tue',
            '-Target', 'main',
            '-SkipTests'
        ) -EnvVars @{
            FAKE_GH_VIEW_EXIT   = '1'
            FAKE_GH_VIEW_OUTPUT = 'release not found'
        }

        Assert-Equal 0 $res.ExitCode "Publish create exit code (stderr: $($res.StdErr))"

        $createCall = @($res.Invocations | Where-Object { $_.tool -eq 'gh' -and $_.args.Count -ge 2 -and $_.args[0] -eq 'release' -and $_.args[1] -eq 'create' })
        Assert-Equal 1 $createCall.Count 'Expected one gh release create call'

        $createArgs = @($createCall[0].args)
        $archivePath = Join-Path $outDir "tue-0.5.0-beta.1-$hostRid.$($target.ArchiveFormat)"
        $checksumPath = "$archivePath.sha256"

        Assert-Equal 'v0.5.0-beta.1' $createArgs[2] 'Release tag'
        Assert-True ($createArgs -contains $archivePath) 'Archive asset path included'
        Assert-True ($createArgs -contains $checksumPath) 'Checksum asset path included'
        Assert-True ($createArgs -contains '--title') '--title passed'
        Assert-True ($createArgs -contains 'tue v0.5.0-beta.1') 'Default title passed'
        Assert-True ($createArgs -contains '--draft') '--draft passed'
        Assert-True ($createArgs -contains '--prerelease') '--prerelease auto-enabled for beta'
        Assert-True ($createArgs -contains '--notes-file') '--notes-file passed'
        Assert-True (-not ($createArgs -contains '--generate-notes')) '--generate-notes omitted when -NotesFile is set'
        Assert-True ($createArgs -contains '--target') '--target passed'
        Assert-True ($createArgs -contains 'main') 'Target branch passed'
        Assert-True ($createArgs -contains '--repo') '--repo passed'
        Assert-True ($createArgs -contains 'octo/tue') 'Repo value passed'
    }

    Invoke-TestCase 'CLI publish rerun uploads assets with --clobber when release already exists' {
        $outDir = Join-Path $tempRoot 'cli-publish-upload'
        $hostRid = Get-HostRid
        $target = $TargetSpecs[$hostRid]

        $res = Invoke-ReleaseCli -ShimDir $shimDir -Arguments @(
            '-Version', '0.5.0',
            '-OutputDir', $outDir,
            '-Repo', 'octo/tue',
            '-SkipTests'
        ) -EnvVars @{
            FAKE_GH_VIEW_EXIT   = '0'
            FAKE_GH_VIEW_OUTPUT = 'tagName: v0.5.0'
        }

        Assert-Equal 0 $res.ExitCode "Publish upload exit code (stderr: $($res.StdErr))"

        $createCalls = @($res.Invocations | Where-Object { $_.tool -eq 'gh' -and $_.args.Count -ge 2 -and $_.args[0] -eq 'release' -and $_.args[1] -eq 'create' })
        Assert-Equal 0 $createCalls.Count 'Must not call gh release create when release exists'

        $uploadCalls = @($res.Invocations | Where-Object { $_.tool -eq 'gh' -and $_.args.Count -ge 2 -and $_.args[0] -eq 'release' -and $_.args[1] -eq 'upload' })
        Assert-Equal 1 $uploadCalls.Count 'Expected one gh release upload call'

        $uploadArgs = @($uploadCalls[0].args)
        $archivePath = Join-Path $outDir "tue-0.5.0-$hostRid.$($target.ArchiveFormat)"
        $checksumPath = "$archivePath.sha256"

        Assert-Equal 'v0.5.0' $uploadArgs[2] 'Upload tag'
        Assert-True ($uploadArgs -contains $archivePath) 'Archive asset path included'
        Assert-True ($uploadArgs -contains $checksumPath) 'Checksum asset path included'
        Assert-True ($uploadArgs -contains '--clobber') '--clobber passed'
        Assert-True ($uploadArgs -contains '--repo') '--repo passed'
        Assert-True ($uploadArgs -contains 'octo/tue') 'Repo passed'
    }

    Invoke-TestCase 'CLI publish aborts on dirty tracked git files unless -AllowDirty is passed' {
        $outDirDirty = Join-Path $tempRoot 'cli-dirty'
        $dirtyRes = Invoke-ReleaseCli -ShimDir $shimDir -Arguments @(
            '-Version', '0.6.0',
            '-OutputDir', $outDirDirty,
            '-SkipTests'
        ) -EnvVars @{
            FAKE_GIT_STATUS = ' M README.md'
        }

        Assert-True ($dirtyRes.ExitCode -ne 0) 'Dirty worktree must fail publish'
        Assert-True ($dirtyRes.StdErr -match 'uncommitted changes') 'Error should mention uncommitted changes'

        $publishCalls = @($dirtyRes.Invocations | Where-Object { $_.tool -eq 'dotnet' -and $_.args[0] -eq 'publish' })
        Assert-Equal 0 $publishCalls.Count 'Dirty pre-flight must abort before dotnet publish'

        $outDirAllowed = Join-Path $tempRoot 'cli-allow-dirty'
        $allowedRes = Invoke-ReleaseCli -ShimDir $shimDir -Arguments @(
            '-Version', '0.6.0',
            '-OutputDir', $outDirAllowed,
            '-SkipTests',
            '-AllowDirty'
        ) -EnvVars @{
            FAKE_GIT_STATUS     = ' M README.md'
            FAKE_GH_VIEW_EXIT   = '1'
            FAKE_GH_VIEW_OUTPUT = 'release not found'
        }

        Assert-Equal 0 $allowedRes.ExitCode "AllowDirty publish exit code (stderr: $($allowedRes.StdErr))"
        $allowedCreate = @($allowedRes.Invocations | Where-Object { $_.tool -eq 'gh' -and $_.args.Count -ge 2 -and $_.args[0] -eq 'release' -and $_.args[1] -eq 'create' })
        Assert-Equal 1 $allowedCreate.Count 'AllowDirty publish should create release'
        Assert-True ($allowedCreate[0].args -contains '--generate-notes') '--generate-notes passed when -NotesFile is omitted'
    }

    Invoke-TestCase 'CLI publish fails when gh release view returns a non-not-found error' {
        $outDir = Join-Path $tempRoot 'cli-view-error'
        $res = Invoke-ReleaseCli -ShimDir $shimDir -Arguments @(
            '-Version', '0.7.0',
            '-OutputDir', $outDir,
            '-SkipTests'
        ) -EnvVars @{
            FAKE_GH_VIEW_EXIT   = '1'
            FAKE_GH_VIEW_OUTPUT = 'HTTP 500: Internal Server Error'
        }

        Assert-True ($res.ExitCode -ne 0) 'HTTP 500 from gh release view must fail publish'
        Assert-True ($res.StdErr -match 'HTTP 500') 'Error output must surface gh error'

        $mutatingGhCalls = @($res.Invocations | Where-Object {
            $_.tool -eq 'gh' -and $_.args.Count -ge 2 -and $_.args[0] -eq 'release' -and ($_.args[1] -in @('create', 'upload'))
        })
        Assert-Equal 0 $mutatingGhCalls.Count 'Must not create or upload release on non-not-found error'
    }
} finally {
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
