# Prints the code around a module registration in the game's UI bundle.
# Usage: powershell -File tools\uisrc.ps1 -Module "game-ui/menu/widgets/toggle-field/toggle-field.tsx" [-Before 3000] [-After 400]
param([string[]]$Module, [int]$Before = 3000, [int]$After = 400)
$path = "C:\Program Files (x86)\Steam\steamapps\common\Cities Skylines II\Cities2_Data\Content\Game\UI\index.js"
$js = [IO.File]::ReadAllText($path)
foreach ($m in $Module) {
    $i = $js.IndexOf('Q.add("' + $m + '"')
    if ($i -lt 0) { "NOT FOUND $m"; continue }
    "===== $m"
    $s = [Math]::Max(0, $i - $Before)
    $js.Substring($s, [Math]::Min($Before + $After, $js.Length - $s))
    ""
}
