<#
  Builds Taskbar Groups and installs it into an existing (or new) program folder.

  - Backs up the target folder first (to <target>\backups\<date>, newest 3 kept).
  - Keeps your groups (config\) and shortcuts (Shortcuts\); replaces only program files.
  - Taskbar pins keep working as long as the folder path stays the same.

  Usage:  powershell -ExecutionPolicy Bypass -File install.ps1 -Target D:\Programs\TaskbarGroups
#>
param(
    [Parameter(Mandatory = $true)][string]$Target,
    [switch]$NoBackup
)
$ErrorActionPreference = 'Stop'
$repo = $PSScriptRoot
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
$out = Join-Path $repo 'publish'

# Deletes program files listed in the installed files.txt that the new build no longer has.
function Remove-Stale([string]$Target, [string]$NewDir) {
    $old = Join-Path $Target 'files.txt'
    if (-not (Test-Path $old)) { return }
    $new = Get-Content (Join-Path $NewDir 'files.txt')
    foreach ($rel in Get-Content $old) {
        if (-not $rel -or $rel -in $new -or [IO.Path]::IsPathRooted($rel) -or $rel -match '\.\.' -or
            $rel -match '^(config|Shortcuts|backups|\.update)\\') { continue }
        $p = Join-Path $Target $rel
        if (Test-Path $p -PathType Leaf) { Remove-Item $p -Force }
    }
}

Write-Host "Building..."
& $dotnet publish (Join-Path $repo 'src\TaskbarGroups') -c Release -o $out -v q --nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

$running = Get-Process TaskbarGroups -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$Target*" }
if ($running) { throw "Taskbar Groups is running from $Target. Close it first." }

if ((Test-Path $Target) -and -not $NoBackup) {
    # Backups live inside the program folder (backups\<date>), newest 3 kept.
    $backups = Join-Path $Target 'backups'
    $backup = Join-Path $backups (Get-Date -Format yyyyMMdd-HHmmss)
    Write-Host "Backing up to $backup"
    New-Item -ItemType Directory -Force $backup | Out-Null
    Get-ChildItem $Target -Force | Where-Object { $_.Name -notin 'backups', '.update' } |
        Copy-Item -Destination $backup -Recurse
    Get-ChildItem $backups -Directory | Sort-Object Name -Descending | Select-Object -Skip 3 |
        Remove-Item -Recurse -Force
}
New-Item -ItemType Directory -Force $Target | Out-Null

# Files left behind by the original (tjackenpacken) version that this build no longer uses.
$obsolete = 'ChinhDo.Transactions.FileManager.dll', 'Microsoft.WindowsAPICodePack.dll',
            'Microsoft.WindowsAPICodePack.Shell.dll', 'TaskbarGroups.exe.config', 'TaskbarGroups.pdb',
            'Windows.winmd', 'JITComp'
foreach ($o in $obsolete) {
    $p = Join-Path $Target $o
    if (Test-Path $p) { Remove-Item $p -Recurse -Force }
}

Copy-Item (Join-Path $repo 'LICENSE') (Join-Path $out 'LICENSE.txt')
& (Join-Path $repo 'write-manifest.ps1') $out
Remove-Stale -Target $Target -NewDir $out
Copy-Item (Join-Path $out '*') $Target -Recurse -Force
Remove-Item $out -Recurse -Force
Write-Host "Installed to $Target"
