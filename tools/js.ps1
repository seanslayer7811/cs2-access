# Runs a tools\*.js probe in the live UI with some window.__ settings first.
# Usage: powershell -File tools\js.ps1 fiber "__sel='button';__depth=6" [-Page 1]
param([string]$Name, [string]$Pre = "", [int]$Page = 0)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$code = $Pre + ";" + [IO.File]::ReadAllText((Join-Path $here ($Name + ".js")))
& (Join-Path $here "cdp.ps1") -Code $code -Page $Page
