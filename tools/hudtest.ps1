# Presses each in-game button through the mod, then presses it again, and reports both.
param([string[]]$Labels)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Labels = ($Labels -join ",") -split ","
foreach ($l in $Labels) {
    $q = $l.Replace("'", "\'")
    & (Join-Path $here "js.ps1") pressall "__label='$q'"
    & (Join-Path $here "js.ps1") pressall "__label='$q'"
    ""
}
