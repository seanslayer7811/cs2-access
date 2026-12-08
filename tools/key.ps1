# Sends key presses to the loaded menu script (through its test hook) and prints what it said.
# Usage: powershell -File tools\key.ps1 ArrowDown,ArrowDown,Enter [-Shift] [-Ctrl] [-Wait 400] [-Page 0]
param([string[]]$Keys, [switch]$Shift, [switch]$Ctrl, [int]$Wait = 400, [int]$Page = 0)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Keys = ($Keys -join ",") -split ","; $list = ($Keys | ForEach-Object { '"' + $_ + '"' }) -join ","
$code = @"
(async function(){
  var keys = [$list];
  var out = [];
  for (var i = 0; i < keys.length; i++) {
    window.__said = [];
    var k = keys[i] === 'Space' ? ' ' : keys[i];
    window.__cs2access.key(k, { shiftKey: $(if($Shift){'true'}else{'false'}), ctrlKey: $(if($Ctrl){'true'}else{'false'}) });
    await new Promise(function (r) { setTimeout(r, $Wait); });
    out.push(keys[i] + ' -> ' + window.__said.join(' | '));
  }
  return out.join('\n');
})()
"@
& (Join-Path $here "cdp.ps1") -Code $code -Page $Page

