#Requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$testsDir = Join-Path $PSScriptRoot 'Tue.Tests'
$exe = Join-Path $testsDir 'bin' 'Debug' 'net11.0' ($IsWindows ? 'Tue.Tests.exe' : 'Tue.Tests')
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
    [Console]::Error.WriteLine("Missing $exe. Build tests/Tue.Tests first.")
    exit 1
}

$heavyPattern = 'AppWithCommit|Repo\.|LspApp|new TestApp|Git\(|MergeFile'
function Get-GroupWeight([System.IO.FileInfo[]]$Files) {
    $lines = 0
    $heavy = 0
    foreach ($file in $Files) {
        $content = [System.IO.File]::ReadAllLines($file.FullName)
        $lines += $content.Length
        foreach ($line in $content) {
            if ($line -cmatch $heavyPattern) { $heavy++ }
        }
    }
    return $heavy * 200 + $lines
}

$groups = @(foreach ($folder in Get-ChildItem -LiteralPath $testsDir -Directory) {
    $files = @(Get-ChildItem -LiteralPath $folder.FullName -File -Filter '*Tests.cs')
    if ($files.Count -eq 0) { continue }
    if ($files.Count -ge 7) {
        foreach ($file in $files) {
            [pscustomobject]@{
                Name   = "$($folder.Name).$($file.BaseName)"
                Weight = Get-GroupWeight @($file)
            }
        }
    } else {
        [pscustomobject]@{
            Name   = $folder.Name
            Weight = Get-GroupWeight $files
        }
    }
})

if ($groups.Count -eq 0) {
    [Console]::Error.WriteLine("No test folders found in $testsDir.")
    exit 1
}

$ordered = $groups | Sort-Object @{ Expression = 'Weight'; Descending = $true }, @{ Expression = 'Name'; Descending = $false }

$results = $ordered | ForEach-Object -ThrottleLimit ([Environment]::ProcessorCount) -Parallel {
    $ErrorActionPreference = 'Continue'
    $PSNativeCommandUseErrorActionPreference = $false
    Set-Location -LiteralPath $using:testsDir
    $name = $_.Name
    $output = & $using:exe --no-ansi --progress off --filter "FullyQualifiedName~Tue.Tests.$name." 2>&1
    [pscustomobject]@{
        Name     = $name
        ExitCode = $LASTEXITCODE
        Lines    = @(if ($null -ne $output) { foreach ($line in $output) { "$line" } })
    }
}

$status = 0
foreach ($result in $results | Sort-Object Name) {
    if ($result.ExitCode -eq 0) {
        $succeeded = ($result.Lines | Where-Object { $_ -like '*succeeded:*' }) -join "`n"
        $duration = ($result.Lines | Where-Object { $_ -like '*duration:*' }) -join "`n"
        Write-Output "ok   $($result.Name):$succeeded$duration"
    } else {
        $status = 1
        Write-Output "FAIL $($result.Name)"
        $result.Lines | Where-Object { $_ -notmatch '^skipped' } | Write-Output
    }
}

exit $status
