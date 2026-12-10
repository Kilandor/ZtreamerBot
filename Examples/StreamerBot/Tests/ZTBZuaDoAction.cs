using System;

// ZTB Test - Zua DoAction. Needs ztbtest.lua loaded in game and the DoAction dispatcher imported.
// The script answers with a DoAction for ZTB Test - DoAction Target, which should log via=zua n=4.
// Sends one JSON message to the game over the ZtreamerBot WebSocket client.
// Arguments:
//   ztbMessage - optional; the JSON to send instead of the default below.
//   ztbClient  - the position of the "ZtreamerBot" client in Servers/Clients > WebSocket Clients,
//                counting from 0. Defaults to 0; set it with a Set Argument sub-action if the
//                ZtreamerBot client isn't first in that list.
public class CPHInline
{
    private const string DefaultMessage = "{\"type\":\"ztbtest\",\"action\":\"doaction\"}";

    public bool Execute()
    {
        int client = 0;
        object value;
        if (args.TryGetValue("ztbClient", out value) && value != null)
            int.TryParse(value.ToString(), out client);

        object message;
        if (!args.TryGetValue("ztbMessage", out message) || message == null)
            message = DefaultMessage;

        if (!CPH.WebsocketIsConnected(client))
        {
            CPH.LogWarn("[ZTB TEST] FAIL send: WebSocket client " + client + " is not connected. Connect the ZtreamerBot client, or set ztbClient to its position.");
            return false;
        }

        CPH.WebsocketSend(message.ToString(), client);
        CPH.LogInfo("[ZTB TEST] sent on client " + client + ": " + message);
        return true;
    }
}
