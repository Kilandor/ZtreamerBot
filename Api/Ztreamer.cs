using System;
using System.Collections.Generic;
using System.Linq;

namespace ZtreamerBot;

/// <summary>
/// ZtreamerBot's public API. ZtreamerBot relays JSON messages between outside tools and mods:
/// a mod registers the message <c>type</c> it owns and receives only those messages.
/// All callbacks run on Unity's main thread.
/// </summary>
/// <example>
/// <code>
/// var channel = Ztreamer.Register("mymod");
/// channel.MessageReceived += msg => Handle(msg.Json);
/// channel.Send(new { action = "hello" });
/// </code>
/// </example>
public static class Ztreamer
{
    /// <summary>The type ZtreamerBot uses for its own control messages; it can't be registered.</summary>
    public const string ReservedType = "ztreamer";

    private static readonly Dictionary<string, ZtreamerChannel> channels = new(StringComparer.Ordinal);
    private static readonly HashSet<string> zuaTypes = new(StringComparer.Ordinal);

    /// <summary>
    /// Claims a message type. Throws <see cref="InvalidOperationException"/> when another mod or
    /// script already owns it, so two mods can't read each other's messages by accident.
    /// </summary>
    public static ZtreamerChannel Register(string type)
    {
        ValidateType(type);
        if (channels.ContainsKey(type) || zuaTypes.Contains(type))
            throw new InvalidOperationException($"ZtreamerBot: the message type '{type}' is already registered.");
        var channel = new ZtreamerChannel(type);
        channels[type] = channel;
        Utilities.Log($"Registered message type '{type}'.");
        return channel;
    }

    /// <summary>True when the type is registered by a mod or a Zua script.</summary>
    public static bool IsRegistered(string type) =>
        type != null && (channels.ContainsKey(type) || zuaTypes.Contains(type));

    /// <summary>Every registered type.</summary>
    public static IReadOnlyCollection<string> RegisteredTypes =>
        channels.Keys.Concat(zuaTypes).OrderBy(t => t, StringComparer.Ordinal).ToList();

    /// <summary>True while at least one WebSocket client is connected.</summary>
    public static bool IsConnected => MessageHub.WebSocketClientCount > 0;

    /// <summary>How many WebSocket clients are connected.</summary>
    public static int ClientCount => MessageHub.WebSocketClientCount;

    /// <summary>Fires on the main thread when the first client connects (true) or the last one leaves (false).</summary>
    public static event Action<bool> ConnectionChanged;

    internal static void Unregister(ZtreamerChannel channel)
    {
        if (channel == null || !channel.IsRegistered)
            return;
        if (channels.TryGetValue(channel.Type, out ZtreamerChannel current) && current == channel)
            channels.Remove(channel.Type);
        channel.IsRegistered = false;
        Utilities.Log($"Unregistered message type '{channel.Type}'.");
    }

    internal static bool TryGetChannel(string type, out ZtreamerChannel channel)
    {
        channel = null;
        return type != null && channels.TryGetValue(type, out channel);
    }

    internal static bool IsZuaType(string type) => type != null && zuaTypes.Contains(type);

    /// <summary>Registers a type for Zua scripts. Returns an error message, or null on success.</summary>
    internal static string RegisterZuaType(string type)
    {
        try
        {
            ValidateType(type);
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }
        if (channels.ContainsKey(type))
            return $"the message type '{type}' is already registered by a mod";
        if (zuaTypes.Add(type))
            Utilities.Log($"Zua registered message type '{type}'.");
        return null;
    }

    internal static void UnregisterZuaType(string type)
    {
        if (type != null && zuaTypes.Remove(type))
            Utilities.Log($"Zua unregistered message type '{type}'.");
    }

    internal static void RaiseConnectionChanged(bool connected)
    {
        Action<bool> handlers = ConnectionChanged;
        if (handlers == null)
            return;
        foreach (Action<bool> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(connected);
            }
            catch (Exception ex)
            {
                Utilities.Log($"A ConnectionChanged handler threw: {ex}", Utilities.LogLevel.Error);
            }
        }
    }

    private static void ValidateType(string type)
    {
        if (string.IsNullOrWhiteSpace(type))
            throw new ArgumentException("ZtreamerBot: a message type can't be empty.", nameof(type));
        if (string.Equals(type, ReservedType, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"ZtreamerBot: the message type '{ReservedType}' is reserved.", nameof(type));
    }
}
