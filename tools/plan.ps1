# Builds key sequences for tools\keys.ps1 from map positions: walks the cursor cell by cell from a
# known position. Dot-source it:  . tools\plan.ps1; Set-At 1020 -360; Go 940 -424; Keys "Space"; Run
$script:at = @(0, 0)
$script:keysPath = Join-Path $PSScriptRoot "keys.ps1"
$script:seq = New-Object System.Collections.Generic.List[string]
function Set-At([int]$x, [int]$z) { $script:at = @($x, $z) }
# Asks the mod where the cursor is (Alt+C) and continues from there, on the 8 m grid.
function Sync-At {
    for ($try = 0; $try -lt 4; $try++) {
        $o = (& powershell -File $script:keysPath "LeftAlt+C" -Wait 1.0) -join ' '
        $m = [regex]::Match($o, '(\d+) meters (east|west), (\d+) meters (north|south)')
        if ($m.Success) { break }
        # Fall back to the log line, in case the reply came late.
        $o = (Get-Content (Join-Path $env:LOCALAPPDATA "CS2 Access\cs2access.log") -Tail 8) -join ' '
        $m = [regex]::Match($o, '.*(\d+) meters (east|west), (\d+) meters (north|south) of the map centre')
        if ($m.Success) { $m = [regex]::Match(($o -split 'SPOKEN' | Where-Object { $_ -match 'of the map centre' } | Select-Object -Last 1), '(\d+) meters (east|west), (\d+) meters (north|south)'); break }
        Start-Sleep 1
    }
    if (-not $m.Success) { throw "Sync-At: no position from the mod (Alt+C); is the map in front?" }
    $x = [int]$m.Groups[1].Value; if ($m.Groups[2].Value -eq 'west') { $x = -$x }
    $z = [int]$m.Groups[3].Value; if ($m.Groups[4].Value -eq 'south') { $z = -$z }
    $script:at = @($x, $z)
    # Off the grid (after a scanner jump): step onto it.
    $gx = [int]([Math]::Round($x / 8) * 8); $gz = [int]([Math]::Round($z / 8) * 8)
    "at $x $z"
    $script:at = @($gx, $gz)
}
function Keys([string]$k) { foreach ($p in ($k -split '\s+' | Where-Object { $_ })) { $script:seq.Add($p) } }
function Go([int]$x, [int]$z) {
    $dx = [int](($x - $script:at[0]) / 8); $dz = [int](($z - $script:at[1]) / 8)
    for ($i = 0; $i -lt [Math]::Abs($dx); $i++) { $script:seq.Add($(if ($dx -gt 0) { "RightArrow" } else { "LeftArrow" })) }
    for ($i = 0; $i -lt [Math]::Abs($dz); $i++) { $script:seq.Add($(if ($dz -gt 0) { "UpArrow" } else { "DownArrow" })) }
    $script:at = @($x, $z)
}
# Picks the first asset of a zone category (1 Residential, 2 Commercial, 3 Industrial, 4 Office).
function Zone([int]$cat) { Keys ("Tab Home RightArrow Home " + ("DownArrow " * ($cat - 1)) + "RightArrow Home Enter") }
# Picks the Two-Lane Road (Roads, Small Roads, first).
function TwoLane { Keys "Tab Home DownArrow DownArrow DownArrow RightArrow Home RightArrow Home Enter" }
# A straight road from a to b (picks the road first, leaves the tool).
function Road($a, $b) { Go $a[0] $a[1]; TwoLane; Keys "Space"; Go $b[0] $b[1]; Keys "Space Escape Escape" }
function Run([double]$Wait = 0.3, [string]$Filter = '') {
    $out = & powershell -File $script:keysPath ($script:seq -join ' ') -Wait $Wait
    $script:seq.Clear()
    if ($Filter) { $out | Where-Object { $_ -match $Filter } } else { $out }
}

