#Requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$testsDir = Join-Path $PSScriptRoot 'Tue.Tests'
$exe = Join-Path $testsDir 'bin' 'Debug' 'net11.0' ($IsWindows ? 'Tue.Tests.exe' : 'Tue.Tests')
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
    [Console]::Error.WriteLine("Missing $exe. Build tests/Tue.Tests first.")
    exit 1
}

$groups = @(foreach ($folder in Get-ChildItem -LiteralPath $testsDir -Directory) {
    $files = @(Get-ChildItem -LiteralPath $folder.FullName -File -Filter '*Tests.cs')
    if ($files.Count -eq 0) { continue }
    if ($files.Count -ge 8) {
        foreach ($file in $files) {
            [pscustomobject]@{
                Name  = "$($folder.Name).$($file.BaseName)"
                Lines = [System.IO.File]::ReadAllLines($file.FullName).Length
            }
        }
    } else {
        $lines = 0
        foreach ($file in $files) {
            $lines += [System.IO.File]::ReadAllLines($file.FullName).Length
        }
        [pscustomobject]@{
            Name  = $folder.Name
            Lines = $lines
        }
    }
})

if ($groups.Count -eq 0) {
    [Console]::Error.WriteLine("No test folders found in $testsDir.")
    exit 1
}

$ordered = $groups | Sort-Object @{ Expression = 'Lines'; Descending = $true }, @{ Expression = 'Name'; Descending = $false }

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
        Write-Output "ok   $($result.Name):$succeeded"
    } else {
        $status = 1
        Write-Output "FAIL $($result.Name)"
        $result.Lines | Where-Object { $_ -notmatch '^skipped' } | Write-Output
    }
}

exit $status
