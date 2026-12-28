$ErrorActionPreference = 'Continue'
$base = 'https://github.com/Noki-Asakuri/FileConverter/releases/download'
foreach ($v in '2.4.1', '2.4.2') {
    Invoke-WebRequest "$base/v$v/FileConverter-$v-x64-setup.msi" -OutFile "$env:RUNNER_TEMP\$v.msi"
}
$data = "$env:LOCALAPPDATA\FileConverter"
$dir = (New-Item -ItemType Directory "$env:RUNNER_TEMP\files").FullName
Add-Type -AssemblyName System.Drawing
$bitmap = [Drawing.Bitmap]::new(64, 64)
function Try-Convert($name, [scriptblock]$start) {
    $file = "$dir\$name.png"; $bitmap.Save($file)
    $since = Get-Date
    $process = & $start $file
    for ($i = 0; $i -lt 60 -and -not (Test-Path "$dir\$name.jpg"); $i++) { Start-Sleep -Milliseconds 250; if ($process -and $process.HasExited) { Start-Sleep 1; break } }
    $code = if ($process -and $process.HasExited) { '0x{0:X}' -f $process.ExitCode } else { 'running' }
    Write-Host "RESULT $name : converted=$(Test-Path "$dir\$name.jpg") process=$code"
    if (-not (Test-Path "$dir\$name.jpg")) {
        Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime'; StartTime = $since } -MaxEvents 1 -ErrorAction SilentlyContinue | ForEach-Object { Write-Host $_.Message }
    }
}
$exe = "$env:ProgramFiles\File Converter\FileConverter.exe"
$direct = { param($file) Start-Process $exe -ArgumentList "--conversion-preset `"To Jpg`" `"$file`"" -PassThru }
# The code run by the click in the menu of the explorer, in the installed extension.
Set-Content "$env:RUNNER_TEMP\click.ps1" @'
param($file)
$assembly = [Reflection.Assembly]::LoadFrom("$env:ProgramFiles\File Converter\FileConverterExtension.dll")
$type = $assembly.GetType('FileConverterExtension.FileConverterExtension')
$extension = [Activator]::CreateInstance($type)
$base = $type
while ($base -and -not ($field = $base.GetField('selectedItemPaths', 'NonPublic,Instance'))) { $base = $base.BaseType }
$field.SetValue($extension, [Collections.Generic.List[string]]@($file))
$flags = [Reflection.BindingFlags]'NonPublic,Instance'
"can show: $($type.GetMethod('CanShowMenu', $flags).Invoke($extension, $null))"
$menu = $type.GetMethod('CreateMenu', $flags).Invoke($extension, $null)
$item = $menu.Items[0].DropDownItems | Where-Object { $_.Text -and $_.Text.Trim([char]0x200B) -eq 'To Jpg' }
"item: $($item.Text) enabled $($item.Enabled)"
$item.PerformClick()
'@
$click = { param($file) powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File "$env:RUNNER_TEMP\click.ps1" $file | Out-Host }

Start-Process msiexec -ArgumentList "/i `"$env:RUNNER_TEMP\2.4.1.msi`" /qn" -Wait
Try-Convert 'old-direct' $direct
Try-Convert 'old-click' $click
Start-Process msiexec -ArgumentList "/i `"$env:RUNNER_TEMP\2.4.2.msi`" /qn" -Wait
Write-Host "Installed: $((& $exe --version) -join '') $((Get-FileHash $exe).Hash)"
Try-Convert 'new-direct' $direct
Try-Convert 'new-click' $click
Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' AppsUseLightTheme 0 -ErrorAction SilentlyContinue
Try-Convert 'dark' $direct

# Old logs that nothing uses.
Get-Process FileConverter -ErrorAction SilentlyContinue | Stop-Process -Force
Get-ChildItem $data -Directory -Filter 'Diagnostics-*' | ForEach-Object { $_.CreationTime = (Get-Date).AddDays(-2) }
Try-Convert 'old-logs' $direct
# Another File Converter open for two days.
$open = Start-Process $exe -ArgumentList '--settings' -PassThru
Start-Sleep 5
Get-ChildItem $data -Directory -Filter "Diagnostics-*-$($open.Id)" | ForEach-Object { $_.CreationTime = (Get-Date).AddDays(-2); Write-Host "Aged $($_.Name)" }
Try-Convert 'other-open-direct' $direct
Try-Convert 'other-open-click' $click
$open | Stop-Process -Force
Start-Sleep 1
Try-Convert 'other-closed' $direct
