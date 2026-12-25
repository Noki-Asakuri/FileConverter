# Install the version 2.2, upgrade it, then check the installed files. Run it after smoke-test.ps1, it uses its files and settings.
$ErrorActionPreference = 'Stop'

function Download($url, $path) { Invoke-WebRequest $url -OutFile $path -MaximumRetryCount 5 -RetryIntervalSec 10 }

$old = "$env:RUNNER_TEMP\FileConverter-2.2.msi"
Download 'https://github.com/Tichau/FileConverter/releases/download/v2.2/FileConverter-2.2-x64-setup.msi' $old
$broken = "$env:RUNNER_TEMP\FileConverter-2.3.msi"
Download 'https://github.com/Noki-Asakuri/FileConverter/releases/download/v2.3/FileConverter-2.3-x64-setup.msi' $broken
if ((Get-FileHash $old).Hash -ne '78bb9755b35a94e59a72f299b6b63b5da472deb5c2b03ce016e5fe9f116a3554') { throw 'Unexpected installer for the version 2.2.' }
if ((Get-FileHash $broken).Hash -ne '4257b907bae9a1d39d5982b7e1d964c668557c83dd507ed03e43654a63709cad') { throw 'Unexpected installer for the version 2.3.' }
$new = (Get-Item 'Installer/bin/x64/Release/*.msi').FullName

function Install($msi) {
    $log = "$msi.log"
    $process = Start-Process msiexec -ArgumentList "/i `"$msi`" /qn /norestart /l*v `"$log`"" -Wait -PassThru
    $skipped = @(Select-String -Path $log -Pattern 'Disallowing installation')
    if ($skipped -and $msi -eq $new) { throw "The installer skips some files: $($skipped[0].Line)" }
    if ($process.ExitCode -notin 0, 3010) { Get-Content $log -Tail 80; throw "The installation of $msi failed: $($process.ExitCode)." }
    Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*' | Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -eq 'File Converter' }
}

function Measure-Conversion($version, $exe, $title, $preset, $files, $outputs) {
    $folder = (New-Item -ItemType Directory "$env:RUNNER_TEMP\upgrade-$version-$preset").FullName
    Copy-Item $files $folder
    $arguments = (Get-ChildItem $folder | ForEach-Object { "`"$($_.FullName)`"" }) -join ' '
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $process = Start-Process $exe -ArgumentList "--conversion-preset `"$preset`" $arguments" -PassThru
    # The application exits by itself only when the conversion succeeds.
    if (-not $process.WaitForExit(150000)) { $process | Stop-Process -Force; throw "$title failed with the version $version." }
    $results = @(Get-ChildItem $folder -Exclude (Split-Path $files -Leaf))
    if ($results.Count -ne $outputs) { throw "$title should create $outputs files with the version $version but created $($results.Count)." }
    Write-Host ('Version {0}: {1} in {2:n1}s ({3:n1} MB)' -f $version, $title, $watch.Elapsed.TotalSeconds, (($results | Measure-Object Length -Sum).Sum / 1MB))
}

function Measure-Conversions($version, $exe) {
    Measure-Conversion $version $exe 'Pdf of 40 pages to png' 'ToPng' "$env:RUNNER_TEMP\report.pdf" 40
    Measure-Conversion $version $exe '20 photos of 24 MP to webp, scaled to 25%' 'Quarter' @(1..20 | ForEach-Object { "$env:RUNNER_TEMP\photo$_.jpg" }) 20
}

# Use the default number of simultaneous conversions of the version 2.2.
$settings = "$env:LOCALAPPDATA\FileConverter\Settings.user.xml"
(Get-Content $settings -Raw) -replace '<MaximumNumberOfSimultaneousConversions>\d+', '<MaximumNumberOfSimultaneousConversions>2' | Set-Content $settings

$extracted = (Get-ChildItem "$env:RUNNER_TEMP\install" -Recurse -Filter FileConverter.exe).DirectoryName
Set-Content "$env:RUNNER_TEMP\report.ps" @'
/Times-Roman findfont 11 scalefont setfont
40 {
  0 1 54 { 13 mul 60 add 50 exch moveto (Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore) show } for
  0 1 140 { dup 140 div 0.4 0.6 setrgbcolor 300 add 20 3 15 rectfill } for
  0 setgray showpage
} repeat
'@
& "$extracted\gswin64c.exe" -q -sDEVICE=pdfwrite -sPAPERSIZE=a4 -o "$env:RUNNER_TEMP\report.pdf" "$env:RUNNER_TEMP\report.ps"
if ($LASTEXITCODE -ne 0) { throw 'Can not create the test document.' }

# Load a translation from a program next to the application, with the same configuration. Only for information: it doesn't work with the
# version 2.2 either, because nothing tells .NET to search in the Languages folder.
Set-Content "$env:RUNNER_TEMP\language.cs" @'
class Program
{
    static void Main()
    {
        var resources = new System.Resources.ResourceManager("FileConverter.Properties.Resources", System.Reflection.Assembly.Load("FileConverter"));
        System.Console.Write(resources.GetString("ConversionStateFailed", new System.Globalization.CultureInfo("fr-FR")) != resources.GetString("ConversionStateFailed", System.Globalization.CultureInfo.InvariantCulture));
    }
}
'@
function Show-Translation($version, $folder) {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" -nologo "-out:$folder\language.exe" "$env:RUNNER_TEMP\language.cs"
    Copy-Item "$folder\FileConverter.exe.config" "$folder\language.exe.config"
    Write-Host "Version ${version}: translations loaded: $(& "$folder\language.exe")"
    Remove-Item "$folder\language.exe", "$folder\language.exe.config"
}

& "$extracted\ffmpeg.exe" -v error -f lavfi -i "testsrc2=s=1920x1080:d=15:r=30,noise=alls=12:allf=t" -f lavfi -i sine=d=15 -pix_fmt yuv420p -c:v libx264 -preset ultrafast -c:a aac "$env:RUNNER_TEMP\film.mkv"
& "$extracted\ffmpeg.exe" -v error -f lavfi -i "testsrc2=s=6000x4000,noise=alls=12" -frames:v 1 -q:v 3 "$env:RUNNER_TEMP\photo1.jpg"
2..20 | ForEach-Object { Copy-Item "$env:RUNNER_TEMP\photo1.jpg" "$env:RUNNER_TEMP\photo$_.jpg" }

$product = Install $old
$folder = "$env:ProgramFiles\File Converter"
$product | Format-List DisplayName, DisplayVersion
Measure-Conversions $product.DisplayVersion "$folder\FileConverter.exe"
Show-Translation $product.DisplayVersion $folder

$products = @(Install $new)
$products | Format-List DisplayName, DisplayVersion
if ($products.Count -ne 1) { throw "$($products.Count) versions are installed after the upgrade." }

if ((Get-Content $settings -Raw) -notmatch '<MaximumNumberOfSimultaneousConversions>0<') { throw 'The settings have not been migrated.' }

function Get-Hashes($root) { Get-ChildItem $root -Recurse -File | ForEach-Object { "$($_.FullName.Substring($root.Length)) $((Get-FileHash $_.FullName).Hash)" } }
function Test-InstalledFiles {
    $differences = Compare-Object @(Get-Hashes $extracted) @(Get-Hashes $folder)
    if ($differences) { $differences | Format-Table -AutoSize | Out-Host; throw 'The installed files are not the ones of the installer after the upgrade.' }
}
Test-InstalledFiles
Measure-Conversions $products[0].DisplayVersion "$folder\FileConverter.exe"

# The version 2.2 is stuck with the long videos, so compare with the normal conversion of the new version.
Measure-Conversion 'new' "$folder\FileConverter.exe" 'Video of 15s, mkv to mp4' 'ToMp4' "$env:RUNNER_TEMP\film.mkv" 1
(Get-Content $settings -Raw) -replace '<CopyStreamsWhenPossible>true', '<CopyStreamsWhenPossible>false' | Set-Content $settings
Measure-Conversion 'new-without-copy' "$folder\FileConverter.exe" 'Video of 15s, mkv to mp4' 'ToMp4' "$env:RUNNER_TEMP\film.mkv" 1
Show-Translation $products[0].DisplayVersion $folder

# The published version 2.3 loses some files when it upgrades the version 2.2: check that the new version repairs it.
Start-Process msiexec -ArgumentList "/x `"$new`" /qn /norestart" -Wait
if (Test-Path "$folder\FileConverter.exe") { throw 'The application is still there after the uninstallation.' }
Install $old | Out-Null
Install $broken | Out-Null
if (Test-Path "$folder\Magick.Native-Q16-x64.dll") { throw 'The installation should be broken by the version 2.3.' }
Install $new | Out-Null
Test-InstalledFiles
Write-Host 'A broken installation of the version 2.3 is repaired.'
