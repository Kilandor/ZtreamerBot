using System;
using System.Collections.Concurrent;
using System.Linq;
using Fleck;
using ZeepSDK.Messaging;

namespace ZtreamerBot;

/// <summary>
/// The WebSocket server outside tools connect to (Streamer.bot's WebSocket Clients, scripts,
/// overlays). Listens on localhost by default. Fleck raises its callbacks on worker threads,
/// so everything that touches the game goes through <see cref="MessageHub"/>.
/// </summary>
internal sealed class WebSocketTransport : ITransport
{
    private readonly Func<int> port;
    private readonly Func<bool> allowLan;
    private readonly Func<string> token;
    private readonly ConcurrentDictionary<string, IWebSocketConnection> clients = new();

    private WebSocketServer server;

    static WebSocketTransport()
    {
        FleckLog.Level = Fleck.LogLevel.Warn;
        FleckLog.LogAction = (level, message, ex) =>
        {
            if (level < Fleck.LogLevel.Warn)
                return;
            string text = ex == null ? $"WebSocket: {message}" : $"WebSocket: {message} ({ex.Message})";
            Utilities.Log(text, level == Fleck.LogLevel.Error ? Utilities.LogLevel.Error : Utilities.LogLevel.Warning);
        };
    }

    public WebSocketTransport(Func<int> port, Func<bool> allowLan, Func<string> token)
    {
        this.port = port;
        this.allowLan = allowLan;
        this.token = token;
    }

    public string Name => "WebSocket";

    public bool IsRunning => server != null;

    public int ClientCount => clients.Count;

    /// <summary>The address the server listens on, for logs and the settings screen.</summary>
    public string Url => $"ws://{(allowLan() ? "0.0.0.0" : "127.0.0.1")}:{port()}/";

    public bool Start(out string error)
    {
        error = null;
        if (server != null)
            return true;

        if (allowLan() && string.IsNullOrEmpty(token()))
            Utilities.Log("The WebSocket server accepts LAN connections without an access token. " +
                          "Anyone on your network can send messages to the game.", Utilities.LogLevel.Warning);

        WebSocketServer created = null;
        try
        {
            created = new WebSocketServer(Url) { RestartAfterListenError = true };
            created.Start(Configure);
        }
        catch (Exception ex)
        {
            try { created?.Dispose(); } catch { /* already failed */ }
            error = $"WebSocket port {port()} couldn't be opened: {ex.Message}";
            return false;
        }

        server = created;
        Utilities.Log($"WebSocket server listening on {Url}");
        return true;
    }

    public void Stop()
    {
        WebSocketServer current = server;
        if (current == null)
            return;
        server = null;
        foreach (IWebSocketConnection client in clients.Values.ToList())
        {
            try { client.Close(); } catch { /* the client is gone already */ }
        }
        clients.Clear();
        try
        {
            current.Dispose();
        }
        catch (Exception ex)
        {
            Utilities.Log($"Stopping the WebSocket server: {ex.Message}", Utilities.LogLevel.Warning);
        }
        Utilities.Log("WebSocket server stopped.");
    }

    /// <summary>
    /// Tells every connected client why, then closes it. Fleck's OnClose then does the usual
    /// disconnect bookkeeping. Returns how many clients were closed.
    /// </summary>
    public int DisconnectAll(string reason)
    {
        string notice = Utilities.ToJson(new Newtonsoft.Json.Linq.JObject
        {
            ["type"] = Ztreamer.ReservedType,
            ["event"] = "error",
            ["error"] = reason
        });
        int closed = 0;
        foreach (IWebSocketConnection client in clients.Values.ToList())
        {
            SendTo(client, notice);
            try
            {
                client.Close(4001);
                closed++;
            }
            catch (Exception ex)
            {
                Utilities.Log($"Closing a WebSocket client: {ex.Message}", Utilities.LogLevel.Warning);
            }
        }
        return closed;
    }

    public bool Send(string json)
    {
        bool sent = false;
        foreach (IWebSocketConnection client in clients.Values)
            sent |= SendTo(client, json);
        return sent;
    }

    public bool SendTo(string clientId, string json)
    {
        return clientId != null && clients.TryGetValue(clientId, out IWebSocketConnection client) && SendTo(client, json);
    }

    private static bool SendTo(IWebSocketConnection client, string json)
    {
        if (!client.IsAvailable)
            return false;
        try
        {
            client.Send(json);
            return true;
        }
        catch (Exception ex)
        {
            Utilities.Log($"WebSocket send failed: {ex.Message}", Utilities.LogLevel.Warning);
            return false;
        }
    }

    // Runs on a Fleck worker thread for each new connection.
    private void Configure(IWebSocketConnection socket)
    {
        string id = socket.ConnectionInfo.Id.ToString("N");

        socket.OnOpen = () =>
        {
            if (!IsAuthorized(socket))
            {
                Utilities.Log($"Refused a WebSocket client from {socket.ConnectionInfo.ClientIpAddress}: wrong or missing token.",
                    Utilities.LogLevel.Warning);
                socket.Send(Utilities.ToJson(new Newtonsoft.Json.Linq.JObject
                {
                    ["type"] = Ztreamer.ReservedType,
                    ["event"] = "error",
                    ["error"] = "unauthorized"
                }));
                socket.Close();
                return;
            }

            clients[id] = socket;
            string from = socket.ConnectionInfo.ClientIpAddress;
            MessageHub.Post(() =>
            {
                Utilities.Log($"WebSocket client connected from {from} ({ClientCount} connected).");
                MessengerApi.Log($"ZtreamerBot: client connected ({ClientCount})");
                SendTo(id, Utilities.ToJson(MessageHub.HelloMessage()));
            });
        };

        socket.OnClose = () =>
        {
            if (!clients.TryRemove(id, out _))
                return;
            MessageHub.Post(() =>
            {
                Utilities.Log($"WebSocket client disconnected ({ClientCount} connected).");
                if (server != null)
                    MessengerApi.Log($"ZtreamerBot: client disconnected ({ClientCount})");
            });
        };

        socket.OnMessage = message =>
        {
            if (clients.ContainsKey(id))
                MessageHub.Enqueue(message, MessageSource.WebSocket, id);
        };

        socket.OnError = ex =>
            Utilities.Log($"WebSocket client error: {ex.Message}", Utilities.LogLevel.Debug);
    }

    private bool IsAuthorized(IWebSocketConnection socket)
    {
        string expected = token();
        if (string.IsNullOrEmpty(expected))
            return true;
        string path = socket.ConnectionInfo.Path ?? "";
        int query = path.IndexOf('?');
        if (query < 0)
            return false;
        foreach (string pair in path.Substring(query + 1).Split('&'))
        {
            int eq = pair.IndexOf('=');
            if (eq <= 0)
                continue;
            if (pair.Substring(0, eq) == "token" && Uri.UnescapeDataString(pair.Substring(eq + 1)) == expected)
                return true;
        }
        return false;
    }
}
