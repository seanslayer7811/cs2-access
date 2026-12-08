# Runs JavaScript in the live game UI through the Coherent inspector (game started with -uiDeveloperMode).
# Usage: powershell -File tools\cdp.ps1 -File script.js     or     -Code "document.title"
# The result of the last expression is printed (objects as JSON).
param([string]$Code, [string]$File, [int]$Port = 9444, [int]$Page = 0)
$ErrorActionPreference = "Stop"
if ($File) { $Code = [IO.File]::ReadAllText($File) }
$pages = Invoke-RestMethod "http://127.0.0.1:$Port/json"
$ws = New-Object System.Net.WebSockets.ClientWebSocket
$ws.ConnectAsync([Uri]($pages | Where-Object { $_.id -eq "$Page" }).webSocketDebuggerUrl, [Threading.CancellationToken]::None).Wait()
$msg = @{ id = 1; method = "Runtime.evaluate"; params = @{ expression = $Code; returnByValue = $true; awaitPromise = $true } } | ConvertTo-Json -Depth 5 -Compress
$bytes = [Text.Encoding]::UTF8.GetBytes($msg)
$ws.SendAsync([ArraySegment[byte]]$bytes, [System.Net.WebSockets.WebSocketMessageType]::Text, $true, [Threading.CancellationToken]::None).Wait()
$buf = New-Object byte[] 1048576
$sb = New-Object Text.StringBuilder
while ($true) {
    $sb.Clear() | Out-Null
    do {
        $r = $ws.ReceiveAsync([ArraySegment[byte]]$buf, [Threading.CancellationToken]::None)
        if (-not $r.Wait(20000)) { throw "timeout" }
        $sb.Append([Text.Encoding]::UTF8.GetString($buf, 0, $r.Result.Count)) | Out-Null
    } while (-not $r.Result.EndOfMessage)
    $resp = $sb.ToString() | ConvertFrom-Json
    if ($resp.id -eq 1) { break }
}
$ws.Dispose()
if ($resp.result.exceptionDetails) { "EXCEPTION: " + ($resp.result.exceptionDetails | ConvertTo-Json -Depth 6 -Compress); exit 1 }
$v = $resp.result.result.value
if ($v -is [string]) { $v } else { $v | ConvertTo-Json -Depth 20 }

