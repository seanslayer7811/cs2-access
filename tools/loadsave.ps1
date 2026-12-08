# Restarts the game with the current build and loads a save by name from Load Game.
# Usage: powershell -File tools\loadsave.ps1 -Name "Bodmin 4" [-NoInstall]
param([Parameter(Mandatory = $true)][string]$Name, [switch]$NoInstall)
$root = Split-Path -Parent $PSScriptRoot
Stop-Process -Name Cities2 -ErrorAction SilentlyContinue; Start-Sleep 8
if (-not $NoInstall) { & powershell -ExecutionPolicy Bypass -File (Join-Path $root "install.ps1") | Out-Null }
& (Join-Path $root "launch.ps1") -Debug
$flow = "$env:USERPROFILE\AppData\LocalLow\Colossal Order\Cities Skylines II\Logs\SceneFlow.log"
$n = (Get-Content $flow).Count
for ($i = 0; $i -lt 90; $i++) { Start-Sleep 2; $all = Get-Content $flow; if ($all.Count -gt $n -and ($all[$n..($all.Count - 1)] -match 'MainMenu reached')) { break } }
Start-Sleep 15
$cdp = Join-Path $PSScriptRoot "cdp.ps1"
& $cdp -Code "window.__mute=false; var A=window.__cs2access; A.refresh(false); var s=A.state; for (var i=0;i<s.items.length;i++) if (s.items[i].label==='Load Game') { s.index=i; break }; A.key('Enter'); 'ok'" | Out-Null
Start-Sleep 3
& $cdp -Code "var A=window.__cs2access; A.refresh(false); var s=A.state; for (var i=0;i<s.items.length;i++) if (s.items[i].role==='list item' && s.items[i].label.indexOf('$Name,')===0) { s.index=i; A.key('Enter'); break }; 'ok'" | Out-Null
Start-Sleep 2
$n = (Get-Content $flow).Count
& $cdp -Code "var A=window.__cs2access; A.refresh(false); var s=A.state; for (var i=s.items.length-1;i>=0;i--) if (s.items[i].label==='Load Game' && s.items[i].interactive) { s.index=i; break }; A.key('Enter'); 'ok'" | Out-Null
for ($i = 0; $i -lt 90; $i++) { Start-Sleep 2; $all = Get-Content $flow; if ($all.Count -gt $n -and ($all[$n..($all.Count - 1)] -match 'Loading completed')) { break } }
Start-Sleep 6
& $cdp -Code "engine.trigger('cs2access.devpad', 'add'); 'ok'" | Out-Null
"loaded: " + ((Get-Content (Join-Path $env:LOCALAPPDATA "CS2 Access\cs2access.log") | Select-String "CURSOR active True" | Select-Object -Last 1).Line)
