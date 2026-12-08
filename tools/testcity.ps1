# Builds a small test city: new city, mod speech muted, a Two-Lane Road (Lilac Street on the first
# map) at x 941 from z 105 to 305, and low density housing zoned on both sides. Uses the test gamepad.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
& (Join-Path $here "newcity.ps1") | Out-Null
function Pad($cmd, $wait) {
    & (Join-Path $here "cdp.ps1") -Code ("engine.trigger('cs2access.devpad','" + $cmd + "'); 'ok'") | Out-Null
    Start-Sleep $wait
}
Pad "mute 1; add; wait 0.5; stick 0 0.4; wait 0.2; stick 0 0" 2
& (Join-Path $here "js.ps1") pressall "__label='Roads'" | Out-Null
& (Join-Path $here "js.ps1") pressall "__label='Two-Lane Road'" | Out-Null
Pad "goto 916 16 891; wait 1.5; press South; wait 1; goto 916 216 891; wait 1.5; press South; wait 1.5; press East" 7
& (Join-Path $here "js.ps1") pressall "__label='Zones'" | Out-Null
& (Join-Path $here "js.ps1") pressall "__label='EU Low Density Housing'" | Out-Null
Pad "goto 935 111 891; wait 1.5; press South; wait 1.5; goto 902 111 891; wait 1.5; press South; wait 1.5; press East; wait 0.5; press East" 9
"test city built"
