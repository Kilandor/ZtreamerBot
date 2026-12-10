# Streamer.bot tests

Test actions for checking ZtreamerBot from Streamer.bot. Each logs its result to Streamer.bot's log with the prefix `[ZTB TEST]`.

## Setup

1. Import [../ZtreamerBot-Dispatcher.sb](../ZtreamerBot-Dispatcher.sb) first. It adds the ZtreamerBot client that these tests use.
2. Import [ZtreamerBotTests.sb](ZtreamerBotTests.sb). The actions are in the group **ZtreamerBot Tests**.
3. Check that ZtreamerBot's log shows `1 connected`. An import can leave Streamer.bot with two connections, and then every message arrives twice. Restart Streamer.bot to fix it.
4. For the Zua tests, copy [ztbtest.lua](ztbtest.lua) to `BepInEx\plugins` and type `/zua load ztbtest.lua` in the game's chat.

The send tests use the first client in **Servers/Clients > WebSocket Clients**. If ZtreamerBot isn't first, add a **Set Argument** sub-action before the code that sets `ztbClient` to its position, counting from 0.

## Running

Run each test with right-click > **Test Trigger**, in this order:

| Action | Checks | Expected log |
| --- | --- | --- |
| ZTB Test - Self Test | Opens its own connection and checks the hello, ping, types and error replies. Doesn't need the client. | `PASS` lines, then `5 passed, 0 failed` |
| ZTB Test - Receive | Runs on every message from the client. Not run by hand. | `received: ...` for each message |
| ZTB Test - Send Ping | Sending through the client. | `received: {"type":"ztreamer","event":"pong","id":"sb1"}` |
| ZTB Test - Zua Echo | A Zua script receiving and sending. Needs ztbtest.lua. | `received: {"echo":"hello","n":1,"type":"ztbtest"}` |
| ZTB Test - Zua DoAction | The dispatcher running a DoAction from the game. Needs ztbtest.lua. | `target ran: via=String:zua n=Int64:4 ...` |
| ZTB Test - DoAction Target | Run by DoAction requests. Logs the arguments it got. | |

Each message should be logged once. Seeing it twice means there are two connections (see setup step 3).

## Without Streamer.bot

[ws-send.ps1](ws-send.ps1) connects, sends one message and prints what comes back:

```powershell
.\ws-send.ps1 '{"type":"ztreamer","action":"ping","id":"1"}'
```

## Changing the tests

Edit the C# files or [ZtreamerBotTests.sb.json](ZtreamerBotTests.sb.json), then rebuild the import from the folder above:

```powershell
.\Build-Export.ps1 -Template Tests\ZtreamerBotTests.sb.json
```
