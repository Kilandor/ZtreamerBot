# ZtreamerBot protocol

ZtreamerBot is a relay. It runs a WebSocket server inside Zeepkist, and passes JSON messages between the tools that connect to it (Streamer.bot, scripts, overlays, bots) and the mods or Zua scripts in the game.

Every message carries a `type`. A mod registers the types it owns, and it receives only messages of those types.

## Connecting

| Setting | Default |
| --- | --- |
| URL | `ws://127.0.0.1:12335/` |
| Port | 12335 (`2. WebSocket` > `Port`) |
| Other computers | Refused unless `Allow LAN Connections` is on |
| Access token | None (blank means no token is needed). When `Access Token` is set, connect to `ws://127.0.0.1:12335/?token=<token>`. The `Generate Access Token` button sets a new random one. Changing the token disconnects every connected client, so they must reconnect with the new one. |

Messages are UTF-8 text frames, each holding one JSON object. Binary frames are ignored.

When you connect, ZtreamerBot sends a hello:

```json
{"type":"ztreamer","event":"hello","version":"3.0.0","types":["workshop2playlist"]}
```

`types` lists the message types that mods and scripts have registered.

## Sending to the game

Send a JSON object with a `type`. Every other field is up to the mod that owns the type.

```json
{"type":"workshop2playlist","action":"queueNext"}
```

The message goes to the mod or script that registered `workshop2playlist`, on the game's main thread.

If ZtreamerBot can't deliver the message, it answers the sender only:

```json
{"type":"ztreamer","event":"error","error":"unknown type","for":"workshop2playlist"}
```

`error` is one of `unknown type` (no mod or script registered it), `missing type`, or `not a JSON object`.

## Receiving from the game

Every connected client receives every message the game sends. A mod's messages carry its `type`, so a client can ignore the types it doesn't care about.

Mods can also send Streamer.bot style action requests:

```json
{"type":"workshop2playlist","request":"DoAction","action":{"name":"UpdateTrackQueueCount"},"args":{"queueCount":3},"id":"9f0c..."}
```

## Control messages

Messages with `"type":"ztreamer"` go to ZtreamerBot itself:

| Send | Reply |
| --- | --- |
| `{"type":"ztreamer","action":"ping","id":"1"}` | `{"type":"ztreamer","event":"pong","id":"1"}` |
| `{"type":"ztreamer","action":"types","id":"2"}` | `{"type":"ztreamer","event":"types","types":[...],"id":"2"}` |

## Streamer.bot

1. In ZtreamerBot's settings, check that `2. WebSocket` > `Enabled` is on.
2. In Streamer.bot, open **Servers/Clients > WebSocket Clients**, right-click and choose **Add**.
3. Set the endpoint to `ws://127.0.0.1:12335/`, turn on its auto-connect and reconnect options, and save it. Then connect it.
4. To receive from the game, make an action with the **Core > WebSocket > Client > Websocket Client Message** trigger, on that client. The message is in `%message%`.
5. To send to the game, use C#: `CPH.WebsocketSend("{\"type\":\"mymod\",\"action\":\"hello\"}", connection)`, where `connection` is the client's index in the WebSocket Clients list (the first is 0).

Unlike Streamer.bot's UDP server, a WebSocket client doesn't run `DoAction` requests by itself. Your action reads `%message%` and decides what to run, for example with `CPH.RunAction(name)`.

## For mod authors (C#)

Add a reference to `ZtreamerBot.dll` and `[BepInDependency("ZtreamerBot")]`, then register your type in `Awake`:

```csharp
private ZtreamerChannel channel;

private void Awake()
{
    channel = Ztreamer.Register("mymod");
    channel.MessageReceived += message =>
    {
        // Runs on the main thread. message.Json is the parsed object.
        string action = (string)message.Json["action"];
        message.Reply(new { action = "ack" }); // to the sender only
    };
}

private void OnDestroy() => channel?.Unregister();

// Anywhere, from any thread:
channel.Send(new { action = "status", ready = true });      // "type":"mymod" is added
channel.DoAction("MyStreamerBotAction", new { count = 3 }); // a DoAction request
```

| Member | |
| --- | --- |
| `Ztreamer.Register(type)` | Claims a type and returns its channel. Throws if another mod or script owns the type. `ztreamer` is reserved. |
| `channel.MessageReceived` | Messages of this type, on the main thread. |
| `channel.Send(payload)` / `channel.DoAction(name, args)` | Sends to every client. Returns false when nothing could be sent. |
| `message.Reply(payload)` | Sends to the client the message came from. |
| `Ztreamer.IsConnected`, `Ztreamer.ClientCount`, `Ztreamer.ConnectionChanged` | Whether any client is connected. |

## For Zua scripts

```lua
function OnLoad()
    Ztreamer.Register("myscript")
    Zua.ListenTo("Ztreamer_OnMessage")
end

function Ztreamer_OnMessage(type, data)
    -- data is a plain Lua table, nested objects and arrays included
    if data.action == "hello" then
        Ztreamer.Send("myscript", { action = "hi", from = "zeepkist" })
    end
end
```

`Ztreamer.DoAction(type, name, args)`, `Ztreamer.Unregister(type)` and `Ztreamer.IsConnected()` are also available.

## UDP (deprecated)

The 2.x UDP relay still works: ZtreamerBot listens on UDP port 12333 and broadcasts to port 12334, and those messages go through the same relay. It is deprecated and will be removed in 4.0, along with `StreamerBotUDPAction`, `UDPBroadcast` and the `Streamerbot_OnUDP` Zua event. Until then, those legacy members receive every message, whatever its type and whichever way it arrived.
