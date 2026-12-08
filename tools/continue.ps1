# Restarts the game with the debugger (installing the current build) and continues the last save.
param([switch]$NoInstall)
$root = Split-Path -Parent $PSScriptRoot
Stop-Process -Name Cities2 -ErrorAction SilentlyContinue; Start-Sleep 8
if (-not $NoInstall) { & powershell -ExecutionPolicy Bypass -File (Join-Path $root "install.ps1") }
& (Join-Path $root "launch.ps1") -Debug
$flow = "$env:USERPROFILE\AppData\LocalLow\Colossal Order\Cities Skylines II\Logs\SceneFlow.log"
$n = (Get-Content $flow).Count
for ($i = 0; $i -lt 90; $i++) { Start-Sleep 2; $all = Get-Content $flow; if ($all.Count -gt $n -and ($all[$n..($all.Count - 1)] -match 'MainMenu reached')) { break } }
Start-Sleep 15
$n = (Get-Content $flow).Count
& (Join-Path $PSScriptRoot "cdp.ps1") -Code "var A=window.__cs2access; A.refresh(false); var s=A.state; for (var i=0;i<s.items.length;i++) if (s.items[i].label==='Continue Game') { s.index=i; break }; A.key('Enter'); 'ok'" | Out-Null
for ($i = 0; $i -lt 90; $i++) { Start-Sleep 2; $all = Get-Content $flow; if ($all.Count -gt $n -and ($all[$n..($all.Count - 1)] -match 'Loading completed')) { break } }
Start-Sleep 6
& (Join-Path $PSScriptRoot "cdp.ps1") -Code "engine.trigger('cs2access.devpad', 'add'); 'ok'" | Out-Null
"continued: " + ((Get-Content (Join-Path $env:LOCALAPPDATA "CS2 Access\cs2access.log") | Select-String "CURSOR active True" | Select-Object -Last 1).Line)
