# Writes the live UI outline (from tools\outline.js) under a CSS selector to a file.
# Usage: powershell -File tools\dump.ps1 -Root ".menu-ui_I8X" -Out analysis\dom-x.txt
param([string]$Root = "body", [string]$Out, [int]$Max = 3000, [int]$Page = 0)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$code = "window.__root=" + (ConvertTo-Json $Root) + ";window.__max=$Max;" + [IO.File]::ReadAllText((Join-Path $here "outline.js"))
$result = & (Join-Path $here "cdp.ps1") -Code $code -Page $Page
if ($Out) { $result | Out-File -Encoding utf8 $Out; "lines: " + ($result -split "`n").Count } else { $result }

