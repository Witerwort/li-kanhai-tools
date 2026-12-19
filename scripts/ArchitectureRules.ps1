function Test-KanhaiUiLine([string]$Path, [string]$Line) {
    if ($Path -match '[/\\]obj[/\\].*[/\\]Kanhai\.(Application|Infrastructure)\.GlobalUsings\.g\.cs$' -and
        $Line.Trim() -ceq 'global using global::System.Windows.Forms;') { return $false }
    return $Line -notmatch '^\s*//' -and $Line -match 'System\.Windows|Wpf\.Ui|MessageBox\.|Dispatcher\.|\.IsChecked\b'
}
function Test-KanhaiReferences([string[]]$Actual, [string[]]$Expected) {
    return ($Actual -join ',') -eq ($Expected -join ',')
}

