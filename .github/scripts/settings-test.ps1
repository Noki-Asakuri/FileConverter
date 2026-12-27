# Change the resolution of the documents in the settings window, like a user, then check the saved file. Called by smoke-test.ps1.
param($exe)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
$automation = [Windows.Automation.AutomationElement]
$tree = [Windows.Automation.TreeScope]::Descendants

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

$screenshots = (New-Item -ItemType Directory "$env:RUNNER_TEMP\screenshots" -Force).FullName
$process = Start-Process $exe -ArgumentList '--settings' -PassThru
try {
    for ($i = 0; $i -lt 100 -and $process.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 200; $process.Refresh() }
    $window = $automation::FromHandle($process.MainWindowHandle)
    foreach ($test in @{ Preset = 'ToPng'; Dpi = '300' }, @{ Preset = 'ToAvif'; Dpi = '250' }) {
        (Find-Element $window 'TreeItem' $test.Preset).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Start-Sleep -Milliseconds 500
        $box = Find-Element $window 'Edit' 'PDF DPI :'
        $value = $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
        if ($value.Current.Value -ne '200') { throw "The default resolution of $($test.Preset) is $($value.Current.Value)." }
        $box.SetFocus()
        $value.SetValue($test.Dpi)
        # The value is applied when the text box loses the focus.
        (Find-Element $window 'Slider' 'PDF DPI :').SetFocus()
        Start-Sleep -Milliseconds 500
        $bounds = $window.Current.BoundingRectangle
        $image = [Drawing.Bitmap]::new([int]$bounds.Width, [int]$bounds.Height)
        [Drawing.Graphics]::FromImage($image).CopyFromScreen([int]$bounds.X, [int]$bounds.Y, 0, 0, $image.Size)
        $image.Save("$screenshots\$($test.Preset).png")
    }
    (Find-Element $window 'Button' 'Save').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    if (-not $process.WaitForExit(15000)) { throw 'The settings window is still open after the save.' }
}
finally {
    if (-not $process.HasExited) { $process | Stop-Process -Force }
}

[xml]$settings = Get-Content "$env:LOCALAPPDATA\FileConverter\Settings.user.xml" -Raw
foreach ($expected in @{ Preset = 'ToPng'; Dpi = '300' }, @{ Preset = 'ToAvif'; Dpi = '250' }, @{ Preset = 'ToJpg'; Dpi = '200' }) {
    $saved = $settings.SelectSingleNode("//ConversionPreset[@Name='$($expected.Preset)']/Settings[@Key='DocumentDpi']/@Value").Value
    if ($saved -ne $expected.Dpi) { throw "The saved resolution of $($expected.Preset) is '$saved' instead of $($expected.Dpi)." }
}
Write-Host 'The resolution of the documents can be changed in the settings.'
