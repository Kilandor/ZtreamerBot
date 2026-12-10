# ZtreamerBot
A relay between Zeepkist mods and outside tools such as Streamer.bot. ZtreamerBot runs a WebSocket server in the game: tools connect to it, and their JSON messages reach the mod or Zua script that registered the message's `type`. Mods and scripts can send back the same way.

On its own, this plugin does nothing. It needs a mod or a Zua script that uses it, such as [Workshop2Playlist](https://github.com/Kilandor/Workshop2Playlist).

## Dependencies
ZeepSDK [Mod.io](https://mod.io/g/zeepkist/m/zeepsdk) - [Github](https://github.com/donderjoekel/ZeepSDK/)

## Features
- WebSocket server at `ws://127.0.0.1:12335/` that any tool can connect to, including Streamer.bot's WebSocket Clients
- Mods and Zua scripts register a message type and receive only their own messages, on the game's main thread
- Send to every connected tool, reply to one, or send Streamer.bot style `DoAction` requests
- A ready-made Streamer.bot import that adds the client and runs `DoAction` requests, as Streamer.bot's UDP server did
- Localhost only by default, with an optional access token for LAN connections and a button that generates a random one; changing the token disconnects connected clients
- Start or stop the relay at any time, no need to relaunch the game
- Optional auto-start on game launch
- The 2.x UDP relay still works, but is deprecated and will be removed in 4.0

## Setup
For Streamer.bot, click Import and paste the contents of **[Examples/StreamerBot/ZtreamerBot-Dispatcher.sb](Examples/StreamerBot/ZtreamerBot-Dispatcher.sb)**.

See **[PROTOCOL.md](PROTOCOL.md)** for connecting Streamer.bot or your own tool, the message format, and the C# and Zua APIs. **[Examples/test-client.html](Examples/test-client.html)** is a small page you can open in a browser to test the connection.

## Upgrading from 2.x
Mods built for 2.x keep working:
- `StreamerBotUDPAction` still receives every message, over WebSocket and UDP.
- `UDPBroadcast.Send` sends over UDP while UDP is on. When UDP is off, it sends to WebSocket clients instead, unless you turn off `Relay to WebSocket when UDP is off`.
- Mods on the current API send to WebSocket clients only.

The 2.x members are marked obsolete and will be removed in 4.0, so move to `Ztreamer.Register`. UDP stays on by default, and your UDP port settings carry over.

## Special Credit
- [Metalted](https://github.com/metalted) - Created the original plugin.
