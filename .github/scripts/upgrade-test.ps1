# Install the version 2.2, upgrade it, then check the installed files. Run it after smoke-test.ps1, it uses its files and settings.
$ErrorActionPreference = 'Stop'

$old = "$env:RUNNER_TEMP\FileConverter-2.2.msi"
Invoke-WebRequest 'https://github.com/Tichau/FileConverter/releases/download/v2.2/FileConverter-2.2-x64-setup.msi' -OutFile $old
if ((Get-FileHash $old).Hash -ne '78bb9755b35a94e59a72f299b6b63b5da472deb5c2b03ce016e5fe9f116a3554') { throw 'Unexpected installer for the version 2.2.' }
$new = (Get-Item 'Installer/bin/x64/Release/*.msi').FullName

function Install($msi) {
    $log = "$msi.log"
    $process = Start-Process msiexec -ArgumentList "/i `"$msi`" /qn /norestart /l*v `"$log`"" -Wait -PassThru
    $skipped = @(Select-String -Path $log -Pattern 'Disallowing installation')
    if ($skipped) { throw "The installer skips some files: $($skipped[0].Line)" }
    if ($process.ExitCode -notin 0, 3010) { Get-Content $log -Tail 80; throw "The installation of $msi failed: $($process.ExitCode)." }
    Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*' | Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -eq 'File Converter' }
}

function Measure-Conversion($version, $exe) {
    $folder = (New-Item -ItemType Directory "$env:RUNNER_TEMP\upgrade-$version").FullName
    Copy-Item "$env:RUNNER_TEMP\report.pdf" $folder
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $process = Start-Process $exe -ArgumentList "--conversion-preset `"ToPng`" `"$folder\report.pdf`"" -PassThru
    # The application exits by itself only when the conversion succeeds.
    if (-not $process.WaitForExit(150000)) { $process | Stop-Process -Force; throw "The conversion with the version $version failed." }
    $images = @(Get-ChildItem $folder -Filter *.png)
    if ($images.Count -ne 40) { throw "Expected 40 images with the version $version but found $($images.Count)." }
    Write-Host ('Version {0}: 40 pages to png in {1:n1}s ({2:n1} MB)' -f $version, $watch.Elapsed.TotalSeconds, (($images | Measure-Object Length -Sum).Sum / 1MB))
}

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

$product = Install $old
$folder = "$env:ProgramFiles\File Converter"
$product | Format-List DisplayName, DisplayVersion
Measure-Conversion $product.DisplayVersion "$folder\FileConverter.exe"
Show-Translation $product.DisplayVersion $folder

$products = @(Install $new)
$products | Format-List DisplayName, DisplayVersion
if ($products.Count -ne 1) { throw "$($products.Count) versions are installed after the upgrade." }

function Get-Hashes($root) { Get-ChildItem $root -Recurse -File | ForEach-Object { "$($_.FullName.Substring($root.Length)) $((Get-FileHash $_.FullName).Hash)" } }
$differences = Compare-Object @(Get-Hashes $extracted) @(Get-Hashes $folder)
if ($differences) { $differences | Format-Table -AutoSize; throw 'The installed files are not the ones of the installer after the upgrade.' }
Measure-Conversion $products[0].DisplayVersion "$folder\FileConverter.exe"
Show-Translation $products[0].DisplayVersion $folder
