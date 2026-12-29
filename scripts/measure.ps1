# Measures startup and memory of synthetic demo windows. Run it in Windows Sandbox, or while the
# PC is idle: each launch takes keyboard focus.
#   measure.ps1 -Apps @{ Blood = 'C:\a\app.exe'; CSharp = 'C:\b\app.exe' } -Rounds 15 -Out results.csv
param([Parameter(Mandatory)][System.Collections.IDictionary]$Apps, [int]$Rounds = 15, [Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$byId = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'CredentialCount')
$rows = foreach ($round in 0..$Rounds) {
    foreach ($name in ($Apps.Keys | Sort-Object { Get-Random })) {
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process $Apps[$name] -ArgumentList '--demo' -PassThru
        $window = $usable = $null
        while (-not $usable -and $watch.ElapsedMilliseconds -lt 30000) {
            $p.Refresh()
            if ($p.MainWindowHandle -ne 0) {
                if (-not $window) { $window = $watch.ElapsedMilliseconds }
                try {
                    $e = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle).FindFirst('Descendants', $byId)
                    if ($e -and $e.Current.Name -like '163 shown*') { $usable = $watch.ElapsedMilliseconds }
                } catch { }
            }
            Start-Sleep -Milliseconds 5
        }
        Start-Sleep -Seconds 4
        $p.Refresh()
        $private = (Get-CimInstance Win32_PerfRawData_PerfProc_Process -Filter "IDProcess=$($p.Id)").WorkingSetPrivate
        [pscustomobject]@{ Round = $round; App = $name; WindowMs = $window; UsableMs = $usable
            PrivateMB = [math]::Round($p.PrivateMemorySize64 / 1MB, 1); WorkingSetMB = [math]::Round($p.WorkingSet64 / 1MB, 1)
            PrivateWorkingSetMB = [math]::Round($private / 1MB, 1) }
        [void]$p.CloseMainWindow()
        [void]$p.WaitForExit(5000)
        Start-Sleep -Milliseconds 500
    }
}
$rows | Export-Csv $Out
# Round 0 warms the file cache and is left out.
$rows | Where-Object Round -gt 0 | Group-Object App | ForEach-Object {
    $g = $_.Group
    function Median($field) { $v = @($g.$field | Sort-Object); $v[[int][math]::Floor($v.Count / 2)] }
    [pscustomobject]@{ App = $_.Name; Runs = $g.Count; WindowMs = Median WindowMs; UsableMs = Median UsableMs
        UsableMin = ($g.UsableMs | Measure-Object -Minimum).Minimum; UsableMax = ($g.UsableMs | Measure-Object -Maximum).Maximum
        PrivateMB = Median PrivateMB; WorkingSetMB = Median WorkingSetMB; PrivateWorkingSetMB = Median PrivateWorkingSetMB }
} | Format-Table -AutoSize | Out-String -Width 200
