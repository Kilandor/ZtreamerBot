using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// ZtreamerBot - DoAction Dispatcher
//
// Runs on the "Websocket Client Message" trigger of the ZtreamerBot client. Messages shaped like
// a Streamer.bot UDP DoAction request run the named action, the way Streamer.bot's UDP server
// does:
//
//   {"request":"DoAction","action":{"id":"<guid>","name":"<name>"},"args":{"key":"value"}}
//
// The action is looked up by id first, then by name. Each entry of "args" becomes an argument of
// the action, and the action runs in its own queue. Every other message is ignored, as are
// ZtreamerBot's own control messages ("type":"ztreamer").
public class CPHInline
{
    public bool Execute()
    {
        object raw;
        if (!args.TryGetValue("message", out raw) || raw == null)
            return true;
        string text = raw.ToString().Trim();
        if (!text.StartsWith("{"))
            return true;

        JObject message;
        try
        {
            message = JObject.Parse(text);
        }
        catch (JsonException)
        {
            return true;
        }

        if (string.Equals(AsString(message["type"]), "ztreamer", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.Equals(AsString(message["request"]), "DoAction", StringComparison.OrdinalIgnoreCase))
            return true;

        JObject action = message["action"] as JObject;
        string id = action == null ? null : AsString(action["id"]);
        string name = action == null ? null : AsString(action["name"]);
        if (string.IsNullOrEmpty(id) && string.IsNullOrEmpty(name))
        {
            CPH.LogWarn("[ZtreamerBot] DoAction without an action id or name: " + text);
            return true;
        }

        JObject actionArgs = message["args"] as JObject;
        if (actionArgs != null)
        {
            foreach (JProperty arg in actionArgs.Properties())
                CPH.SetArgument(arg.Name, ToArgument(arg.Value));
        }

        // false: the action goes through its own queue, like a UDP DoAction, and gets a copy of
        // this action's arguments, including the ones set above.
        if (!string.IsNullOrEmpty(id) && ActionIdExists(id))
            return CPH.RunActionById(id, false);
        if (!string.IsNullOrEmpty(name) && CPH.ActionExists(name))
            return CPH.RunAction(name, false);

        CPH.LogWarn("[ZtreamerBot] DoAction: no action with " +
                    (string.IsNullOrEmpty(id) ? "" : "id " + id + (string.IsNullOrEmpty(name) ? "" : " or ")) +
                    (string.IsNullOrEmpty(name) ? "" : "name '" + name + "'"));
        return true;
    }

    private bool ActionIdExists(string id)
    {
        Guid guid;
        if (!Guid.TryParse(id, out guid))
            return false;
        foreach (var known in CPH.GetActions())
        {
            if (known.Id == guid)
                return true;
        }
        return false;
    }

    private static string AsString(JToken token)
    {
        return token != null && token.Type == JTokenType.String ? (string)token : null;
    }

    // Plain values keep their type (string, long, double, bool); objects and arrays are passed
    // as JSON text.
    private static object ToArgument(JToken value)
    {
        JValue plain = value as JValue;
        if (plain != null)
            return plain.Value;
        return value.ToString(Formatting.None);
    }
}
