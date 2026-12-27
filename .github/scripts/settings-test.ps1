# Change the resolution of the documents in the settings window, like a user, then check the saved file. Called by smoke-test.ps1.
param($exe)
. "$PSScriptRoot/common.ps1"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type -Namespace Native -Name Mouse -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint x, uint y, uint data, System.IntPtr info);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
'@
[Native.Mouse]::SetProcessDPIAware() | Out-Null
$automation = [Windows.Automation.AutomationElement]
$tree = [Windows.Automation.TreeScope]::Descendants
$settingsPath = "$env:LOCALAPPDATA\FileConverter\Settings.user.xml"

# Same as the end of an installation: the default presets are added to the ones of the user.
function Complete-Installation {
    $process = Start-Process $exe -ArgumentList '--post-install-init' -PassThru
    if (-not $process.WaitForExit(30000)) { $process | Stop-Process -Force; throw 'The end of the installation is stuck.' }
}

function Find-Element($parent, $type, $name) {
    $condition = [Windows.Automation.PropertyCondition]::new($automation::ControlTypeProperty, [Windows.Automation.ControlType]::$type)
    for ($i = 0; $i -lt 50; $i++) {
        foreach ($element in $parent.FindAll($tree, $condition)) {
            if ($element.Current.Name -eq $name) { return $element }
            # The name of the presets is in a text inside the item.
            if ($type -eq 'TreeItem') {
                $text = [Windows.Automation.PropertyCondition]::new($automation::NameProperty, $name)
                if ($element.FindFirst([Windows.Automation.TreeScope]::Children, $text)) { return $element }
            }
        }
        Start-Sleep -Milliseconds 200
    }
    throw "$type '$name' not found."
}

# With the mouse: the preset is selected before the text box loses the focus.
function Select-Preset($name) {
    $item = Find-Element $window 'TreeItem' $name
    $item.GetCurrentPattern([Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    Start-Sleep -Milliseconds 300
    $bounds = $item.Current.BoundingRectangle
    [Native.Mouse]::SetCursorPos([int]($bounds.X + 40), [int]($bounds.Y + $bounds.Height / 2)) | Out-Null
    [Native.Mouse]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero)
    [Native.Mouse]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep -Milliseconds 500
    if (-not $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) { throw "The preset $name is not selected." }
}
function Get-Dpi { (Find-Element $window 'Edit' 'PDF DPI :').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value }
function Set-Dpi($text) {
    $box = Find-Element $window 'Edit' 'PDF DPI :'
    $box.SetFocus()
    $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($text)
    Start-Sleep -Milliseconds 200
}
function Get-SliderDpi { (Find-Element $window 'Slider' 'PDF DPI :').GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).Current.Value }
function Assert-Equal($value, $expected, $title) { if ("$value" -ne "$expected") { throw "$title is '$value' instead of '$expected'." } }
function Save-Screenshot($name) {
    $bounds = $window.Current.BoundingRectangle
    $image = [Drawing.Bitmap]::new([int]$bounds.Width, [int]$bounds.Height)
    [Drawing.Graphics]::FromImage($image).CopyFromScreen([int]$bounds.X, [int]$bounds.Y, 0, 0, $image.Size)
    $image.Save("$screenshots\$name.png")
}

Set-UserSettings 1 @(
    Preset 'PngA' 'Png' 'pdf' 'None' @{}
    Preset 'PngB' 'Png' 'pdf' 'None' @{}
    Preset 'AvifA' 'Avif' 'pdf' 'None' @{}
)
Complete-Installation

$screenshots = (New-Item -ItemType Directory "$env:RUNNER_TEMP\screenshots" -Force).FullName
$process = Start-Process $exe -ArgumentList '--settings' -PassThru
try {
    for ($i = 0; $i -lt 100 -and $process.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 200; $process.Refresh() }
    $window = $automation::FromHandle($process.MainWindowHandle)
    $window.SetFocus()

    Select-Preset 'PngA'
    Assert-Equal (Get-Dpi) 200 'The default resolution'
    foreach ($text in '1200', '30', '250.5', 'abc', '') {
        Set-Dpi $text
        Assert-Equal (Get-SliderDpi) 200 "The resolution after typing '$text'"
    }
    Set-Dpi '1200'
    Save-Screenshot 'invalid'
    # The invalid text should not stay when another preset is selected.
    Select-Preset 'PngB'
    Assert-Equal (Get-Dpi) 200 'The resolution of PngB after an invalid text'
    Select-Preset 'PngA'
    Set-Dpi '300'
    Select-Preset 'PngB'
    Assert-Equal (Get-Dpi) 200 'The resolution of PngB after the change of PngA'

    # The arrow keys always go in the right direction, even from a value between the ticks.
    foreach ($test in @{ Key = '{RIGHT}'; From = 210; To = 250 }, @{ Key = '{LEFT}'; From = 290; To = 250 }, @{ Key = '{LEFT}'; From = 210; To = 200 }) {
        Set-Dpi $test.From
        (Find-Element $window 'Slider' 'PDF DPI :').SetFocus()
        [Windows.Forms.SendKeys]::SendWait($test.Key)
        Start-Sleep -Milliseconds 300
        Assert-Equal (Get-SliderDpi) $test.To "The resolution after $($test.Key) from $($test.From)"
        Assert-Equal (Get-Dpi) $test.To 'The text after an arrow key'
    }
    Set-Dpi '350'
    Save-Screenshot 'png'
    Select-Preset 'AvifA'
    Set-Dpi '250'
    Save-Screenshot 'avif'
    Select-Preset 'To Png'
    Set-Dpi '400'

    (Find-Element $window 'Button' 'Save').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    if (-not $process.WaitForExit(15000)) { throw 'The settings window is still open after the save.' }
}
catch {
    if ($window) { Save-Screenshot 'failure' }
    throw
}
finally {
    if (-not $process.HasExited) { $process | Stop-Process -Force }
}

# The default preset is kept by the next upgrade because it has been modified, and only this one.
foreach ($step in 'save', 'upgrade') {
    if ($step -eq 'upgrade') { Complete-Installation }
    [xml]$settings = Get-Content $settingsPath -Raw
    foreach ($expected in @{ Preset = 'PngA'; Dpi = 300 }, @{ Preset = 'PngB'; Dpi = 350 }, @{ Preset = 'AvifA'; Dpi = 250 }, @{ Preset = 'To Png'; Dpi = 400 }, @{ Preset = 'To Png (paged)'; Dpi = 200 }) {
        $values = $settings.SelectNodes("//ConversionPreset[@Name='$($expected.Preset)']/Settings[@Key='DocumentDpi']") | ForEach-Object { $_.GetAttribute('Value') }
        Assert-Equal ($values -join ', ') $expected.Dpi "The resolution of $($expected.Preset) after the $step"
    }
    $modified = $settings.SelectNodes("//ConversionPreset[not(@IsDefaultSettings='true')]") | ForEach-Object { $_.GetAttribute('Name') } | Sort-Object
    Assert-Equal ($modified -join ', ') 'AvifA, PngA, PngB, To Png' "The list of the modified presets after the $step"
}
Write-Host 'The resolution of the documents can be changed in the settings.'
