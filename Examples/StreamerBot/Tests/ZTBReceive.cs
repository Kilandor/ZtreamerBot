using System;

// Runs on the "Websocket Client Message" trigger of the ZtreamerBot client and logs each message.
public class CPHInline
{
    public bool Execute()
    {
        object message;
        args.TryGetValue("message", out message);
        CPH.LogInfo("[ZTB TEST] received: " + (message ?? "(no message argument)"));
        return true;
    }
}
