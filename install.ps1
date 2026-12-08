# Copies CS2 Access into the game's local Mods folder (build first: dotnet build CS2Access.csproj -c Release).
# Files that are already up to date are skipped, so the menu script can be updated while the game
# runs (it is reloaded by itself); a new DLL needs a game restart.
# Usage: powershell -ExecutionPolicy Bypass -File install.ps1 [-Uninstall]
param([switch]$Uninstall)
$ErrorActionPreference = "Stop"
$mods = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II\Mods"
$dest = Join-Path $mods "CS2Access"

if ($Uninstall) {
    if (Test-Path $dest) { Remove-Item -Recurse -Force $dest }
    Write-Output "Removed $dest"
    return
}

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
New-Item -ItemType Directory -Force $dest | Out-Null
$files = @("ui\cs2access.js", "build\CS2Access.dll", "nvda\nvdaControllerClient.dll")
foreach ($f in $files) {
    $src = Join-Path $here $f
    $target = Join-Path $dest (Split-Path $f -Leaf)
    if ((Test-Path $target) -and ((Get-FileHash $src).Hash -eq (Get-FileHash $target).Hash)) { continue }
    try {
        Copy-Item $src $target -Force
        Write-Output "Copied $(Split-Path $f -Leaf)"
    } catch {
        Write-Output "Could not copy $(Split-Path $f -Leaf) (the game is using it; close the game and run this again)"
    }
}
# The planner for typed requests ("build me a small grid of streets..."): a program of its own.
$planner = Join-Path $here "planner\publish\CS2AccessPlanner.exe"
if (Test-Path $planner) {
    $pdest = Join-Path $dest "planner"
    New-Item -ItemType Directory -Force $pdest | Out-Null
    $ptarget = Join-Path $pdest "CS2AccessPlanner.exe"
    if (-not ((Test-Path $ptarget) -and ((Get-FileHash $planner).Hash -eq (Get-FileHash $ptarget).Hash))) {
        try { Copy-Item $planner $ptarget -Force; Write-Output "Copied the planner" } catch { Write-Output "Could not copy the planner (in use)" }
    }
}
Write-Output "Installed to $dest"
