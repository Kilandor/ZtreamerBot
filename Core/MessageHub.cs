using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace ZtreamerBot;

/// <summary>
/// The relay at the centre of ZtreamerBot. Transports hand received messages to it from their
/// own threads; <see cref="Drain"/> runs on Unity's main thread (Plugin.Update) and delivers them
/// by <c>type</c> to registered mods, Zua scripts and the legacy API. Sends from the current API go
/// to WebSocket clients; sends from the 2.x API go over UDP (see <see cref="BroadcastLegacy"/>).
/// </summary>
internal static class MessageHub
{
    private readonly struct Incoming
    {
        public Incoming(string raw, MessageSource source, string clientId)
        {
            Raw = raw;
            Source = source;
            ClientId = clientId;
        }

        public string Raw { get; }
        public MessageSource Source { get; }
        public string ClientId { get; }
    }

    private static readonly ConcurrentQueue<Incoming> incoming = new();
    private static readonly ConcurrentQueue<Action> mainThreadActions = new();
    private static readonly HashSet<string> reportedUnhandledTypes = new(StringComparer.Ordinal);
    private const int MaxReportedUnhandledTypes = 100;
    private static bool udpWarningLogged;
    private static bool legacyDropLogged;
    private static bool wasConnected;

    // Bounds the work done in one frame so a flood of messages can't stall the game.
    private const int MaxMessagesPerFrame = 200;

    // Bounds the messages waiting to be handled, so a client that sends faster than the game
    // handles them can't use up memory. Messages past this are dropped.
    private const int MaxQueuedMessages = 10000;
    private static int queuedCount;
    private static int droppedCount;

    internal static WebSocketTransport WebSocket { get; set; }
    internal static UdpTransport Udp { get; set; }

    internal static int WebSocketClientCount => WebSocket?.ClientCount ?? 0;

    /// <summary>Called by transports, from any thread.</summary>
    internal static void Enqueue(string raw, MessageSource source, string clientId = null)
    {
        if (raw == null)
            return;
        if (Interlocked.Increment(ref queuedCount) > MaxQueuedMessages)
        {
            Interlocked.Decrement(ref queuedCount);
            // Reported from Drain, once per run of drops, rather than from this thread.
            Interlocked.Increment(ref droppedCount);
            return;
        }
        incoming.Enqueue(new Incoming(raw, source, clientId));
    }

    /// <summary>Runs an action on the main thread during the next Drain. Safe from any thread.</summary>
    internal static void Post(Action action)
    {
        if (action != null)
            mainThreadActions.Enqueue(action);
    }

    /// <summary>Called from Plugin.Update on the main thread.</summary>
    internal static void Drain()
    {
        while (mainThreadActions.TryDequeue(out Action action))
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Utilities.Log($"Main thread action failed: {ex}", Utilities.LogLevel.Error);
            }
        }

        UpdateConnectionState();

        int dropped = Interlocked.Exchange(ref droppedCount, 0);
        if (dropped > 0)
            Utilities.Log($"Dropped {dropped} incoming message(s): more than {MaxQueuedMessages} were waiting. " +
                          "A client is sending faster than the game can handle.", Utilities.LogLevel.Warning);

        for (int i = 0; i < MaxMessagesPerFrame && incoming.TryDequeue(out Incoming item); i++)
        {
            Interlocked.Decrement(ref queuedCount);
            try
            {
                Dispatch(item);
            }
            catch (Exception ex)
            {
                Utilities.Log($"Handling a message failed: {ex}\nMessage: {item.Raw}", Utilities.LogLevel.Error);
            }
        }
    }

    /// <summary>Drops anything still queued, for example when the relay is stopped.</summary>
    internal static void Clear()
    {
        while (incoming.TryDequeue(out _))
            Interlocked.Decrement(ref queuedCount);
        reportedUnhandledTypes.Clear();
    }

    /// <summary>
    /// Sends to every WebSocket client. Used by the current API (channels and Zua). UDP is left
    /// out so a DoAction can't run twice when Streamer.bot has both its UDP server and the
    /// dispatcher on.
    /// </summary>
    internal static bool Broadcast(string json)
    {
        if (!CanSend(json))
            return false;
        bool sent = WebSocket != null && WebSocket.IsRunning && WebSocket.Send(json);
        Utilities.Log($"Sent: {json}", Utilities.LogLevel.Debug);
        return sent;
    }

    /// <summary>
    /// Sends for the 2.x API (UDPBroadcast.Send). Goes over UDP while UDP is on. When it's off,
    /// goes to WebSocket clients instead if "Relay to WebSocket when UDP is off" is on, and is
    /// dropped otherwise.
    /// </summary>
    internal static bool BroadcastLegacy(string json)
    {
        if (!CanSend(json))
            return false;
        Plugin plugin = Plugin.Instance;
        if (plugin.udpEnabled.Value)
            return SendUdp(json);
        // The running server, not the Enabled setting: that setting applies on the next start.
        if (plugin.udpRelayToWebSocket.Value && WebSocket != null && WebSocket.IsRunning)
        {
            bool sent = WebSocket.Send(json);
            Utilities.Log($"Sent (2.x API, relayed to WebSocket): {json}", Utilities.LogLevel.Debug);
            return sent;
        }
        if (!legacyDropLogged)
        {
            legacyDropLogged = true;
            Utilities.Log("Dropping sends from the 2.x API (UDPBroadcast.Send): UDP is off and relaying them " +
                          "to WebSocket is off or the WebSocket server isn't running.", Utilities.LogLevel.Debug);
        }
        return false;
    }

    /// <summary>Sends over UDP only, e.g. a reply to a message that arrived over UDP.</summary>
    internal static bool SendUdp(string json)
    {
        if (!CanSend(json))
            return false;
        bool sent = Udp != null && Udp.CanSend && Udp.Send(json);
        Utilities.Log($"Sent (UDP): {json}", Utilities.LogLevel.Debug);
        return sent;
    }

    private static bool CanSend(string json) =>
        !string.IsNullOrEmpty(json) && Plugin.Instance != null && Plugin.Instance.modEnabled.Value;

    /// <summary>Sends to one WebSocket client.</summary>
    internal static bool SendTo(string clientId, string json)
    {
        if (string.IsNullOrEmpty(json) || WebSocket == null || !WebSocket.IsRunning)
            return false;
        return WebSocket.SendTo(clientId, json);
    }

    private static void Dispatch(Incoming item)
    {
        if (!IsFromLiveSource(item))
        {
            Utilities.Log($"Skipped ({item.Source}, sender no longer connected or UDP off): {item.Raw}", Utilities.LogLevel.Debug);
            return;
        }

        Utilities.Log($"Received ({item.Source}): {item.Raw}", Utilities.LogLevel.Debug);

        if (item.Source == MessageSource.Udp && !udpWarningLogged)
        {
            udpWarningLogged = true;
            Utilities.Log("A message arrived over UDP. UDP is deprecated and will be removed in ZtreamerBot 4.0; " +
                          "connect over WebSocket instead (see PROTOCOL.md).", Utilities.LogLevel.Warning);
        }

        JObject json = Utilities.TryParseObject(item.Raw);
        var message = new ZtreamerMessage(item.Raw, json, item.Source, item.ClientId);

        if (message.Type != null && string.Equals(message.Type, Ztreamer.ReservedType, StringComparison.OrdinalIgnoreCase))
        {
            HandleControl(message);
            return;
        }

        bool handled = false;

        if (Ztreamer.TryGetChannel(message.Type, out ZtreamerChannel channel))
        {
            channel.Deliver(message);
            handled = true;
        }

        if (Ztreamer.IsZuaType(message.Type))
            handled |= ZuaEvents.RaiseMessage(message);

        // Legacy API: mods built against 2.x get every message, whatever its type, so they keep
        // working until they move to Ztreamer.Register.
        handled |= InvokeLegacy(message);

        if (!handled)
            ReportUnhandled(message);
    }

    /// <summary>
    /// A message queued just before the relay stopped, from a client that has since been
    /// disconnected (a token change, say), or over UDP while UDP is off, isn't handled.
    /// </summary>
    private static bool IsFromLiveSource(Incoming item)
    {
        switch (item.Source)
        {
            case MessageSource.WebSocket:
                return WebSocket != null && WebSocket.IsRunning && WebSocket.HasClient(item.ClientId);
            case MessageSource.Udp:
                return Udp != null && Udp.IsAccepting;
            default:
                return true;
        }
    }

    private static bool InvokeLegacy(ZtreamerMessage message)
    {
        bool handled = false;
#pragma warning disable CS0618 // The legacy members are obsolete on purpose.
        Action<string> legacy = Plugin.Instance?.StreamerBotUDPAction;
#pragma warning restore CS0618
        if (legacy != null)
        {
            handled = true;
            foreach (Action<string> handler in legacy.GetInvocationList())
            {
                try
                {
                    handler(message.Raw);
                }
                catch (Exception ex)
                {
                    Utilities.Log($"A legacy StreamerBotUDPAction handler threw: {ex}", Utilities.LogLevel.Error);
                }
            }
        }
        handled |= ZuaEvents.RaiseLegacy(message);
        return handled;
    }

    private static void ReportUnhandled(ZtreamerMessage message)
    {
        string key = message.Json == null ? "(not a JSON object)" : message.Type ?? "(no type)";
        // The list only stops repeat warnings, so it stops growing at a limit; past that, unknown
        // types are dropped without a warning until the relay is stopped.
        if (reportedUnhandledTypes.Count < MaxReportedUnhandledTypes && reportedUnhandledTypes.Add(key))
            Utilities.Log($"No mod or script registered the message type {key}; dropping messages of that type.",
                Utilities.LogLevel.Warning);

        if (message.Source == MessageSource.WebSocket && message.ClientId != null)
        {
            var error = new JObject
            {
                ["type"] = Ztreamer.ReservedType,
                ["event"] = "error",
                ["error"] = message.Json == null ? "not a JSON object" : message.Type == null ? "missing type" : "unknown type",
                ["for"] = message.Type
            };
            SendTo(message.ClientId, Utilities.ToJson(error));
        }
    }

    /// <summary>Handles <c>{"type":"ztreamer", "action": ...}</c> messages sent to ZtreamerBot itself.</summary>
    private static void HandleControl(ZtreamerMessage message)
    {
        string action = message.Json?["action"]?.ToString();
        switch (action)
        {
            case "ping":
                message.Reply(new JObject { ["type"] = Ztreamer.ReservedType, ["event"] = "pong", ["id"] = message.Json?["id"] });
                break;
            case "types":
                message.Reply(new JObject
                {
                    ["type"] = Ztreamer.ReservedType,
                    ["event"] = "types",
                    ["types"] = new JArray(Ztreamer.RegisteredTypes),
                    ["id"] = message.Json?["id"]
                });
                break;
            default:
                message.Reply(new JObject
                {
                    ["type"] = Ztreamer.ReservedType,
                    ["event"] = "error",
                    ["error"] = "unknown action",
                    ["for"] = action
                });
                break;
        }
    }

    internal static JObject HelloMessage() => new()
    {
        ["type"] = Ztreamer.ReservedType,
        ["event"] = "hello",
        ["version"] = MyPluginInfo.PLUGIN_VERSION,
        ["types"] = new JArray(Ztreamer.RegisteredTypes)
    };

    private static void UpdateConnectionState()
    {
        bool connected = WebSocketClientCount > 0;
        if (connected == wasConnected)
            return;
        wasConnected = connected;
        Ztreamer.RaiseConnectionChanged(connected);
    }
}
