# Builds the same small test city through the mod's own keys (dev pad), on the first map of a fresh
# city from tools\newcity.ps1: a main street south from the map's Valley Street roundabout, three cross
# streets, homes, shops and industry, a service road with a water treatment plant.
# Prints what the mod said for the steps that matter. Usage: powershell -File tools\smallcity.ps1 [-Part roads|zones|services]
param([string]$Part = "all")
. (Join-Path $PSScriptRoot "plan.ps1")
$f = 'Built|Can.t|isn.t|Zoned|Placed|No zonable|Start$|ERROR'
# The cursor starts where the camera starts; the first steps go to the roundabout's road end.
if ($Part -in "all", "roads") {
    Keys "Space"   # pause
    Set-At 912 16
    Go 1020 -360
    # Main street, 30 cells south.
    Keys "Tab DownArrow DownArrow DownArrow RightArrow RightArrow Enter Space LeftCtrl+DownArrow LeftCtrl+DownArrow LeftCtrl+DownArrow Space Escape Escape"
    Set-At 1020 -600
    # Cross streets at -600, -520 and -440: 20 cells west and east of the main street.
    foreach ($zz in -600, -520, -440) {
        Go 1020 $zz
        Keys "Tab Enter Space"; Go 860 $zz; Keys "Space Escape"
        Go 1020 $zz; Keys "Space"; Go 1180 $zz; Keys "Space Escape Escape"
    }
    # Service road east of Birch Street.
    Go 1180 -600
    Keys "Tab Enter Space"; Go 1340 -600; Keys "Space Escape Escape"
    Run 0.4 $f
}
if ($Part -in "all", "zones") {
    # Exact rectangles with Marquee (Fill would spread over every connected cell).
    function Rect($a, $b) { Go $a[0] $a[1]; Keys "Space"; Go $b[0] $b[1]; Keys "Space" }
    Sync-At | Out-Null
    Zone 1; Run 0.4 | Out-Null
    # The zone tool keeps its mode between uses: Shift+Tab until the mod says Marquee.
    for ($i = 0; $i -lt 3; $i++) {
        $said = (& powershell -File $script:keysPath "LeftShift+Tab" -Wait 0.6) -join ' '
        if ($said -match 'Marquee') { break }
    }
    # Homes: both sides of Whitestone and Dunhaven west, Birch west north, Whitestone east, Dunhaven east north.
    foreach ($zz in -440, -520) { Rect @(868, ($zz + 16)) @(1004, ($zz + 48)); Rect @(868, ($zz - 16)) @(1004, ($zz - 48)) }
    Rect @(868, -584) @(1004, -560)
    Rect @(1036, -424) @(1172, -392); Rect @(1036, -456) @(1172, -488); Rect @(1036, -504) @(1172, -480)
    Keys "Escape"; Zone 2
    # Shops: both sides of the main street's north end.
    Rect @(1004, -376) @(980, -424); Rect @(1036, -376) @(1060, -424)
    Keys "Escape"; Zone 3
    # Industry: Dunhaven east south side, both sides of Birch east.
    Rect @(1036, -536) @(1172, -560); Rect @(1036, -584) @(1172, -568); Rect @(1036, -616) @(1172, -648)
    Keys "Escape"
    Run 0.5 'Zoned|Nothing changed|No zonable|Removed zoning|Marquee|ERROR'
}
if ($Part -in "all", "services") {
    . (Join-Path $PSScriptRoot "place.ps1")
    Sync-At | Out-Null
    # Water Treatment Plant south of the service road (Water & Sewage, 11th): handles the sewage.
    Go 1300 -648
    Keys ("Tab LeftArrow LeftArrow Home " + ("DownArrow " * 5) + "RightArrow End Enter Space Escape")
    Run 0.5 $f
    Set-At 1300 -648
    # Power: two Wind Turbines north of the service road (Electricity, 7th).
    "Wind turbines"; Place-At 5 0 7 @(@(1220,-584)); Place-At 5 0 7 @(@(1332,-584),@(1348,-584))
    # Water: the service road on to the shore east, a short road south along it, a Water Pumping
    # Station between that road and the water, its back in the water.
    Go 1340 -600; Keys "Tab LeftArrow LeftArrow Home DownArrow DownArrow DownArrow RightArrow RightArrow Home Enter Space"
    Go 1476 -600; Keys "Space Escape Space"; Go 1476 -680; Keys "Space Escape Escape"; Run 0.4 $f
    "Water pump"; Place-At 6 0 4 @(@(1484,-640),@(1484,-656))
    # Services beside the roads.
    "Clinic"; Place-At 7 1 1 @(@(1204,-620),@(1196,-628))
    "Fire house"; Place-At 10 1 1 @(@(1380,-616),@(1236,-620))
    "Police"; Place-At 11 1 1 @(@(880,-616),@(1412,-620))
    "School"; Place-At 9 1 1 @(@(880,-424),@(880,-456))
    # Garbage: the main street on south, a Landfill beside it.
    Go 1020 -600; Keys "Tab LeftArrow LeftArrow Home DownArrow DownArrow DownArrow RightArrow RightArrow Home Enter Space"
    Go 1020 -720; Keys "Space Escape Escape"; Run 0.4 $f
    "Landfill"; Place-At 8 0 1 @(@(1068,-680),@(972,-680))
}


