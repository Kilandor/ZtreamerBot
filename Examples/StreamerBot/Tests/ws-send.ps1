# Connects to ZtreamerBot, sends one message, prints everything received for a few seconds, then
# closes. A test client that needs no Streamer.bot. Add ?token=<token> to -Url if one is set.
# Usage: .\ws-send.ps1 '{"type":"ztreamer","action":"ping","id":"1"}'
param([Parameter(Mandatory)][string]$Message, [int]$ListenSeconds = 3, [string]$Url = "ws://127.0.0.1:12335/")

$ct = [Threading.CancellationToken]::None
$ws = New-Object System.Net.WebSockets.ClientWebSocket
$ws.ConnectAsync([Uri]$Url, $ct).Wait(5000) | Out-Null
$buf = New-Object byte[] 65536
$pending = $null
function Receive-Until([datetime]$until) {
    while ([datetime]::Now -lt $until) {
        if ($script:pending -eq $null) {
            $seg = New-Object System.ArraySegment[byte] -ArgumentList (, $buf)
            $script:pending = $ws.ReceiveAsync($seg, $ct)
        }
        if ($script:pending.Wait(200)) {
            "recv: " + [Text.Encoding]::UTF8.GetString($buf, 0, $script:pending.Result.Count)
            $script:pending = $null
        }
    }
}
Receive-Until ([datetime]::Now.AddSeconds(1))
$bytes = [Text.Encoding]::UTF8.GetBytes($Message)
$ws.SendAsync((New-Object System.ArraySegment[byte] -ArgumentList (, $bytes)), [System.Net.WebSockets.WebSocketMessageType]::Text, $true, $ct).Wait(5000) | Out-Null
"sent: $Message"
Receive-Until ([datetime]::Now.AddSeconds($ListenSeconds))
try { $ws.CloseOutputAsync([System.Net.WebSockets.WebSocketCloseStatus]::NormalClosure, "bye", $ct).Wait(2000) | Out-Null } catch { }
