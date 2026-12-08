# Starts Cities: Skylines II directly (Steam must be running), optionally with the UI debugger
# that the development tools in tools\ use (-Debug).
# Starting the exe directly needs steam_appid.txt next to it; this script creates it if missing.
param([switch]$Debug)
$game = "C:\Program Files (x86)\Steam\steamapps\common\Cities Skylines II"
$appid = Join-Path $game "steam_appid.txt"
if (-not (Test-Path $appid)) { Set-Content -Path $appid -Value "949230" -Encoding ascii }
$args = @()
if ($Debug) { $args += "-uiDeveloperMode" }
Start-Process -FilePath (Join-Path $game "Cities2.exe") -WorkingDirectory $game -ArgumentList $args
