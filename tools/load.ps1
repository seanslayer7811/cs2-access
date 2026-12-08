# Loads ui\cs2access.js into the live UI through the inspector, recording what it says in
# window.__said. Speech is muted (not sent to NVDA) unless -Speak is given.
# Usage: powershell -File tools\load.ps1 [-Page 0] [-View gameui] [-Speak]
param([int]$Page = 0, [string]$View = "gameui", [switch]$Speak)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$mute = if ($Speak) { "false" } else { "true" }
$prelude = @"
window.__said = window.__said || [];
window.__mute = $mute;
if (!engine.__origTrigger) engine.__origTrigger = engine.trigger;
engine.trigger = function (name) {
  if (typeof name === 'string' && name.indexOf('cs2access.') === 0) {
    window.__said.push(name.substring(10) + ': ' + arguments[1]);
    if (name === 'cs2access.say' && window.__mute) return;
  }
  return engine.__origTrigger.apply(engine, arguments);
};
window.__cs2accessView = '$View';
"@
$code = $prelude + [IO.File]::ReadAllText((Join-Path $here "..\ui\cs2access.js"))
# The inspector drops messages much over 64 KB, so the script goes over in pieces and runs at the end.
& (Join-Path $here "cdp.ps1") -Code "window.__cs2aSrc = ''; 'ok'" -Page $Page | Out-Null
$size = 30000
for ($i = 0; $i -lt $code.Length; $i += $size) {
    $piece = $code.Substring($i, [Math]::Min($size, $code.Length - $i)) | ConvertTo-Json -Compress
    & (Join-Path $here "cdp.ps1") -Code "window.__cs2aSrc += $piece; 'ok'" -Page $Page | Out-Null
}
& (Join-Path $here "cdp.ps1") -Code "(0, eval)(window.__cs2aSrc); delete window.__cs2aSrc; 'loaded'" -Page $Page
