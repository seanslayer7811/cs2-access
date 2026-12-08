# Picks a building from the build menu and tries spots until the mod says "Placed".
# Dot-source after plan.ps1:  Place-At -Menu 8 -Cat 0 -Asset 1 -Spots @(@(1452,-660),@(1452,-690))
function Last-Spoken([int]$n = 6) { Get-Content (Join-Path $env:LOCALAPPDATA "CS2 Access\cs2access.log") -Tail $n }
function Place-At([int]$Menu, [int]$Cat, [int]$Asset, $Spots) {
    $k = "Tab LeftArrow LeftArrow Home " + ("DownArrow " * ($Menu - 1)) + "RightArrow "
    if ($Cat -gt 0) { $k += "Home " + ("DownArrow " * ($Cat - 1)) + "RightArrow " }
    $k += "Home " + ("DownArrow " * ($Asset - 1)) + "Enter"
    Keys $k; $r = Run 0.4; $name = ($r | Select-String "SPOKEN" | Select-Object -Last 1).Line
    foreach ($s in $Spots) {
        Go $s[0] $s[1]; Run 0.35 | Out-Null
        $out = & powershell -File $script:keysPath "Space" -Wait 2.5
        $res = ($out | Select-String "Placed|Can.t|isn.t" | Select-Object -Last 1).Line
        "  $($s[0]) $($s[1]): $res"
        if ($res -match "Placed") { break }
    }
    Keys "Escape"; Run 0.4 | Out-Null
    "$name"
}
