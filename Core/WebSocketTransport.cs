using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Fleck;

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

    // Read on Fleck's threads, to turn away connections that finish opening after Stop.
    private volatile WebSocketServer server;

    // Held while a connection is checked and added, and while Stop or a token change removes
    // clients, so a client is never added and then refused (it could get a broadcast between).
    private readonly object admission = new();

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

    /// <summary>Whether a client is still connected, so messages it sent before leaving can be skipped.</summary>
    public bool HasClient(string clientId) => clientId != null && clients.ContainsKey(clientId);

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
            WebSocketServer owner = created;
            created.Start(socket => Configure(socket, owner));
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
        WebSocketServer current;
        List<IWebSocketConnection> closing;
        lock (admission)
        {
            current = server;
            if (current == null)
                return;
            server = null;
            closing = clients.Values.ToList();
            clients.Clear();
        }
        foreach (IWebSocketConnection client in closing)
        {
            try { client.Close(); } catch { /* the client is gone already */ }
        }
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
    /// Tells every connected client why, then closes it. Each one is removed straight away, so
    /// messages it already sent are skipped (see <see cref="HasClient"/>). Call it after the
    /// new token is in place: a connection checked against the old token is either removed
    /// here or, once this has run, checked against the new one. Returns how many clients were
    /// closed.
    /// </summary>
    public int DisconnectAll(string reason)
    {
        string notice = Utilities.ToJson(new Newtonsoft.Json.Linq.JObject
        {
            ["type"] = Ztreamer.ReservedType,
            ["event"] = "error",
            ["error"] = reason
        });
        List<KeyValuePair<string, IWebSocketConnection>> closing;
        lock (admission)
        {
            closing = clients.ToList();
            clients.Clear();
        }
        int closed = 0;
        foreach (KeyValuePair<string, IWebSocketConnection> pair in closing)
        {
            IWebSocketConnection client = pair.Value;
            SendTo(pair.Key, client, notice);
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
        foreach (KeyValuePair<string, IWebSocketConnection> pair in clients.ToArray())
            sent |= SendTo(pair.Key, pair.Value, json);
        return sent;
    }

    public bool SendTo(string clientId, string json)
    {
        return clientId != null && clients.TryGetValue(clientId, out IWebSocketConnection client) && SendTo(clientId, client, json);
    }

    // A client that can't be sent to is gone, so it's dropped rather than kept as a dead entry.
    private bool SendTo(string id, IWebSocketConnection client, string json)
    {
        if (!client.IsAvailable)
        {
            Drop(id, closeSocket: true);
            return false;
        }
        try
        {
            client.Send(json);
            return true;
        }
        catch (Exception ex)
        {
            Utilities.Log($"WebSocket send failed: {ex.Message}", Utilities.LogLevel.Warning);
            Drop(id, closeSocket: true);
            return false;
        }
    }

    /// <summary>
    /// Removes a client and reports the disconnect. Close, error and a failed send can all get
    /// here for the same client; only the first one that removes it logs.
    /// </summary>
    private void Drop(string id, bool closeSocket)
    {
        if (!clients.TryRemove(id, out IWebSocketConnection socket))
            return;
        if (closeSocket)
        {
            try { socket.Close(); } catch { /* the connection is gone already */ }
        }
        MessageHub.Post(() => Utilities.Log($"WebSocket client disconnected ({ClientCount} connected)."));
    }

    // Runs on a Fleck worker thread for each new connection.
    private void Configure(IWebSocketConnection socket, WebSocketServer owner)
    {
        string id = socket.ConnectionInfo.Id.ToString("N");

        socket.OnOpen = () =>
        {
            string refusal;
            lock (admission)
            {
                refusal = server != owner ? Stopped : RefusalReason(socket);
                if (refusal == null)
                    clients[id] = socket;
            }
            if (refusal == Stopped)
            {
                // The handshake finished after Stop (or after a restart).
                try { socket.Close(); } catch { /* the connection is gone already */ }
                return;
            }
            if (refusal != null)
            {
                Refuse(socket, refusal);
                return;
            }

            string from = socket.ConnectionInfo.ClientIpAddress;
            MessageHub.Post(() =>
            {
                Utilities.Log($"WebSocket client connected from {from} ({ClientCount} connected).");
                SendTo(id, Utilities.ToJson(MessageHub.HelloMessage()));
            });
        };

        socket.OnClose = () => Drop(id, closeSocket: false);

        socket.OnMessage = message =>
        {
            if (clients.ContainsKey(id))
                MessageHub.Enqueue(message, MessageSource.WebSocket, id);
        };

        // Fleck doesn't always raise OnClose after an error (a client killed mid-connection,
        // for one), so an error drops the client too.
        socket.OnError = ex =>
        {
            Utilities.Log($"WebSocket client error: {ex.Message}", Utilities.LogLevel.Debug);
            Drop(id, closeSocket: true);
        };
    }

    private const string Stopped = "stopped";
    private const string Unauthorized = "unauthorized";
    private const string BrowserNeedsToken = "browser connections need an access token";

    /// <summary>Why a connection is refused, or null to accept it.</summary>
    private string RefusalReason(IWebSocketConnection socket)
    {
        // A browser sends the page's Origin; tools such as Streamer.bot don't. With no token,
        // a browser is refused, or any web page open on this computer could connect.
        // The token is read once, so a change part-way through can't mix the two rules.
        string expected = token();
        if (string.IsNullOrEmpty(expected))
            return string.IsNullOrEmpty(socket.ConnectionInfo.Origin) ? null : BrowserNeedsToken;
        return HasToken(socket, expected) ? null : Unauthorized;
    }

    private static void Refuse(IWebSocketConnection socket, string reason)
    {
        string why = reason == BrowserNeedsToken
            ? $"it's a browser page ({socket.ConnectionInfo.Origin}) and no access token is set"
            : "wrong or missing token";
        Utilities.Log($"Refused a WebSocket client from {socket.ConnectionInfo.ClientIpAddress}: {why}.",
            Utilities.LogLevel.Warning);
        try
        {
            socket.Send(Utilities.ToJson(new Newtonsoft.Json.Linq.JObject
            {
                ["type"] = Ztreamer.ReservedType,
                ["event"] = "error",
                ["error"] = reason
            }));
            socket.Close();
        }
        catch
        {
            /* the connection is gone already */
        }
    }

    /// <summary>Whether the URL's ?token= (percent-decoded) matches the expected token.</summary>
    private static bool HasToken(IWebSocketConnection socket, string expected)
    {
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
