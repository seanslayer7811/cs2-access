# Prints every item the loaded menu script sees on the current screen, as it would say them.
# Usage: powershell -File tools\items.ps1 [-Page 0] [-Out file]
param([int]$Page = 0, [string]$Out)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$code = "(function(){var A=window.__cs2access;A.refresh(false);var s=A.state;return 'TITLE '+s.title+'\n'+s.items.map(function(it,i){return (i===s.index?'> ':'  ')+i+' '+A.describe(it)}).join('\n')})()"
$r = & (Join-Path $here "cdp.ps1") -Code $code -Page $Page
if ($Out) { $r | Out-File -Encoding utf8 $Out; "lines: " + ($r -split "`n").Count } else { $r }
