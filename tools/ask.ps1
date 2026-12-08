# Types a request into the City helper's box (H, Enter, the words, Enter) through the dev pad and
# prints what the mod said for the next few seconds.
# Usage: powershell -File tools\ask.ps1 "build a park near the houses" [-Seconds 20] [-Confirm]
# -Confirm presses Enter again after the plan asks (for deleting and dezoning).
param([Parameter(Mandatory = $true)][string]$Text, [double]$Seconds = 15, [switch]$Confirm)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$log = Join-Path $env:LOCALAPPDATA "CS2 Access\cs2access.log"
$before = (Get-Content $log).Count
$cmds = @("key H", "wait 0.4", "key Enter", "wait 0.3")
foreach ($ch in $Text.ToCharArray()) {
    $k = switch -Regex ([string]$ch) {
        '[a-zA-Z]' { ([string]$ch).ToUpper(); break }
        '[0-9]' { "Digit$ch"; break }
        ' ' { "Space"; break }
        "'" { "Quote"; break }
        '-' { "Minus"; break }
        '\.' { "Period"; break }
        ',' { "Comma"; break }
        default { $null }
    }
    if ($k) { $cmds += "key $k"; $cmds += "wait 0.03" }
}
$cmds += "wait 0.3"; $cmds += "key Enter"
$cmd = ($cmds -join '; ')
& (Join-Path $here "cdp.ps1") -Code "engine.trigger('cs2access.devpad', '$cmd'); 'sent'" | Out-Null
$typing = 1.5 + $Text.Length * 0.06
Start-Sleep -Milliseconds ([int](($typing + $Seconds) * 1000))
if ($Confirm) {
    & (Join-Path $here "cdp.ps1") -Code "engine.trigger('cs2access.devpad', 'key Enter'); 'sent'" | Out-Null
    Start-Sleep -Milliseconds ([int]($Seconds * 1000))
}
$lines = Get-Content $log
if ($lines.Count -gt $before) {
    $lines[$before..($lines.Count - 1)] | Where-Object { ($_ -match 'SPOKEN|ERROR|PLANNER|Exception') -and $_ -notmatch 'SPOKEN .$|SPOKEN \d+$' }
}
