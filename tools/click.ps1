# Clicks the first visible element under -Within whose trimmed text is exactly -Text (synthetic click).
# Usage: powershell -File tools\click.ps1 -Text "Options" [-Within "body"] [-Tag "button"]
param([string]$Text, [string]$Within = "body", [string]$Tag = "button,[class*=item_],[class*=toggle_]")
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$code = "(function(){var root=document.querySelector(" + (ConvertTo-Json $Within) + ");var t=" + (ConvertTo-Json $Text) + ";var els=[].slice.call(root.querySelectorAll(" + (ConvertTo-Json $Tag) + ")).filter(function(x){return x.textContent.trim()===t});if(!els.length)return 'NOT FOUND';els[0].dispatchEvent(new MouseEvent('click',{bubbles:true,cancelable:true}));return 'clicked '+els.length})()"
& (Join-Path $here "cdp.ps1") -Code $code
