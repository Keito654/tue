#Requires -Version 7.0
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
    [switch]$AllowDirty
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path $PSScriptRoot 'Release.psm1') -Force

$specParams = @{
    Version    = $Version
    Draft      = $Draft
    Prerelease = $Prerelease
    LocalOnly  = $LocalOnly
    DryRun     = $DryRun
    SkipTests  = $SkipTests
    AllowDirty = $AllowDirty
}
if ($PSBoundParameters.ContainsKey('Rid'))       { $specParams['Rid']       = $Rid }
if ($PSBoundParameters.ContainsKey('Tag'))       { $specParams['Tag']       = $Tag }
if ($PSBoundParameters.ContainsKey('Title'))     { $specParams['Title']     = $Title }
if ($PSBoundParameters.ContainsKey('NotesFile')) { $specParams['NotesFile'] = $NotesFile }
if ($PSBoundParameters.ContainsKey('Repo'))      { $specParams['Repo']      = $Repo }
if ($PSBoundParameters.ContainsKey('Target'))    { $specParams['Target']    = $Target }
if ($PSBoundParameters.ContainsKey('OutputDir')) { $specParams['OutputDir'] = $OutputDir }

$spec = Resolve-ReleaseSpec @specParams
$null = Invoke-Release -Spec $spec
