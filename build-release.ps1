<#
  Builds the release zip: dist\TaskbarGroupsPlus-<version>.zip
  Used by the GitHub release workflow; also works locally.

  Usage:  powershell -ExecutionPolicy Bypass -File build-release.ps1 -Version 1.0.0
#>
param([Parameter(Mandatory = $true)][string]$Version)
$ErrorActionPreference = 'Stop'
$repo = $PSScriptRoot
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

$out = Join-Path $repo 'publish'
$dist = Join-Path $repo 'dist'
foreach ($d in $out, $dist) { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }

& $dotnet publish (Join-Path $repo 'src\TaskbarGroups') -c Release -o $out --nologo -v q `
    "-p:Version=$Version" -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

Copy-Item (Join-Path $repo 'LICENSE') (Join-Path $out 'LICENSE.txt')
# files.txt lists the program files, so updates can remove ones a later version drops.
& (Join-Path $repo 'write-manifest.ps1') $out
New-Item -ItemType Directory $dist | Out-Null
$zip = Join-Path $dist "TaskbarGroupsPlus-$Version.zip"
Compress-Archive (Join-Path $out '*') $zip
Write-Host "Built $zip"
