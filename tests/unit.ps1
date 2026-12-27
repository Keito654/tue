#Requires -Version 7.0
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$testsDir = Join-Path $PSScriptRoot 'Tue.Tests'
$exe = Join-Path $testsDir 'bin' 'Debug' 'net11.0' ($IsWindows ? 'Tue.Tests.exe' : 'Tue.Tests')
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
    [Console]::Error.WriteLine("Missing $exe. Build tests/Tue.Tests first.")
    exit 1
}
if (-not $env:TUE_SLOW_WORK) { $env:TUE_SLOW_WORK = '250,150' }

function Get-GroupWeight([System.IO.FileInfo[]]$Files) {
    $lines = 0; $conf = 0; $mf = 0; $git = 0; $app = 0
    foreach ($file in $Files) {
        $content = [System.IO.File]::ReadAllLines($file.FullName)
        $lines += $content.Length
        foreach ($line in $content) {
            if ($line -cmatch 'Repo\.Conflict\(') { $conf++ }
            if ($line -cmatch 'merge-file') { $mf++ }
            if ($line -cmatch 'AppWithCommit|Repo\.Create|Git\(|LspApp') { $git++ }
            if ($line -cmatch 'new TestApp|Start\(|Opened\(|Open\(') { $app++ }
        }
    }
    return $conf * 1500 + $mf * 8000 + $git * 250 + $app * 100 + $lines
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
$procs = [Math]::Min($ordered.Count, [Environment]::ProcessorCount)
$buckets = @(for ($i = 1; $i -le $procs; $i++) {
    [pscustomobject]@{
        Id     = $i
        Weight = 0
        Names  = [System.Collections.Generic.List[string]]::new()
    }
})
foreach ($item in $ordered) {
    $target = $buckets[0]
    for ($i = 1; $i -lt $buckets.Count; $i++) {
        if ($buckets[$i].Weight -lt $target.Weight) { $target = $buckets[$i] }
    }
    $target.Weight += $item.Weight
    $target.Names.Add($item.Name)
}
$jobs = @(foreach ($bucket in $buckets) {
    [pscustomobject]@{
        Id     = $bucket.Id
        Name   = ($bucket.Names -join ',')
        Filter = (($bucket.Names | ForEach-Object { "FullyQualifiedName~Tue.Tests.$_." }) -join '|')
    }
})

$results = $jobs | ForEach-Object -ThrottleLimit $procs -Parallel {
    $ErrorActionPreference = 'Continue'
    $PSNativeCommandUseErrorActionPreference = $false
    Set-Location -LiteralPath $using:testsDir
    $output = & $using:exe --no-ansi --progress off --filter $_.Filter 2>&1
    [pscustomobject]@{
        Id       = $_.Id
        Name     = $_.Name
        ExitCode = $LASTEXITCODE
        Lines    = @(if ($null -ne $output) { foreach ($line in $output) { "$line" } })
    }
}

$status = 0
foreach ($result in $results | Sort-Object Id) {
    if ($result.ExitCode -eq 0) {
        $succeeded = ($result.Lines | Where-Object { $_ -like '*succeeded:*' }) -join "`n"
        $duration = ($result.Lines | Where-Object { $_ -like '*duration:*' }) -join "`n"
        Write-Output "ok   [$($result.Id)] $($result.Name):$succeeded$duration"
    } else {
        $status = 1
        Write-Output "FAIL [$($result.Id)] $($result.Name)"
        $result.Lines | Where-Object { $_ -notmatch '^skipped' } | Write-Output
    }
}

exit $status
