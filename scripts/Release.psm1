#Requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$TargetSpecs = [ordered]@{
    'win-x64' = [pscustomobject]@{
        Rid           = 'win-x64'
        ArchiveFormat = 'zip'
        Executable    = 'cs-ttt.exe'
        RuntimeFiles  = [string[]]@('conpty.dll', 'x64/OpenConsole.exe')
    }
    'win-arm64' = [pscustomobject]@{
        Rid           = 'win-arm64'
        ArchiveFormat = 'zip'
        Executable    = 'cs-ttt.exe'
        RuntimeFiles  = [string[]]@('conpty.dll', 'arm64/OpenConsole.exe')
    }
    'linux-x64' = [pscustomobject]@{
        Rid           = 'linux-x64'
        ArchiveFormat = 'tar.gz'
        Executable    = 'cs-ttt'
        RuntimeFiles  = [string[]]@('libporta_pty.so')
    }
    'linux-arm64' = [pscustomobject]@{
        Rid           = 'linux-arm64'
        ArchiveFormat = 'tar.gz'
        Executable    = 'cs-ttt'
        RuntimeFiles  = [string[]]@('libporta_pty.so')
    }
    'osx-x64' = [pscustomobject]@{
        Rid           = 'osx-x64'
        ArchiveFormat = 'tar.gz'
        Executable    = 'cs-ttt'
        RuntimeFiles  = [string[]]@('libporta_pty.dylib')
    }
    'osx-arm64' = [pscustomobject]@{
        Rid           = 'osx-arm64'
        ArchiveFormat = 'tar.gz'
        Executable    = 'cs-ttt'
        RuntimeFiles  = [string[]]@('libporta_pty.dylib')
    }
}

function Get-HostRid {
    [CmdletBinding()]
    param()

    $os = if ([System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([System.Runtime.InteropServices.OSPlatform]::Windows)) {
        'win'
    } elseif ([System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([System.Runtime.InteropServices.OSPlatform]::Linux)) {
        'linux'
    } elseif ([System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([System.Runtime.InteropServices.OSPlatform]::OSX)) {
        'osx'
    } else {
        throw "Unsupported operating system: $([System.Runtime.InteropServices.RuntimeInformation]::OSDescription)"
    }

    $arch = switch ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture) {
        ([System.Runtime.InteropServices.Architecture]::X64) { 'x64' }
        ([System.Runtime.InteropServices.Architecture]::Arm64) { 'arm64' }
        default { throw "Unsupported architecture: $_" }
    }

    $rid = "$os-$arch"
    if (-not $TargetSpecs.Contains($rid)) {
        throw "Unsupported host RID: $rid"
    }
    return $rid
}

function Invoke-CapturedCommand {
    param(
        [Parameter(Mandatory)][string]$Command,
        [string[]]$Arguments = @()
    )

    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $raw = & $Command @Arguments 2>&1
        $exitCode = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $prevEap
    }

    $text = (@($raw) | ForEach-Object { $_.ToString() }) -join "`n"
    return [pscustomobject]@{
        ExitCode = $exitCode
        Output   = $text
    }
}

function Invoke-CheckedCommand {
    param(
        [Parameter(Mandatory)][string]$Command,
        [string[]]$Arguments = @()
    )

    & $Command @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "Command failed with exit code ${LASTEXITCODE}: $Command $($Arguments -join ' ')"
    }
}

function Resolve-ReleaseSpec {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Version,
        [string[]]$Rid,
        [string]$Tag,
        [string]$Title,
        [string]$NotesFile,
        [string]$Repo,
        [string]$Target,
        [string]$OutputDir,
        [switch]$Draft,
        [switch]$Prerelease,
        [switch]$LocalOnly,
        [switch]$DryRun,
        [switch]$SkipTests,
        [switch]$AllowDirty,
        [string]$RepoRoot
    )

    if ($DryRun -and $LocalOnly) {
        throw 'Cannot combine -DryRun and -LocalOnly.'
    }

    $mode = if ($DryRun) {
        'DryRun'
    } elseif ($LocalOnly) {
        'LocalOnly'
    } else {
        'Publish'
    }

    $normalizedVersion = $Version.Trim() -creplace '^v', ''
    if ($normalizedVersion -notmatch '^(?<core>\d+\.\d+\.\d+)(?:-(?<pre>[0-9A-Za-z.-]+))?$') {
        throw "Invalid SemVer version '$Version'. Expected format: Major.Minor.Patch[-prerelease]."
    }

    $assemblyVersion = $Matches['core']
    $isPrerelease = [bool]($Prerelease.IsPresent -or $Matches.ContainsKey('pre'))

    $resolvedTag = if ([string]::IsNullOrWhiteSpace($Tag)) { "v$normalizedVersion" } else { $Tag.Trim() }
    $resolvedTitle = if ([string]::IsNullOrWhiteSpace($Title)) { "cs-ttt $resolvedTag" } else { $Title.Trim() }

    $resolvedRids = [System.Collections.Generic.List[string]]::new()
    if ($null -eq $Rid -or $Rid.Count -eq 0) {
        $resolvedRids.Add((Get-HostRid))
    } else {
        $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
        foreach ($entry in $Rid) {
            $trimmed = if ($null -eq $entry) { '' } else { $entry.Trim().ToLowerInvariant() }
            if (-not $TargetSpecs.Contains($trimmed)) {
                $supported = ($TargetSpecs.Keys) -join ', '
                throw "Unsupported RID '$entry'. Supported RIDs: $supported"
            }
            $canonical = $TargetSpecs[$trimmed].Rid
            if ($seen.Add($canonical)) {
                $resolvedRids.Add($canonical)
            }
        }
    }

    $resolvedNotesFile = $null
    if (-not [string]::IsNullOrWhiteSpace($NotesFile)) {
        if (-not (Test-Path -LiteralPath $NotesFile -PathType Leaf)) {
            throw "NotesFile not found: $NotesFile"
        }
        $resolvedNotesFile = (Resolve-Path -LiteralPath $NotesFile).Path
    }

    $resolvedRepo = if ([string]::IsNullOrWhiteSpace($Repo)) { $null } else { $Repo.Trim() }
    $resolvedTarget = if ([string]::IsNullOrWhiteSpace($Target)) { $null } else { $Target.Trim() }

    $resolvedRepoRoot = if ([string]::IsNullOrWhiteSpace($RepoRoot)) {
        [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    } else {
        $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($RepoRoot)
    }

    $resolvedOutputDir = if ([string]::IsNullOrWhiteSpace($OutputDir)) {
        [System.IO.Path]::GetFullPath((Join-Path $resolvedRepoRoot "artifacts/release/$resolvedTag"))
    } else {
        $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDir)
    }

    return [pscustomobject]@{
        Version         = $normalizedVersion
        AssemblyVersion = $assemblyVersion
        Tag             = $resolvedTag
        Title           = $resolvedTitle
        Rids            = [string[]]$resolvedRids.ToArray()
        Mode            = $mode
        IsPrerelease    = $isPrerelease
        IsDraft         = [bool]$Draft.IsPresent
        NotesFile       = $resolvedNotesFile
        Repo            = $resolvedRepo
        Target          = $resolvedTarget
        OutputDir       = $resolvedOutputDir
        RepoRoot        = $resolvedRepoRoot
        SkipTests       = [bool]$SkipTests.IsPresent
        AllowDirty      = [bool]$AllowDirty.IsPresent
    }
}

function Assert-ExecutableVersion {
    param(
        [Parameter(Mandatory)][string]$ExecutablePath,
        [Parameter(Mandatory)][string]$ExpectedAssemblyVersion
    )

    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = $ExecutablePath
    $psi.ArgumentList.Add('--version')
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.UseShellExecute = $false

    $proc = [System.Diagnostics.Process]::Start($psi)
    try {
        $stdout = $proc.StandardOutput.ReadToEnd()
        $stderr = $proc.StandardError.ReadToEnd()
        $proc.WaitForExit()
        $exitCode = $proc.ExitCode
    } finally {
        $proc.Dispose()
    }

    if ($exitCode -ne 0) {
        throw "Staged executable '$ExecutablePath --version' failed with exit code ${exitCode}: $stderr"
    }

    $expected = "cs-ttt $ExpectedAssemblyVersion"
    $actual = $stdout.Trim()
    if ($actual -cne $expected) {
        throw "Version check failed for '$ExecutablePath': expected '$expected', got '$actual'."
    }
}

function New-ReleasePackage {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Rid,
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string]$AssemblyVersion,
        [Parameter(Mandatory)][string]$PublishDir,
        [Parameter(Mandatory)][string]$OutputDir,
        [switch]$SkipVersionCheck
    )

    $normalizedRid = $Rid.Trim().ToLowerInvariant()
    if (-not $TargetSpecs.Contains($normalizedRid)) {
        $supported = ($TargetSpecs.Keys) -join ', '
        throw "Unsupported RID '$Rid'. Supported RIDs: $supported"
    }

    $target = $TargetSpecs[$normalizedRid]
    $canonicalRid = $target.Rid
    $requiredFiles = @($target.Executable) + $target.RuntimeFiles

    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

    $stageDir = Join-Path $OutputDir "stage/$canonicalRid"
    if (Test-Path -LiteralPath $stageDir) {
        Remove-Item -LiteralPath $stageDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

    $archiveName = "cs-ttt-$Version-$canonicalRid.$($target.ArchiveFormat)"
    $archivePath = Join-Path $OutputDir $archiveName
    $tmpArchivePath = "$archivePath.tmp"
    $checksumPath = "$archivePath.sha256"
    $tmpChecksumPath = "$checksumPath.tmp"

    try {
        foreach ($relPath in $requiredFiles) {
            $sourcePath = Join-Path $PublishDir $relPath
            if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) {
                throw "Required file missing for ${canonicalRid}: $relPath (expected at $sourcePath)"
            }
            $destPath = Join-Path $stageDir $relPath
            $destParent = Split-Path -Parent $destPath
            if (-not (Test-Path -LiteralPath $destParent)) {
                New-Item -ItemType Directory -Path $destParent -Force | Out-Null
            }
            Copy-Item -LiteralPath $sourcePath -Destination $destPath -Force
        }

        if ((-not $SkipVersionCheck) -and ($canonicalRid -eq (Get-HostRid))) {
            $stagedExecutable = Join-Path $stageDir $target.Executable
            Assert-ExecutableVersion -ExecutablePath $stagedExecutable -ExpectedAssemblyVersion $AssemblyVersion
        }

        if (Test-Path -LiteralPath $tmpArchivePath) {
            Remove-Item -LiteralPath $tmpArchivePath -Force
        }

        if ($target.ArchiveFormat -eq 'zip') {
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            [System.IO.Compression.ZipFile]::CreateFromDirectory(
                $stageDir,
                $tmpArchivePath,
                [System.IO.Compression.CompressionLevel]::Optimal,
                $false
            )
        } elseif ($target.ArchiveFormat -eq 'tar.gz') {
            Push-Location -LiteralPath $OutputDir
            try {
                Invoke-CheckedCommand -Command 'tar' -Arguments (@('-czf', "$archiveName.tmp", '-C', "stage/$canonicalRid") + $requiredFiles)
            } finally {
                Pop-Location
            }
        } else {
            throw "Unsupported archive format: $($target.ArchiveFormat)"
        }

        Move-Item -LiteralPath $tmpArchivePath -Destination $archivePath -Force

        $sha256 = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
        $checksumContent = "$sha256  $archiveName`n"

        if (Test-Path -LiteralPath $tmpChecksumPath) {
            Remove-Item -LiteralPath $tmpChecksumPath -Force
        }
        [System.IO.File]::WriteAllText($tmpChecksumPath, $checksumContent, [System.Text.UTF8Encoding]::new($false))
        Move-Item -LiteralPath $tmpChecksumPath -Destination $checksumPath -Force

        Remove-Item -LiteralPath $stageDir -Recurse -Force
    } catch {
        if (Test-Path -LiteralPath $tmpArchivePath) {
            Remove-Item -LiteralPath $tmpArchivePath -Force -ErrorAction SilentlyContinue
        }
        if (Test-Path -LiteralPath $tmpChecksumPath) {
            Remove-Item -LiteralPath $tmpChecksumPath -Force -ErrorAction SilentlyContinue
        }
        throw
    }

    return [pscustomobject]@{
        Rid          = $canonicalRid
        ArchivePath  = $archivePath
        ChecksumPath = $checksumPath
        Sha256       = $sha256
    }
}

function Assert-PublishPrerequisites {
    param(
        [Parameter(Mandatory)][pscustomobject]$Spec
    )

    if (-not $Spec.AllowDirty) {
        $gitCheck = Invoke-CapturedCommand -Command 'git' -Arguments @('-C', $Spec.RepoRoot, 'status', '--porcelain', '--untracked-files=no')
        if ($gitCheck.ExitCode -ne 0) {
            throw "git status failed (exit code $($gitCheck.ExitCode)): $($gitCheck.Output)"
        }
        if (-not [string]::IsNullOrWhiteSpace($gitCheck.Output)) {
            throw "Working tree has uncommitted changes to tracked files. Commit or stash them, or pass -AllowDirty.`n$($gitCheck.Output)"
        }
    }

    if (-not (Get-Command 'gh' -ErrorAction SilentlyContinue)) {
        throw "GitHub CLI 'gh' not found on PATH."
    }

    $authCheck = Invoke-CapturedCommand -Command 'gh' -Arguments @('auth', 'status')
    if ($authCheck.ExitCode -ne 0) {
        throw "GitHub CLI is not authenticated. Run 'gh auth login' first.`n$($authCheck.Output)"
    }
}

function Invoke-UnitTests {
    param(
        [Parameter(Mandatory)][pscustomobject]$Spec
    )

    $testProject = Join-Path $Spec.RepoRoot 'tests/CsTtt.Tests'
    if ($IsWindows) {
        Invoke-CheckedCommand -Command 'dotnet' -Arguments @('test', $testProject)
    } else {
        Invoke-CheckedCommand -Command 'dotnet' -Arguments @('build', $testProject)
        $unitScript = Join-Path $Spec.RepoRoot 'tests/unit.sh'
        Invoke-CheckedCommand -Command 'sh' -Arguments @($unitScript)
    }
}

function Invoke-DotnetPublish {
    param(
        [Parameter(Mandatory)][pscustomobject]$Spec,
        [Parameter(Mandatory)][string]$Rid
    )

    $publishDir = Join-Path $Spec.OutputDir "publish/$Rid"
    if (Test-Path -LiteralPath $publishDir) {
        Remove-Item -LiteralPath $publishDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

    $projectDir = Join-Path $Spec.RepoRoot 'src/CsTtt'
    Invoke-CheckedCommand -Command 'dotnet' -Arguments @(
        'publish', $projectDir,
        '-c', 'Release',
        '-r', $Rid,
        '-o', $publishDir,
        "-p:Version=$($Spec.Version)"
    )

    return $publishDir
}

function Publish-GitHubRelease {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][pscustomobject]$Spec,
        [Parameter(Mandatory)][pscustomobject[]]$Artifacts
    )

    $assets = [System.Collections.Generic.List[string]]::new()
    foreach ($artifact in $Artifacts) {
        $assets.Add($artifact.ArchivePath)
        $assets.Add($artifact.ChecksumPath)
    }

    $repoArgs = if ($Spec.Repo) { @('--repo', $Spec.Repo) } else { @() }
    $viewArgs = @('release', 'view', $Spec.Tag) + $repoArgs

    Push-Location -LiteralPath $Spec.RepoRoot
    try {
        $viewResult = Invoke-CapturedCommand -Command 'gh' -Arguments $viewArgs

        if ($viewResult.ExitCode -eq 0) {
            $uploadArgs = @('release', 'upload', $Spec.Tag) + $assets.ToArray() + @('--clobber') + $repoArgs
            Invoke-CheckedCommand -Command 'gh' -Arguments $uploadArgs
        } elseif ($viewResult.Output -match 'release not found|Not Found') {
            $createArgs = [System.Collections.Generic.List[string]]::new()
            $createArgs.Add('release')
            $createArgs.Add('create')
            $createArgs.Add($Spec.Tag)
            foreach ($asset in $assets) {
                $createArgs.Add($asset)
            }
            $createArgs.Add('--title')
            $createArgs.Add($Spec.Title)
            if ($Spec.IsDraft) {
                $createArgs.Add('--draft')
            }
            if ($Spec.IsPrerelease) {
                $createArgs.Add('--prerelease')
            }
            if ($Spec.NotesFile) {
                $createArgs.Add('--notes-file')
                $createArgs.Add($Spec.NotesFile)
            } else {
                $createArgs.Add('--generate-notes')
            }
            if ($Spec.Target) {
                $createArgs.Add('--target')
                $createArgs.Add($Spec.Target)
            }
            if ($Spec.Repo) {
                $createArgs.Add('--repo')
                $createArgs.Add($Spec.Repo)
            }
            Invoke-CheckedCommand -Command 'gh' -Arguments $createArgs.ToArray()
        } else {
            throw "Failed to inspect GitHub release '$($Spec.Tag)' (exit code $($viewResult.ExitCode)): $($viewResult.Output)"
        }
    } finally {
        Pop-Location
    }
}

function Remove-EmptyDirectory {
    param([string]$Path)

    if ((Test-Path -LiteralPath $Path -PathType Container) -and (@(Get-ChildItem -LiteralPath $Path -Force).Count -eq 0)) {
        Remove-Item -LiteralPath $Path -Force
    }
}

function Write-DryRunPlan {
    param([Parameter(Mandatory)][pscustomobject]$Spec)

    Write-Host "DryRun release plan:"
    Write-Host "  Version:      $($Spec.Version) (AssemblyVersion: $($Spec.AssemblyVersion))"
    Write-Host "  Tag:          $($Spec.Tag)"
    Write-Host "  Title:        $($Spec.Title)"
    Write-Host "  Prerelease:   $($Spec.IsPrerelease)"
    Write-Host "  Draft:        $($Spec.IsDraft)"
    Write-Host "  OutputDir:    $($Spec.OutputDir)"
    Write-Host "  RIDs:         $($Spec.Rids -join ', ')"
    if (-not $Spec.SkipTests) {
        $testCmd = if ($IsWindows) { 'dotnet test tests/CsTtt.Tests' } else { 'dotnet build tests/CsTtt.Tests && sh tests/unit.sh' }
        Write-Host "  Tests:        $testCmd"
    } else {
        Write-Host "  Tests:        skipped (-SkipTests)"
    }
    foreach ($rid in $Spec.Rids) {
        $target = $TargetSpecs[$rid]
        $archiveName = "cs-ttt-$($Spec.Version)-$rid.$($target.ArchiveFormat)"
        Write-Host "  Package $rid -> $archiveName + $archiveName.sha256"
    }
    $repoDisplay = if ($Spec.Repo) { " (--repo $($Spec.Repo))" } else { '' }
    Write-Host "  GitHub:       gh release view $($Spec.Tag)$repoDisplay -> create or upload --clobber"
}

function Invoke-Release {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][pscustomobject]$Spec
    )

    if ($Spec.Mode -eq 'DryRun') {
        Write-DryRunPlan -Spec $Spec
        return @()
    }

    if ($Spec.Mode -eq 'Publish') {
        Assert-PublishPrerequisites -Spec $Spec
    }

    if (-not $Spec.SkipTests) {
        Invoke-UnitTests -Spec $Spec
    }

    $artifacts = [System.Collections.Generic.List[pscustomobject]]::new()
    foreach ($rid in $Spec.Rids) {
        $publishDir = Invoke-DotnetPublish -Spec $Spec -Rid $rid
        $artifact = New-ReleasePackage `
            -Rid $rid `
            -Version $Spec.Version `
            -AssemblyVersion $Spec.AssemblyVersion `
            -PublishDir $publishDir `
            -OutputDir $Spec.OutputDir
        Remove-Item -LiteralPath $publishDir -Recurse -Force
        $artifacts.Add($artifact)
    }

    Remove-EmptyDirectory -Path (Join-Path $Spec.OutputDir 'publish')
    Remove-EmptyDirectory -Path (Join-Path $Spec.OutputDir 'stage')

    if ($Spec.Mode -eq 'Publish') {
        Publish-GitHubRelease -Spec $Spec -Artifacts $artifacts.ToArray()
    }

    foreach ($artifact in $artifacts) {
        Write-Host "Packaged $($artifact.Rid): $($artifact.ArchivePath) ($($artifact.Sha256))"
    }

    return $artifacts.ToArray()
}

Export-ModuleMember `
    -Function @('Get-HostRid', 'Resolve-ReleaseSpec', 'New-ReleasePackage', 'Publish-GitHubRelease', 'Invoke-Release') `
    -Variable @('TargetSpecs')
