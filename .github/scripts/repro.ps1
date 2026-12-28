param($case)
$ErrorActionPreference = 'Stop'
$msi = "$env:RUNNER_TEMP\fc.msi"
Invoke-WebRequest 'https://github.com/Noki-Asakuri/FileConverter/releases/download/v2.4.2/FileConverter-2.4.2-x64-setup.msi' -OutFile $msi
$install = Start-Process msiexec -ArgumentList "/i `"$msi`" /qn" -Wait -PassThru
"Install exit code: $($install.ExitCode)"
$exe = "$env:ProgramFiles\File Converter\FileConverter.exe"
$data = "$env:LOCALAPPDATA\FileConverter"
$dir = (New-Item -ItemType Directory "$env:RUNNER_TEMP\files").FullName
Add-Type -AssemblyName System.Drawing
$bitmap = [Drawing.Bitmap]::new(64, 64)
# Run the click handler of the installed Explorer extension.
Set-Content "$env:RUNNER_TEMP\click.ps1" @'
param($file)
$type = [Reflection.Assembly]::LoadFrom("$env:ProgramFiles\File Converter\FileConverterExtension.dll").GetType('FileConverterExtension.FileConverterExtension')
$extension = [Activator]::CreateInstance($type)
$base = $type
while ($base -and -not ($field = $base.GetField('selectedItemPaths', 'NonPublic,Instance'))) { $base = $base.BaseType }
$field.SetValue($extension, [Collections.Generic.List[string]]@($file))
$flags = [Reflection.BindingFlags]'NonPublic,Instance'
[void]$type.GetMethod('CanShowMenu', $flags).Invoke($extension, $null)
$menu = $type.GetMethod('CreateMenu', $flags).Invoke($extension, $null)
($menu.Items[0].DropDownItems | Where-Object { $_.Text -and $_.Text.Trim([char]0x200B) -eq 'To Jpg' }).PerformClick()
'@
function Test-Convert($name, [switch]$Click) {
    $file = "$dir\$name.png"; $bitmap.Save($file); $since = Get-Date
    $before = @(Get-Process FileConverter -ErrorAction SilentlyContinue).Id
    if ($Click) { Start-Process powershell.exe -ArgumentList "-NoProfile -STA -ExecutionPolicy Bypass -File `"$env:RUNNER_TEMP\click.ps1`" `"$file`"" }
    else { $process = Start-Process $exe -ArgumentList "--conversion-preset `"To Jpg`" `"$file`"" -PassThru; $null = $process.Handle }
    $windows = @{}
    for ($i = 0; $i -lt 40 -and -not (Test-Path "$dir\$name.jpg"); $i++) {
        Start-Sleep -Milliseconds 250
        Get-Process FileConverter -ErrorAction SilentlyContinue | Where-Object { $_.Id -notin $before -and $_.MainWindowTitle } | ForEach-Object { $windows[$_.MainWindowTitle] = 1 }
    }
    $code = if ($Click) { 'n/a' } elseif ($process.HasExited) { '0x{0:X8}' -f $process.ExitCode } else { 'running' }
    "RESULT [$case] ${name}: converted=$(Test-Path "$dir\$name.jpg") exit=$code windows='$($windows.Keys -join '; ')'"
    if (-not (Test-Path "$dir\$name.jpg")) {
        Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime'; StartTime = $since } -MaxEvents 1 -ErrorAction SilentlyContinue | ForEach-Object Message
    }
}
function Set-Old($filter) { Get-ChildItem $data -Directory -Filter $filter | ForEach-Object { $_.CreationTime = (Get-Date).AddDays(-2); "Aged $($_.Name)" } }
if ($case -eq 'baseline') { Test-Convert 'direct'; Test-Convert 'click' -Click }
if ($case -eq 'old-logs') { Set-Old 'Diagnostics-*'; Test-Convert 'direct' }
if ($case -eq 'other-open') {
    $open = Start-Process $exe -ArgumentList '--settings' -PassThru
    Start-Sleep 5
    Test-Convert 'open-less-than-a-day' 
    Set-Old "Diagnostics-*-$($open.Id)"
    Test-Convert 'open-two-days-direct'
    Test-Convert 'open-two-days-click' -Click
    $open | Stop-Process -Force; $open.WaitForExit()
    Test-Convert 'after-closing-it'
}
