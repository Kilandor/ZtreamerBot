using System;
using Newtonsoft.Json.Linq;

namespace ZtreamerBot;

/// <summary>
/// A plugin's claim on one message <c>type</c>. It receives only messages with that type, and
/// everything it sends carries that type. Get one from <see cref="Ztreamer.Register"/>.
/// </summary>
public sealed class ZtreamerChannel
{
    internal ZtreamerChannel(string type)
    {
        Type = type;
    }

    /// <summary>The message type this channel owns.</summary>
    public string Type { get; }

    /// <summary>False once <see cref="Unregister"/> has been called.</summary>
    public bool IsRegistered { get; internal set; } = true;

    /// <summary>Fires on Unity's main thread for each message whose <c>type</c> matches.</summary>
    public event Action<ZtreamerMessage> MessageReceived;

    /// <summary>
    /// Sends a JSON object to every connected client. The channel's <c>type</c> is added when
    /// the payload has none. Accepts a JObject, a JSON string, or any object Newtonsoft can serialize.
    /// Returns false when nothing could be sent (no transport running, or not a JSON object).
    /// </summary>
    public bool Send(object payload)
    {
        if (!IsRegistered)
        {
            Utilities.Log($"Send on the unregistered channel '{Type}' ignored.", Utilities.LogLevel.Warning);
            return false;
        }
        JObject obj = Utilities.ToJObject(payload);
        if (obj == null)
        {
            Utilities.Log($"Channel '{Type}': Send needs a JSON object.", Utilities.LogLevel.Error);
            return false;
        }
        if (obj["type"] == null)
            obj["type"] = Type;
        return MessageHub.Broadcast(Utilities.ToJson(obj));
    }

    /// <summary>
    /// Sends a Streamer.bot style request: <c>{"type", "request":"DoAction", "action":{"name"}, "args", "id"}</c>.
    /// </summary>
    public bool DoAction(string actionName, object args = null)
    {
        if (string.IsNullOrEmpty(actionName))
            return false;
        var request = new JObject
        {
            ["type"] = Type,
            ["request"] = "DoAction",
            ["action"] = new JObject { ["name"] = actionName },
            ["args"] = args == null ? new JObject() : (JToken)(Utilities.ToJObject(args) ?? new JObject()),
            ["id"] = Guid.NewGuid().ToString("N")
        };
        return Send(request);
    }

    /// <summary>Releases the type so this channel stops receiving messages.</summary>
    public void Unregister()
    {
        Ztreamer.Unregister(this);
    }

    internal void Deliver(ZtreamerMessage message)
    {
        Action<ZtreamerMessage> handlers = MessageReceived;
        if (handlers == null)
            return;
        foreach (Action<ZtreamerMessage> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(message);
            }
            catch (Exception ex)
            {
                Utilities.Log($"A handler for '{Type}' threw: {ex}", Utilities.LogLevel.Error);
            }
        }
    }
}
