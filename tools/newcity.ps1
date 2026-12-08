# Starts the game with the debugger (if not running), loads the menu script muted, and starts a new
# Easy city on the first map through the menus (works whether the game is in keyboard or controller
# mode). Waits until the city has loaded.
# -Normal: the Normal game mode, with Unlock All, Unlimited Money and Unlock Map Tiles switched off,
# as a real game starts (money runs out, buildings unlock with milestones, land has to be bought).
param([switch]$Normal)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $here
$flow = "$env:USERPROFILE\AppData\LocalLow\Colossal Order\Cities Skylines II\Logs\SceneFlow.log"
function NewLines($since) { $all = Get-Content $flow; if ($all.Count -gt $since) { $all[$since..($all.Count - 1)] } }
if (-not (Get-Process Cities2 -ErrorAction SilentlyContinue)) {
    $n = (Get-Content $flow -ErrorAction SilentlyContinue).Count
    & (Join-Path $root "launch.ps1") -Debug
    for ($i = 0; $i -lt 60; $i++) { Start-Sleep 2; if ((NewLines $n) -match 'MainMenu reached') { break } }
    Start-Sleep 3
}
& (Join-Path $here "load.ps1") | Out-Null
Start-Sleep 1
function Say($code) { & (Join-Path $here "cdp.ps1") -Code $code }
function Title { Say "window.__cs2access.refresh(false); window.__cs2access.state.title" }
$n = (Get-Content $flow).Count
# Main menu -> New Game
Say "(function(){var A=window.__cs2access;A.refresh(false);var s=A.state;for(var i=0;i<s.items.length;i++)if(s.items[i].label==='New Game'){s.index=i;break}A.key('Enter');return 'ok'})()" | Out-Null
Start-Sleep 2
# Game Mode: the first Select Mode button (keyboard) or the first card (controller)
$want = if ($Normal) { "Normal" } else { "" }
Say "(function(){var A=window.__cs2access;A.refresh(false);var s=A.state;var f=-1;for(var i=0;i<s.items.length;i++){var it=s.items[i];var d=A.describe(it);if(it.interactive&&(it.selectAction||/Select Mode/.test(d))&&(!'$want'||d.indexOf('$want')===0)){f=i;break}}if(f<0)return 'no mode';s.index=f;A.key('Enter');return 'ok'})()" | Out-Null
Start-Sleep 2
# Select Map: the Select Map button, else press the selected map (controller)
Say "(function(){var A=window.__cs2access;A.refresh(false);var s=A.state;var f=-1;for(var i=0;i<s.items.length;i++){if(s.items[i].label==='Select Map'&&s.items[i].interactive)f=i}if(f<0)for(var j=0;j<s.items.length;j++)if(s.items[j].selected){f=j;break}s.index=f;A.key('Enter');return 'ok'})()" | Out-Null
Start-Sleep 2
if ($Normal) {
    # Switch off the sandbox options that are on.
    foreach ($opt in "Unlock All", "Unlimited Money", "Unlock Map Tiles") {
        "$opt : " + (Say "(function(){var A=window.__cs2access;A.refresh(false);var s=A.state;for(var i=0;i<s.items.length;i++){var it=s.items[i];if(it.label==='$opt'){if(!it.checked)return 'already off';s.index=i;A.key('Enter');return 'switched off'}}return 'not found'})()")
        Start-Sleep 1
    }
}
# Map Options: Start Game
Say "(function(){var A=window.__cs2access;A.refresh(false);var s=A.state;for(var i=0;i<s.items.length;i++)if(s.items[i].label==='Start Game'){s.index=i;break}A.key('Enter');return 'ok'})()" | Out-Null
for ($i = 0; $i -lt 60; $i++) { Start-Sleep 2; if ((NewLines $n) -match 'Loading completed') { break } }
Start-Sleep 5
"city loaded: " + (Title)
