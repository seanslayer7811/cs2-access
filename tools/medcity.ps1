# Builds a medium test city through the mod's own keys (dev pad), on the first map of a fresh city
# from tools\newcity.ps1 (Archipelago Haven, sandbox): a grid of 9 streets south of the map's
# Valley Street roundabout, homes west, shops on the main street, industry east, water, sewage and
# services; power comes last (-Part power) so the power alerts can be heard first.
# Usage: powershell -File tools\medcity.ps1 -Part roads|zones|water|services|power
param([string]$Part = "roads")
. (Join-Path $PSScriptRoot "plan.ps1")
. (Join-Path $PSScriptRoot "place.ps1")
$f = 'Built|Can.t|isn.t|Zoned|Nothing changed|Placed|No zonable|ERROR|Alert'

if ($Part -eq "roads") {
    Sync-At | Out-Null
    Keys "Space"   # pause
    # Main street from the roundabout's road end, south 45 cells.
    Road @(1020, -360) @(1020, -720)
    # Cross streets: west to 700, east to 1180.
    foreach ($zz in -440, -520, -600, -680) { Road @(1020, $zz) @(700, $zz); Road @(1020, $zz) @(1180, $zz) }
    # Streets north to south joining their ends, west and east.
    # (One block at a time: in one piece across the cross streets the game said "Invalid shape".)
    foreach ($xx in 860, 700, 1180) { foreach ($zz in -440, -520, -600) { Road @($xx, $zz) @($xx, ($zz - 80)) } }
    Run 0.35 $f
}
if ($Part -eq "zones") {
    # A rectangle: the second corner only if the mod took the first ("First corner").
    function Rect($a, $b) {
        Go $a[0] $a[1]; Run 0.3 | Out-Null
        $r = (& powershell -File $script:keysPath "Space" -Wait 1.2) -join ' '
        if ($r -notmatch 'First corner') { "  skipped $($a -join ',') : $(($r -split 'SPOKEN ')[-1])"; return }
        Go $b[0] $b[1]; Keys "Space"; Run 0.3 'Zoned|Nothing changed'
    }
    Sync-At | Out-Null
    Zone 1; Run 0.4 | Out-Null
    for ($i = 0; $i -lt 3; $i++) { $said = (& powershell -File $script:keysPath "LeftShift+Tab" -Wait 0.6) -join ' '; if ($said -match 'Marquee') { break } }
    # Homes: the west district, both sides of each cross street, two blocks wide.
    foreach ($zz in -440, -520, -600, -680) {
        foreach ($x in @(@(724, 836), @(884, 996))) {
            if ($zz -ne -440) { Rect @($x[0], ($zz + 16)) @($x[1], ($zz + 40)) }
            Rect @($x[0], ($zz - 16)) @($x[1], ($zz - 40))
        }
    }
    # Homes east, north part.
    Rect @(1044, -424) @(1156, -392); Rect @(1044, -456) @(1156, -488); Rect @(1044, -504) @(1156, -480)
    Keys "Escape"; Zone 2
    # Shops: along both sides of the main street.
    Rect @(1004, -384) @(996, -696); Rect @(1036, -384) @(1044, -696)
    Keys "Escape"; Zone 3
    # Industry: east, south part.
    Rect @(1060, -536) @(1156, -560); Rect @(1060, -584) @(1156, -568); Rect @(1060, -616) @(1156, -664); Rect @(1060, -696) @(1156, -712)
    Keys "Escape"
    Run 0.45 $f
}
if ($Part -eq "water") {
    Sync-At | Out-Null
    # Service road east to the shore, a short road south along it, a pump between road and water.
    Road @(1180, -600) @(1476, -600); Road @(1476, -600) @(1476, -680); Run 0.35 $f
    Set-At 1476 -680
    "Water pump"; Place-At 6 0 4 @(@(1484, -640), @(1484, -656))
    "Treatment plant"; Place-At 6 0 11 @(@(1300, -648), @(1260, -648))
}
if ($Part -eq "services") {
    Sync-At | Out-Null
    "Clinic"; Place-At 7 1 1 @(@(1204, -620), @(1236, -620))
    "Fire house"; Place-At 10 1 1 @(@(1380, -616), @(1412, -616))
    "Police"; Place-At 11 1 1 @(@(780, -700), @(940, -700))
    "School"; Place-At 9 1 1 @(@(780, -424), @(940, -424))
    "Landfill"; Place-At 8 0 1 @(@(1260, -580), @(1340, -580))
}
if ($Part -eq "power") {
    Sync-At | Out-Null
    "Coal plant"; Place-At 5 0 8 @(@(1100, -744), @(940, -744), @(1260, -720))
    "Wind turbine"; Place-At 5 0 7 @(@(1420, -580), @(1452, -580))
}

