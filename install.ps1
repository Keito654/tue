[CmdletBinding()]
param(
    [string]$Version,
    [string]$InstallDir,
    [string]$Repo,
    [string]$BaseUrl,
    [switch]$NoModifyPath
)

function Test-TueIsWindows {
    return ([System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT)
}

function Initialize-TueTls {
    if ($PSVersionTable.PSVersion.Major -lt 6) {
        [System.Net.ServicePointManager]::SecurityProtocol =
            [System.Net.ServicePointManager]::SecurityProtocol -bor [System.Net.SecurityProtocolType]::Tls12
    }
}

function ConvertTo-TueBooleanEnv {
    param([AllowNull()][AllowEmptyString()][string]$Value)

    if ([string]::IsNullOrWhiteSpace($Value)) {
        return $false
    }

    switch ($Value.Trim().ToLowerInvariant()) {
        '1'     { return $true }
        'true'  { return $true }
        'yes'   { return $true }
        '0'     { return $false }
        'false' { return $false }
        'no'    { return $false }
        default {
            throw "Invalid boolean value '$Value' for TUE_NO_MODIFY_PATH. Expected 1, 0, true, or false."
        }
    }
}

function Get-TueHttpStatusCode {
    param([System.Exception]$Exception)

    $current = $Exception
    while ($null -ne $current) {
        $respProp = $current.PSObject.Properties['Response']
        if ($null -ne $respProp -and $null -ne $respProp.Value) {
            $statusProp = $respProp.Value.PSObject.Properties['StatusCode']
            if ($null -ne $statusProp -and $null -ne $statusProp.Value) {
                return [int]$statusProp.Value
            }
        }
        $current = $current.InnerException
    }
    return $null
}

function Get-TueResponseUri {
    param($Response)

    if ($null -eq $Response) {
        return $null
    }

    $baseProp = $Response.PSObject.Properties['BaseResponse']
    if ($null -eq $baseProp -or $null -eq $baseProp.Value) {
        return $null
    }

    $base = $baseProp.Value
    $reqMsgProp = $base.PSObject.Properties['RequestMessage']
    if ($null -ne $reqMsgProp -and $null -ne $reqMsgProp.Value) {
        $reqUriProp = $reqMsgProp.Value.PSObject.Properties['RequestUri']
        if ($null -ne $reqUriProp -and $null -ne $reqUriProp.Value) {
            return $reqUriProp.Value.AbsoluteUri
        }
    }

    $respUriProp = $base.PSObject.Properties['ResponseUri']
    if ($null -ne $respUriProp -and $null -ne $respUriProp.Value) {
        return $respUriProp.Value.AbsoluteUri
    }

    return $null
}

function Invoke-TueCommand {
    param(
        [Parameter(Mandatory)][string]$Command,
        [string[]]$Arguments = @()
    )

    $ErrorActionPreference = 'Continue'
    $PSNativeCommandUseErrorActionPreference = $false
    $raw = & $Command @Arguments 2>&1
    $exitCode = $LASTEXITCODE

    $stdoutLines = New-Object System.Collections.Generic.List[string]
    $stderrLines = New-Object System.Collections.Generic.List[string]
    foreach ($item in @($raw)) {
        if ($item -is [System.Management.Automation.ErrorRecord]) {
            $stderrLines.Add($item.ToString())
        } elseif ($null -ne $item) {
            $stdoutLines.Add($item.ToString())
        }
    }

    return [pscustomobject]@{
        ExitCode = $exitCode
        StdOut   = ($stdoutLines.ToArray() -join "`n")
        StdErr   = ($stderrLines.ToArray() -join "`n")
    }
}

function Get-TueInstallTarget {
    [CmdletBinding()]
    param(
        [string]$Platform,
        [string]$Architecture
    )

    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'

    $rtInfoType = 'System.Runtime.InteropServices.RuntimeInformation' -as [type]
    $osPlatformType = 'System.Runtime.InteropServices.OSPlatform' -as [type]

    $detectedPlatform = $Platform
    if ([string]::IsNullOrWhiteSpace($detectedPlatform)) {
        if (Test-TueIsWindows) {
            $detectedPlatform = 'Windows'
        } elseif ($null -ne $rtInfoType -and $null -ne $osPlatformType) {
            if ($rtInfoType::IsOSPlatform($osPlatformType::OSX)) {
                $detectedPlatform = 'OSX'
            } elseif ($rtInfoType::IsOSPlatform($osPlatformType::Linux)) {
                $detectedPlatform = 'Linux'
            } else {
                $detectedPlatform = [System.Environment]::OSVersion.Platform.ToString()
            }
        } else {
            $detectedPlatform = [System.Environment]::OSVersion.Platform.ToString()
        }
    }

    $normalizedPlatform = switch ($detectedPlatform.Trim().ToLowerInvariant()) {
        'windows' { 'Windows' }
        'win32nt' { 'Windows' }
        'win'     { 'Windows' }
        'osx'     { 'OSX' }
        'macos'   { 'OSX' }
        'darwin'  { 'OSX' }
        'linux'   { 'Linux' }
        default   { $detectedPlatform.Trim() }
    }

    if ($normalizedPlatform -cne 'Windows') {
        throw "install.ps1 only supports Windows (detected: $normalizedPlatform). On macOS or Linux, run:`ncurl -sSfL https://raw.githubusercontent.com/Keito654/tue/main/install.sh | sh"
    }

    $detectedArch = $Architecture
    if ([string]::IsNullOrWhiteSpace($detectedArch)) {
        if ($null -ne $rtInfoType) {
            $detectedArch = $rtInfoType::OSArchitecture.ToString()
        } elseif (-not [string]::IsNullOrWhiteSpace($env:PROCESSOR_ARCHITEW6432)) {
            $detectedArch = $env:PROCESSOR_ARCHITEW6432
        } elseif (-not [string]::IsNullOrWhiteSpace($env:PROCESSOR_ARCHITECTURE)) {
            $detectedArch = $env:PROCESSOR_ARCHITECTURE
        } elseif ([System.Environment]::Is64BitOperatingSystem) {
            $detectedArch = 'X64'
        } else {
            $detectedArch = 'X86'
        }
    }

    $normalizedArch = switch ($detectedArch.Trim().ToLowerInvariant()) {
        'x64'     { 'X64' }
        'amd64'   { 'X64' }
        'x86_64'  { 'X64' }
        'arm64'   { 'Arm64' }
        'aarch64' { 'Arm64' }
        'x86'     { 'X86' }
        'i386'    { 'X86' }
        'i686'    { 'X86' }
        'arm'     { 'Arm' }
        default   { $detectedArch.Trim() }
    }

    $windowsTargets = @{
        'X64' = [pscustomobject]@{
            Rid           = 'win-x64'
            ArchiveFormat = 'zip'
            Executable    = 'tue.exe'
            RuntimeFiles  = [string[]]@('conpty.dll', 'x64/OpenConsole.exe')
        }
    }

    if (-not $windowsTargets.ContainsKey($normalizedArch)) {
        throw "Unsupported Windows architecture '$normalizedArch'. Supported target: win-x64."
    }

    return $windowsTargets[$normalizedArch]
}

function Resolve-TueVersionSpec {
    [CmdletBinding()]
    param(
        [AllowNull()][AllowEmptyString()][string]$Version
    )

    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'

    if ([string]::IsNullOrWhiteSpace($Version)) {
        throw "Invalid SemVer version '$Version'. Expected format: Major.Minor.Patch[-prerelease]."
    }

    $normalized = $Version.Trim() -creplace '^v', ''
    if ($normalized -notmatch '^(?<core>\d+\.\d+\.\d+)(?:-(?<pre>[0-9A-Za-z.-]+))?$') {
        throw "Invalid SemVer version '$Version'. Expected format: Major.Minor.Patch[-prerelease]."
    }

    return [pscustomobject]@{
        Version         = $normalized
        Tag             = "v$normalized"
        AssemblyVersion = $Matches['core']
    }
}

function Assert-TueRepoFormat {
    [CmdletBinding()]
    param(
        [AllowNull()][AllowEmptyString()][string]$Repo
    )

    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'

    $trimmed = if ($null -eq $Repo) { '' } else { $Repo.Trim() }
    if ($trimmed -notmatch '^(?<owner>[A-Za-z0-9._-]+)/(?<name>[A-Za-z0-9._-]+)$') {
        throw "Invalid GitHub repository '$Repo'. Expected format: owner/repo."
    }
    if (($Matches['owner'] -in @('.', '..')) -or ($Matches['name'] -in @('.', '..'))) {
        throw "Invalid GitHub repository '$Repo'. Expected format: owner/repo."
    }
}

function Assert-TueBaseUrl {
    param([AllowNull()][AllowEmptyString()][string]$BaseUrl)

    $trimmed = if ($null -eq $BaseUrl) { '' } else { $BaseUrl.Trim().TrimEnd('/') }
    $parsed = $null
    $isUri = [System.Uri]::TryCreate($trimmed, [System.UriKind]::Absolute, [ref]$parsed)
    if ((-not $isUri) -or ($parsed.Scheme -notin @('http', 'https'))) {
        throw "Invalid BaseUrl '$BaseUrl'. Expected an http:// or https:// URL."
    }
    return $trimmed
}

function Resolve-TueReleaseSource {
    [CmdletBinding()]
    param(
        [string]$Version,
        [string]$Repo = 'Keito654/tue',
        [string]$BaseUrl = 'https://github.com'
    )

    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'
    Initialize-TueTls

    $normalizedRepo = if ($null -eq $Repo) { '' } else { $Repo.Trim() }
    Assert-TueRepoFormat -Repo $normalizedRepo

    if (-not [string]::IsNullOrWhiteSpace($Version)) {
        $spec = Resolve-TueVersionSpec -Version $Version
        return [pscustomobject]@{
            Version         = $spec.Version
            Tag             = $spec.Tag
            AssemblyVersion = $spec.AssemblyVersion
            Transport       = 'https'
        }
    }

    $normalizedBaseUrl = Assert-TueBaseUrl -BaseUrl $BaseUrl
    $latestUrl = "$normalizedBaseUrl/$normalizedRepo/releases/latest"
    $finalUri = $null

    try {
        $resp = Invoke-WebRequest -Method Head -Uri $latestUrl -UseBasicParsing
        $finalUri = Get-TueResponseUri -Response $resp
    } catch {
        $statusCode = Get-TueHttpStatusCode -Exception $_.Exception
        if ($statusCode -ne 404) {
            throw "Failed to resolve latest release from '$latestUrl': $($_.Exception.Message)"
        }
    }

    if ((-not [string]::IsNullOrWhiteSpace($finalUri)) -and ($finalUri -match '/releases/tag/([^/?#]+)')) {
        $tag = [System.Uri]::UnescapeDataString($Matches[1])
        $spec = Resolve-TueVersionSpec -Version $tag
        return [pscustomobject]@{
            Version         = $spec.Version
            Tag             = $spec.Tag
            AssemblyVersion = $spec.AssemblyVersion
            Transport       = 'https'
        }
    }

    if (Get-Command 'gh' -ErrorAction SilentlyContinue) {
        $ghResult = Invoke-TueCommand -Command 'gh' -Arguments @(
            'release', 'list',
            '--repo', $normalizedRepo,
            '--exclude-pre-releases',
            '--limit', '1',
            '--json', 'tagName',
            '--jq', '.[0].tagName'
        )
        if ($ghResult.ExitCode -eq 0) {
            $ghTag = $ghResult.StdOut.Trim()
            if ((-not [string]::IsNullOrWhiteSpace($ghTag)) -and ($ghTag -cne 'null')) {
                $spec = Resolve-TueVersionSpec -Version $ghTag
                return [pscustomobject]@{
                    Version         = $spec.Version
                    Tag             = $spec.Tag
                    AssemblyVersion = $spec.AssemblyVersion
                    Transport       = 'gh'
                }
            }
        }
        $detail = if (-not [string]::IsNullOrWhiteSpace($ghResult.StdErr)) { " ($($ghResult.StdErr.Trim()))" } else { '' }
        throw "No published release found for '$normalizedRepo', and GitHub CLI fallback did not return a release$detail. Draft releases require 'gh auth login' with repository access."
    }

    throw "No published release found for '$normalizedRepo'. Draft releases require GitHub CLI ('gh') authenticated with 'gh auth login'."
}

function Get-TueExpectedSha256 {
    [CmdletBinding()]
    param(
        [AllowNull()][AllowEmptyString()][string]$Content,
        [Parameter(Mandatory)][string]$ExpectedFileName
    )

    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'

    if ([string]::IsNullOrWhiteSpace($Content)) {
        throw "Checksum content for '$ExpectedFileName' is empty."
    }

    $cleaned = $Content.TrimStart([char]0xFEFF)
    $lines = @($cleaned -split "`r?`n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    if ($lines.Count -ne 1) {
        throw "Invalid checksum file for '$ExpectedFileName': expected exactly 1 entry, found $($lines.Count)."
    }

    if ($lines[0] -notmatch '^(?<hash>[0-9a-fA-F]{64})(?:  \*?| \*)(?<name>.+)$') {
        throw "Malformed SHA-256 checksum line for '$ExpectedFileName'."
    }

    if ($Matches['name'] -cne $ExpectedFileName) {
        throw "Checksum filename mismatch: expected '$ExpectedFileName', got '$($Matches['name'])'."
    }

    return $Matches['hash'].ToLowerInvariant()
}

function Assert-TueArchiveChecksum {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$ArchivePath,
        [Parameter(Mandatory)][string]$ExpectedSha256
    )

    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'

    if ($ExpectedSha256 -notmatch '^[0-9a-fA-F]{64}$') {
        throw "Invalid expected SHA-256 value '$ExpectedSha256'."
    }
    if (-not (Test-Path -LiteralPath $ArchivePath -PathType Leaf)) {
        throw "Archive file not found: '$ArchivePath'."
    }

    $expected = $ExpectedSha256.ToLowerInvariant()
    $actual = (Get-FileHash -LiteralPath $ArchivePath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -cne $expected) {
        throw "SHA-256 checksum mismatch for '$ArchivePath': expected '$expected', got '$actual'."
    }
}

function Expand-TueZipSafely {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$ArchivePath,
        [Parameter(Mandatory)][string]$DestinationDir
    )

    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'

    Add-Type -AssemblyName System.IO.Compression.FileSystem

    $resolvedArchive = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ArchivePath)
    $resolvedDest = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($DestinationDir)
    New-Item -ItemType Directory -Path $resolvedDest -Force | Out-Null

    $destFull = [System.IO.Path]::GetFullPath($resolvedDest)
    $sep = [System.IO.Path]::DirectorySeparatorChar
    $destPrefix = if ($destFull.EndsWith([string]$sep)) { $destFull } else { "$destFull$sep" }
    $comparison = if (Test-TueIsWindows) { [System.StringComparison]::OrdinalIgnoreCase } else { [System.StringComparison]::Ordinal }

    $zip = [System.IO.Compression.ZipFile]::OpenRead($resolvedArchive)
    try {
        foreach ($entry in $zip.Entries) {
            $rawName = $entry.FullName
            if ([string]::IsNullOrEmpty($rawName)) {
                throw 'Archive contains an entry with an empty path.'
            }

            $normalizedRel = $rawName -replace '[\\/]', [string]$sep
            if ($normalizedRel.StartsWith([string]$sep) -or ($normalizedRel -match '^[A-Za-z]:') -or [System.IO.Path]::IsPathRooted($normalizedRel)) {
                throw "Archive entry '$rawName' uses an unsafe rooted path."
            }

            $segments = $normalizedRel.Split([char[]]@($sep), [System.StringSplitOptions]::RemoveEmptyEntries)
            foreach ($segment in $segments) {
                if ($segment -eq '..') {
                    throw "Archive entry '$rawName' traverses outside destination directory."
                }
            }

            $targetPath = [System.IO.Path]::GetFullPath((Join-Path $destFull $normalizedRel))
            $isDirectory = $rawName.EndsWith('/') -or $rawName.EndsWith('\') -or [string]::IsNullOrEmpty($entry.Name)

            if ($isDirectory) {
                $targetWithSep = if ($targetPath.EndsWith([string]$sep)) { $targetPath } else { "$targetPath$sep" }
                if (-not $targetWithSep.StartsWith($destPrefix, $comparison)) {
                    throw "Archive entry '$rawName' resolves outside destination directory."
                }
                New-Item -ItemType Directory -Path $targetPath -Force | Out-Null
                continue
            }

            if (-not $targetPath.StartsWith($destPrefix, $comparison)) {
                throw "Archive entry '$rawName' resolves outside destination directory."
            }

            $parentDir = [System.IO.Path]::GetDirectoryName($targetPath)
            if ((-not [string]::IsNullOrEmpty($parentDir)) -and (-not (Test-Path -LiteralPath $parentDir))) {
                New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
            }

            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $targetPath, $true)
        }
    } finally {
        $zip.Dispose()
    }
}

function Merge-TuePathValue {
    [CmdletBinding()]
    param(
        [AllowNull()][AllowEmptyString()][string]$ExistingPath,
        [Parameter(Mandatory)][string]$Directory
    )

    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'

    $trimmedDir = $Directory.Trim()
    if ([string]::IsNullOrWhiteSpace($trimmedDir)) {
        throw 'Directory cannot be empty.'
    }

    $targetKey = $trimmedDir.TrimEnd('\', '/')
    $entries = New-Object System.Collections.Generic.List[string]
    $found = $false

    if (-not [string]::IsNullOrEmpty($ExistingPath)) {
        foreach ($part in ($ExistingPath -split ';')) {
            if ([string]::IsNullOrWhiteSpace($part)) {
                continue
            }
            $entries.Add($part)
            $entryKey = $part.Trim().TrimEnd('\', '/')
            if ([string]::Equals($entryKey, $targetKey, [System.StringComparison]::OrdinalIgnoreCase)) {
                $found = $true
            }
        }
    }

    if ($found) {
        $preserved = if ($null -eq $ExistingPath) { '' } else { $ExistingPath }
        return [pscustomobject]@{
            Changed = $false
            Value   = $preserved
        }
    }

    $entries.Add($trimmedDir)
    return [pscustomobject]@{
        Changed = $true
        Value   = ($entries.ToArray() -join ';')
    }
}

function Send-TueEnvironmentChange {
    if (-not ('TueInstallerNativeMethods' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class TueInstallerNativeMethods {
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint Msg,
        UIntPtr wParam,
        string lParam,
        uint fuFlags,
        uint uTimeout,
        out UIntPtr lpdwResult);
}
'@
    }

    $result = [UIntPtr]::Zero
    $null = [TueInstallerNativeMethods]::SendMessageTimeout(
        [IntPtr]0xffff,
        [uint32]0x001A,
        [UIntPtr]::Zero,
        'Environment',
        [uint32]0x0002,
        [uint32]5000,
        [ref]$result
    )
}

function Update-TueUserPath {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Directory
    )

    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'

    if (-not (Test-TueIsWindows)) {
        return [pscustomobject]@{
            RegistryChanged = $false
            SessionChanged  = $false
        }
    }

    $registryChanged = $false
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $true)
    if ($null -eq $key) {
        $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Environment')
    }
    try {
        $existingRaw = $key.GetValue('Path', $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
        $valueKind = if ($null -ne $existingRaw) {
            $key.GetValueKind('Path')
        } else {
            [Microsoft.Win32.RegistryValueKind]::ExpandString
        }
        if (($valueKind -ne [Microsoft.Win32.RegistryValueKind]::String) -and ($valueKind -ne [Microsoft.Win32.RegistryValueKind]::ExpandString)) {
            $valueKind = [Microsoft.Win32.RegistryValueKind]::ExpandString
        }

        $existingText = if ($null -eq $existingRaw) { '' } else { [string]$existingRaw }
        $merged = Merge-TuePathValue -ExistingPath $existingText -Directory $Directory
        if ($merged.Changed) {
            $key.SetValue('Path', $merged.Value, $valueKind)
            $registryChanged = $true
        }
    } finally {
        $key.Dispose()
    }

    if ($registryChanged) {
        try {
            Send-TueEnvironmentChange
        } catch [System.DllNotFoundException] {
        }
    }

    $sessionMerged = Merge-TuePathValue -ExistingPath $env:Path -Directory $Directory
    if ($sessionMerged.Changed) {
        $env:Path = $sessionMerged.Value
    }

    return [pscustomobject]@{
        RegistryChanged = $registryChanged
        SessionChanged  = $sessionMerged.Changed
    }
}

function Assert-TueExecutableVersion {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$ExecutablePath,
        [Parameter(Mandatory)][string]$ExpectedAssemblyVersion
    )

    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExecutablePath
    $psi.Arguments = '--version'
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true

    $proc = [System.Diagnostics.Process]::Start($psi)
    if ($null -eq $proc) {
        throw "Failed to start '$ExecutablePath --version'."
    }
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

    if ($exitCode -ne 0) {
        throw "Staged executable '$ExecutablePath --version' failed with exit code ${exitCode}: $($stderr.Trim())"
    }

    $expected = "tue $ExpectedAssemblyVersion"
    $actual = $stdout.Trim()
    if ($actual -cne $expected) {
        throw "Version check failed for '$ExecutablePath': expected '$expected', got '$actual'."
    }
}

function Invoke-TueGhAssetDownload {
    param(
        [Parameter(Mandatory)][string]$Repo,
        [Parameter(Mandatory)][string]$Tag,
        [Parameter(Mandatory)][string]$WorkDir,
        [Parameter(Mandatory)][string]$ArchiveName,
        [Parameter(Mandatory)][string]$ChecksumName
    )

    $ghResult = Invoke-TueCommand -Command 'gh' -Arguments @(
        'release', 'download', $Tag,
        '--repo', $Repo,
        '--dir', $WorkDir,
        '--pattern', $ArchiveName,
        '--pattern', $ChecksumName,
        '--clobber'
    )

    if ($ghResult.ExitCode -ne 0) {
        $detail = if (-not [string]::IsNullOrWhiteSpace($ghResult.StdErr)) { $ghResult.StdErr.Trim() } else { $ghResult.StdOut.Trim() }
        throw "GitHub CLI failed to download '$Tag' from '$Repo' (exit code $($ghResult.ExitCode)): $detail. Draft releases require 'gh auth login' with repository access."
    }
}

function Install-TueOwnedFiles {
    param(
        [Parameter(Mandatory)][string]$ExtractDir,
        [Parameter(Mandatory)][string]$InstallDir,
        [Parameter(Mandatory)][string[]]$RelativeFiles,
        [Parameter(Mandatory)][string]$RunId
    )

    $dirSep = [string][System.IO.Path]::DirectorySeparatorChar
    $createdInstallDir = -not (Test-Path -LiteralPath $InstallDir -PathType Container)
    if ($createdInstallDir) {
        New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
    }

    $localStageDir = Join-Path $InstallDir ".tue-stage-$RunId"
    $backupDir = Join-Path $InstallDir ".tue-backup-$RunId"
    $backedUpFiles = New-Object System.Collections.Generic.List[pscustomobject]
    $installedFiles = New-Object System.Collections.Generic.List[string]
    $createdSubdirs = New-Object System.Collections.Generic.List[string]
    $swapSucceeded = $false
    $rollbackSucceeded = $true

    try {
        New-Item -ItemType Directory -Path $localStageDir -Force | Out-Null
        foreach ($relFile in $RelativeFiles) {
            $nativeRel = $relFile -replace '[\\/]', $dirSep
            $srcFile = Join-Path $ExtractDir $nativeRel
            $stagedFile = Join-Path $localStageDir $nativeRel
            $stagedParent = [System.IO.Path]::GetDirectoryName($stagedFile)
            if ((-not [string]::IsNullOrEmpty($stagedParent)) -and (-not (Test-Path -LiteralPath $stagedParent))) {
                New-Item -ItemType Directory -Path $stagedParent -Force | Out-Null
            }
            Copy-Item -LiteralPath $srcFile -Destination $stagedFile -Force
        }

        try {
            foreach ($relFile in $RelativeFiles) {
                $nativeRel = $relFile -replace '[\\/]', $dirSep
                $destPath = Join-Path $InstallDir $nativeRel
                if (Test-Path -LiteralPath $destPath -PathType Container) {
                    throw "Cannot replace '$relFile': '$destPath' is an existing directory."
                }
                if (Test-Path -LiteralPath $destPath -PathType Leaf) {
                    $backupPath = Join-Path $backupDir $nativeRel
                    $backupParent = [System.IO.Path]::GetDirectoryName($backupPath)
                    if ((-not [string]::IsNullOrEmpty($backupParent)) -and (-not (Test-Path -LiteralPath $backupParent))) {
                        New-Item -ItemType Directory -Path $backupParent -Force | Out-Null
                    }
                    [System.IO.File]::Move($destPath, $backupPath)
                    $backedUpFiles.Add([pscustomobject]@{
                        DestPath   = $destPath
                        BackupPath = $backupPath
                    })
                }
            }

            foreach ($relFile in $RelativeFiles) {
                $nativeRel = $relFile -replace '[\\/]', $dirSep
                $srcPath = Join-Path $localStageDir $nativeRel
                $destPath = Join-Path $InstallDir $nativeRel
                $destParent = [System.IO.Path]::GetDirectoryName($destPath)
                if ((-not [string]::IsNullOrEmpty($destParent)) -and (-not (Test-Path -LiteralPath $destParent))) {
                    New-Item -ItemType Directory -Path $destParent -Force | Out-Null
                    $createdSubdirs.Add($destParent)
                }
                [System.IO.File]::Move($srcPath, $destPath)
                $installedFiles.Add($destPath)
            }

            $swapSucceeded = $true
        } catch {
            $swapError = $_
            foreach ($placedPath in $installedFiles) {
                if (Test-Path -LiteralPath $placedPath -PathType Leaf) {
                    Remove-Item -LiteralPath $placedPath -Force -ErrorAction SilentlyContinue
                }
            }
            foreach ($entry in $backedUpFiles) {
                if ((Test-Path -LiteralPath $entry.BackupPath -PathType Leaf) -and (-not (Test-Path -LiteralPath $entry.DestPath))) {
                    try {
                        [System.IO.File]::Move($entry.BackupPath, $entry.DestPath)
                    } catch {
                        $rollbackSucceeded = $false
                    }
                }
            }
            for ($i = $createdSubdirs.Count - 1; $i -ge 0; $i--) {
                $dirPath = $createdSubdirs[$i]
                if ((Test-Path -LiteralPath $dirPath -PathType Container) -and (@(Get-ChildItem -LiteralPath $dirPath -Force).Count -eq 0)) {
                    Remove-Item -LiteralPath $dirPath -Force -ErrorAction SilentlyContinue
                }
            }

            $ex = $swapError.Exception
            $inner = if ($null -ne $ex.InnerException) { $ex.InnerException } else { $ex }
            if (($inner -is [System.UnauthorizedAccessException]) -or ($inner -is [System.IO.IOException])) {
                throw "Failed to replace files in '$InstallDir' because files are in use or access was denied. Close any running 'tue' instances and retry. ($($inner.Message))"
            }
            throw $swapError
        }
    } finally {
        if (Test-Path -LiteralPath $localStageDir) {
            Remove-Item -LiteralPath $localStageDir -Recurse -Force -ErrorAction SilentlyContinue
        }
        if ((Test-Path -LiteralPath $backupDir) -and ($swapSucceeded -or $rollbackSucceeded)) {
            Remove-Item -LiteralPath $backupDir -Recurse -Force -ErrorAction SilentlyContinue
        }
        if ((-not $swapSucceeded) -and $createdInstallDir -and (Test-Path -LiteralPath $InstallDir -PathType Container)) {
            if (@(Get-ChildItem -LiteralPath $InstallDir -Force).Count -eq 0) {
                Remove-Item -LiteralPath $InstallDir -Force -ErrorAction SilentlyContinue
            }
        }
    }
}

function Invoke-TueInstall {
    [CmdletBinding()]
    param(
        [string]$Version,
        [string]$InstallDir,
        [string]$Repo = 'Keito654/tue',
        [string]$BaseUrl = 'https://github.com',
        [switch]$NoModifyPath,
        [string]$TargetPlatform,
        [string]$TargetArchitecture,
        [scriptblock]$VersionVerifier
    )

    Set-StrictMode -Version Latest
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'
    Initialize-TueTls

    $target = Get-TueInstallTarget -Platform $TargetPlatform -Architecture $TargetArchitecture

    $normalizedRepo = if ($null -eq $Repo) { '' } else { $Repo.Trim() }
    Assert-TueRepoFormat -Repo $normalizedRepo
    $normalizedBaseUrl = Assert-TueBaseUrl -BaseUrl $BaseUrl

    if ([string]::IsNullOrWhiteSpace($InstallDir)) {
        if ([string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
            throw 'Could not determine default install directory because LOCALAPPDATA is not set. Specify -InstallDir or TUE_INSTALL_DIR.'
        }
        $rawInstallDir = Join-Path $env:LOCALAPPDATA 'Programs\tue'
    } else {
        $rawInstallDir = $InstallDir.Trim()
    }

    $resolvedInstallDir = [System.IO.Path]::GetFullPath(
        $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($rawInstallDir)
    )
    $pathRoot = [System.IO.Path]::GetPathRoot($resolvedInstallDir)
    if ([string]::Equals($resolvedInstallDir, $pathRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Invalid install directory '$rawInstallDir': cannot install into a filesystem root."
    }
    $fullInstallDir = $resolvedInstallDir.TrimEnd('\', '/')
    if (Test-Path -LiteralPath $fullInstallDir -PathType Leaf) {
        throw "Install path '$fullInstallDir' already exists as a file. Choose a directory path."
    }

    $release = Resolve-TueReleaseSource -Version $Version -Repo $normalizedRepo -BaseUrl $normalizedBaseUrl
    $archiveName = "tue-$($release.Version)-$($target.Rid).$($target.ArchiveFormat)"
    $checksumName = "$archiveName.sha256"

    $runId = [guid]::NewGuid().ToString('N')
    $workDir = Join-Path ([System.IO.Path]::GetTempPath()) "tue-install-$runId"
    $extractDir = Join-Path $workDir 'extract'

    $archivePath = Join-Path $workDir $archiveName
    $checksumPath = Join-Path $workDir $checksumName
    $usedTransport = $release.Transport

    try {
        New-Item -ItemType Directory -Path $workDir -Force | Out-Null

        if ($release.Transport -eq 'https') {
            $downloadBase = "$normalizedBaseUrl/$normalizedRepo/releases/download/$($release.Tag)"
            $checksumUrl = "$downloadBase/$checksumName"
            $archiveUrl = "$downloadBase/$archiveName"

            try {
                Invoke-WebRequest -Uri $checksumUrl -OutFile $checksumPath -UseBasicParsing
                Invoke-WebRequest -Uri $archiveUrl -OutFile $archivePath -UseBasicParsing
            } catch {
                $statusCode = Get-TueHttpStatusCode -Exception $_.Exception
                if ($statusCode -eq 404) {
                    if (Test-Path -LiteralPath $checksumPath) {
                        Remove-Item -LiteralPath $checksumPath -Force -ErrorAction SilentlyContinue
                    }
                    if (Test-Path -LiteralPath $archivePath) {
                        Remove-Item -LiteralPath $archivePath -Force -ErrorAction SilentlyContinue
                    }
                    if (Get-Command 'gh' -ErrorAction SilentlyContinue) {
                        Invoke-TueGhAssetDownload `
                            -Repo $normalizedRepo `
                            -Tag $release.Tag `
                            -WorkDir $workDir `
                            -ArchiveName $archiveName `
                            -ChecksumName $checksumName
                        $usedTransport = 'gh'
                    } else {
                        throw "Release asset '$archiveName' for '$normalizedRepo' ($($release.Tag)) was not found (HTTP 404). Draft releases require GitHub CLI ('gh') authenticated with 'gh auth login'."
                    }
                } else {
                    throw "Failed to download release assets for '$normalizedRepo' ($($release.Tag)): $($_.Exception.Message)"
                }
            }
        } else {
            Invoke-TueGhAssetDownload `
                -Repo $normalizedRepo `
                -Tag $release.Tag `
                -WorkDir $workDir `
                -ArchiveName $archiveName `
                -ChecksumName $checksumName
            $usedTransport = 'gh'
        }

        if (-not (Test-Path -LiteralPath $checksumPath -PathType Leaf)) {
            throw "Expected checksum asset '$checksumName' was not downloaded."
        }
        if (-not (Test-Path -LiteralPath $archivePath -PathType Leaf)) {
            throw "Expected archive asset '$archiveName' was not downloaded."
        }

        $checksumRaw = [System.IO.File]::ReadAllText($checksumPath, [System.Text.Encoding]::UTF8)
        $expectedSha256 = Get-TueExpectedSha256 -Content $checksumRaw -ExpectedFileName $archiveName
        Assert-TueArchiveChecksum -ArchivePath $archivePath -ExpectedSha256 $expectedSha256

        Expand-TueZipSafely -ArchivePath $archivePath -DestinationDir $extractDir

        $requiredFiles = @($target.Executable) + $target.RuntimeFiles
        $dirSep = [string][System.IO.Path]::DirectorySeparatorChar
        foreach ($relFile in $requiredFiles) {
            $nativeRel = $relFile -replace '[\\/]', $dirSep
            $stagedFile = Join-Path $extractDir $nativeRel
            if (-not (Test-Path -LiteralPath $stagedFile -PathType Leaf)) {
                throw "Archive '$archiveName' is missing required file '$relFile'."
            }
        }

        $stagedExecutable = Join-Path $extractDir $target.Executable
        if ($null -ne $VersionVerifier) {
            & $VersionVerifier $stagedExecutable $release.AssemblyVersion
        } else {
            Assert-TueExecutableVersion -ExecutablePath $stagedExecutable -ExpectedAssemblyVersion $release.AssemblyVersion
        }

        Install-TueOwnedFiles `
            -ExtractDir $extractDir `
            -InstallDir $fullInstallDir `
            -RelativeFiles $requiredFiles `
            -RunId $runId

        $pathUpdated = $false
        if (-not $NoModifyPath.IsPresent) {
            $pathResult = Update-TueUserPath -Directory $fullInstallDir
            $pathUpdated = [bool]$pathResult.RegistryChanged
        }

        $installedExecutable = Join-Path $fullInstallDir $target.Executable
        Write-Host "Installed tue $($release.Version) ($($target.Rid)) to $fullInstallDir"
        if ($pathUpdated) {
            Write-Host "Added $fullInstallDir to user PATH. Open a new terminal if other shells do not see 'tue'."
        } elseif ($NoModifyPath.IsPresent) {
            Write-Host "Skipped PATH update (-NoModifyPath). Binary: $installedExecutable"
        }

        return [pscustomobject]@{
            Version         = $release.Version
            Tag             = $release.Tag
            AssemblyVersion = $release.AssemblyVersion
            Rid             = $target.Rid
            InstallDir      = $fullInstallDir
            ExecutablePath  = $installedExecutable
            Transport       = $usedTransport
            PathUpdated     = $pathUpdated
        }
    } finally {
        if (Test-Path -LiteralPath $workDir) {
            Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    & {
        param($bound)

        Set-StrictMode -Version Latest
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'

        $resolvedVersion = if ($bound.ContainsKey('Version')) {
            $bound['Version']
        } else {
            $env:TUE_VERSION
        }
        $resolvedInstallDir = if ($bound.ContainsKey('InstallDir')) {
            $bound['InstallDir']
        } else {
            $env:TUE_INSTALL_DIR
        }
        $resolvedRepo = if ($bound.ContainsKey('Repo')) {
            $bound['Repo']
        } elseif (-not [string]::IsNullOrWhiteSpace($env:TUE_REPO)) {
            $env:TUE_REPO
        } else {
            'Keito654/tue'
        }
        $resolvedBaseUrl = if ($bound.ContainsKey('BaseUrl')) {
            $bound['BaseUrl']
        } elseif (-not [string]::IsNullOrWhiteSpace($env:TUE_GITHUB_URL)) {
            $env:TUE_GITHUB_URL
        } else {
            'https://github.com'
        }
        $resolvedNoModifyPath = if ($bound.ContainsKey('NoModifyPath')) {
            [bool]$bound['NoModifyPath']
        } else {
            ConvertTo-TueBooleanEnv -Value $env:TUE_NO_MODIFY_PATH
        }

        $installParams = @{
            Repo         = $resolvedRepo
            BaseUrl      = $resolvedBaseUrl
            NoModifyPath = $resolvedNoModifyPath
        }
        if (-not [string]::IsNullOrWhiteSpace($resolvedVersion)) {
            $installParams['Version'] = $resolvedVersion
        }
        if (-not [string]::IsNullOrWhiteSpace($resolvedInstallDir)) {
            $installParams['InstallDir'] = $resolvedInstallDir
        }

        $null = Invoke-TueInstall @installParams
    } $PSBoundParameters
}
