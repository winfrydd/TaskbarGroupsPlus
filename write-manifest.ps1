<#
  Writes files.txt into a built program folder: one relative path per line, files.txt included.
  The app's updater and get.ps1 use it to delete program files a newer version no longer ships.
#>
param([Parameter(Mandatory = $true)][string]$Dir)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path $Dir).Path.TrimEnd('\')
$files = @(Get-ChildItem $root -Recurse -File | Where-Object Name -ne 'files.txt' |
    ForEach-Object { $_.FullName.Substring($root.Length + 1) }) + 'files.txt'
[IO.File]::WriteAllLines((Join-Path $root 'files.txt'), [string[]]($files | Sort-Object))
