# Presses keys on the game's keyboard device through the dev pad (game started with -uiDeveloperMode)
# and prints what the mod logged meanwhile (SPOKEN / MUTED lines and errors).
# Usage: powershell -File tools\keys.ps1 "UpArrow UpArrow LeftCtrl+RightArrow Tab" [-Wait 0.4]
param([string]$Keys, [double]$Wait = 0.4, [switch]$All)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$log = Join-Path $env:LOCALAPPDATA "CS2 Access\cs2access.log"
$before = (Get-Content $log).Count
$cmds = @()
foreach ($k in ($Keys -split '\s+' | Where-Object { $_ })) { $cmds += "key $k"; $cmds += "wait $Wait" }
$cmd = ($cmds -join '; ').Replace("'", "")
& (Join-Path $here "cdp.ps1") -Code "engine.trigger('cs2access.devpad', '$cmd'); 'sent'" | Out-Null
$total = [Math]::Ceiling(($cmds.Count / 2) * $Wait + 0.8)
Start-Sleep -Milliseconds ([int]($total * 1000))
$lines = Get-Content $log
if ($lines.Count -gt $before) {
    $new = $lines[$before..($lines.Count - 1)]
    if ($All) { $new } else { $new | Where-Object { $_ -match 'SPOKEN|MUTED|ERROR|CURSOR|MAPFOCUS' -and $_ -notmatch 'DEVPAD (key|wait)' } }
}
