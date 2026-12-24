# Run real conversions with the built application. Meant for a CI machine: it overwrites the user settings.
$ErrorActionPreference = 'Stop'
$bin = (Resolve-Path 'Application/FileConverter/bin/x64/Release').Path
$exe = "$bin\FileConverter.exe"
$dir = (New-Item -ItemType Directory "$env:RUNNER_TEMP\smoke").FullName

New-Item 'HKCU:\Software\FileConverter' -Force | Set-ItemProperty -Name Path -Value $exe
New-Item -ItemType Directory "$env:LOCALAPPDATA\FileConverter" -Force | Out-Null

function Preset($name, $type, $extension, $action, $settings) {
    $xml = ($settings.GetEnumerator() | ForEach-Object { "<Settings Key=`"$($_.Key)`" Value=`"$($_.Value)`" />" }) -join ''
    "<ConversionPreset Name=`"$name`" OutputType=`"$type`"><InputTypes>$extension</InputTypes><InputPostConversionAction>$action</InputPostConversionAction>$xml<OutputFileNameTemplate>(p)(f)</OutputFileNameTemplate></ConversionPreset>"
}

$presets = @(
    # Encode in real time, long enough to fill the pipe where ffmpeg writes its progress.
    Preset 'Long' 'Mkv' 'mp4' 'None' @{ EnableFFMPEGCustomCommand = 'True'; FFMPEGCustomCommand = '-vf realtime -preset ultrafast' }
    Preset 'Wav8' 'Wav' 'mp3' 'None' @{ AudioEncodingMode = 'Wav8' }
    Preset 'Fail' 'Mp4' 'mp4' 'Delete' @{ EnableFFMPEGCustomCommand = 'True'; FFMPEGCustomCommand = '-c:v doesnotexist' }
) -join ''
Set-Content "$env:LOCALAPPDATA\FileConverter\Settings.user.xml" "<?xml version=`"1.0`" encoding=`"utf-8`"?><Settings SerializationVersion=`"4`"><MaximumNumberOfSimultaneousConversions>1</MaximumNumberOfSimultaneousConversions>$presets<ExitApplicationWhenConversionsFinished>true</ExitApplicationWhenConversionsFinished><CheckUpgradeAtStartup>false</CheckUpgradeAtStartup></Settings>"

& "$bin\ffmpeg.exe" -v error -f lavfi -i testsrc=d=30:r=10 -pix_fmt yuv420p "$dir\long.mp4"
& "$bin\ffmpeg.exe" -v error -f lavfi -i sine=d=2 "$dir\sound.mp3"
Copy-Item "$dir\long.mp4" "$dir\keep.mp4"

function Convert-File($preset, $file) {
    Start-Process $exe -ArgumentList "--conversion-preset `"$preset`" `"$dir\$file`"" -PassThru
    Start-Sleep 2 # The diagnostics folder is named after the current second.
}

$long = Convert-File 'Long' 'long.mp4'
$wav = Convert-File 'Wav8' 'sound.mp3'
$fail = Convert-File 'Fail' 'keep.mp4'

$errors = @()
# The application exits by itself only when the conversion succeeds.
if (-not $wav.WaitForExit(30000)) { $errors += '8-bit wav conversion failed.' }
if (-not $long.WaitForExit(60000)) { $errors += 'Long conversion failed or is stuck.' }
if ($fail.HasExited) { $errors += 'The conversion that should fail did not.' }
$long, $wav, $fail | Where-Object { -not $_.HasExited } | Stop-Process -Force
Get-Process ffmpeg -ErrorAction SilentlyContinue | Stop-Process -Force

foreach ($output in 'long.mkv', 'sound.wav') {
    if (-not (Test-Path "$dir\$output")) { $errors += "$output is missing." }
}

$kept = (Get-ChildItem $dir -Filter 'keep*').Name -join ', '
if ($kept -ne 'keep.mp4') { $errors += "After a failure, expected only keep.mp4 but found: $kept." }

Get-ChildItem $dir | Format-Table Name, Length
if ($errors) {
    "Exit codes: long $($long.ExitCode), wav $($wav.ExitCode), fail $($fail.ExitCode)"
    Get-ChildItem "$env:LOCALAPPDATA\FileConverter" -Recurse -Filter *.log | ForEach-Object { "--- $($_.FullName)"; Get-Content $_.FullName -Tail 40 }
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime' } -MaxEvents 5 -ErrorAction SilentlyContinue | ForEach-Object Message
    throw ($errors -join "`n")
}
