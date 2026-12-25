# The published version 2.3 loses some files when it upgrades the version 2.2: check that the new version repairs it.
. "$PSScriptRoot/common.ps1"

Install (Get-Version22) -AllowSkippedFiles | Out-Null
Install (Get-Version23) -AllowSkippedFiles | Out-Null
if (Test-Path "$installFolder\Magick.Native-Q16-x64.dll") { throw 'The installation should be broken by the version 2.3.' }

$new = Wait-Installer
$extracted = Expand-Installer $new
Install $new | Out-Null
Test-InstalledFiles $extracted
Write-Host 'A broken installation of the version 2.3 is repaired.'