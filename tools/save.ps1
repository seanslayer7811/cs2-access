# Saves the running city over its own save (pause menu, Save Game, Save) and goes back to the map.
# Retries opening the pause menu, and says whether a save file was really written.
$here = $PSScriptRoot
$saves = "$env:USERPROFILE\AppData\LocalLow\Colossal Order\Cities Skylines II\Saves"
$before = (Get-ChildItem $saves -Recurse -Filter *.cok | Sort-Object LastWriteTime -Descending | Select-Object -First 1).LastWriteTime
$open = @'
(function(){var A=window.__cs2access; A.refresh(false); var s=A.state;
 for (var i=0;i<s.items.length;i++) if (s.items[i].label==='Save Game') { s.index=i; A.key('Enter'); return 'opened'; }
 return 'no Save Game';})()
'@
$r = ''
for ($try = 0; $try -lt 4; $try++) {
    & (Join-Path $here "keys.ps1") "Escape" -Wait 1.5 | Out-Null
    Start-Sleep 1
    $r = & (Join-Path $here "cdp.ps1") -Code $open
    if ("$r" -match 'opened') { break }
}
"pause menu: $r"
Start-Sleep 2
$code2 = @'
(function(){var A=window.__cs2access; A.refresh(false); var s=A.state;
 for (var i=s.items.length-1;i>=0;i--) if (s.items[i].label==='Save' && s.items[i].interactive) { s.index=i; A.key('Enter'); return 'saving'; }
 return 'no Save button';})()
'@
"save: " + (& (Join-Path $here "cdp.ps1") -Code $code2)
Start-Sleep 4
# An overwrite question may come up: confirm it.
& (Join-Path $here "cdp.ps1") -Code "(function(){var A=window.__cs2access; A.refresh(false); var s=A.state; for (var i=0;i<s.items.length;i++) if (/^(Yes|Confirm|Overwrite|OK)$/i.test(s.items[i].label)) { s.index=i; A.key('Enter'); return 'confirmed'; } return s.title;})()" | Out-Null
Start-Sleep 4
& (Join-Path $here "keys.ps1") "Escape" -Wait 1.2 | Out-Null
$last = Get-ChildItem $saves -Recurse -Filter *.cok | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($last.LastWriteTime -gt $before) { "SAVED " + $last.Name + " at " + $last.LastWriteTime.ToString("HH:mm:ss") } else { "NOT SAVED (newest is " + $last.Name + " from " + $last.LastWriteTime.ToString("HH:mm") + ")" }
