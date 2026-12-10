using Newtonsoft.Json.Linq;

namespace ZtreamerBot;

/// <summary>Where a message came from.</summary>
public enum MessageSource
{
    WebSocket,
    /// <summary>The deprecated UDP listener.</summary>
    Udp
}

/// <summary>
/// A message received from an outside tool, delivered on Unity's main thread.
/// </summary>
public sealed class ZtreamerMessage
{
    internal ZtreamerMessage(string raw, JObject json, MessageSource source, string clientId)
    {
        Raw = raw;
        Json = json;
        Source = source;
        ClientId = clientId;
        Type = json?["type"]?.Type == JTokenType.String ? (string)json["type"] : null;
    }

    /// <summary>The message exactly as it arrived.</summary>
    public string Raw { get; }

    /// <summary>The message parsed as a JSON object, or null when it isn't one.</summary>
    public JObject Json { get; }

    /// <summary>The message's <c>type</c> field, or null.</summary>
    public string Type { get; }

    /// <summary>The transport it arrived on.</summary>
    public MessageSource Source { get; }

    /// <summary>The WebSocket client's id, or null for UDP.</summary>
    public string ClientId { get; }

    /// <summary>
    /// Sends a reply to the client this message came from only. A message that arrived over UDP
    /// is answered over UDP (it has no way to reply to one sender).
    /// </summary>
    public bool Reply(object payload)
    {
        JObject obj = Utilities.ToJObject(payload);
        if (obj != null && Type != null && obj["type"] == null)
            obj["type"] = Type;
        string json = obj != null ? Utilities.ToJson(obj) : Utilities.ToJson(payload);
        if (json == null)
            return false;
        if (Source == MessageSource.WebSocket && ClientId != null)
            return MessageHub.SendTo(ClientId, json);
        if (Source == MessageSource.Udp)
            return MessageHub.SendUdp(json);
        return MessageHub.Broadcast(json);
    }
}
