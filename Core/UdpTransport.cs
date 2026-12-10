using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace ZtreamerBot;

/// <summary>
/// The original UDP relay, kept for mods and Streamer.bot setups that still use it.
/// Deprecated: it will be removed in ZtreamerBot 4.0.
/// </summary>
internal sealed class UdpTransport : ITransport
{
    private readonly Func<bool> enabled;
    private readonly Func<int> listenPort;
    private readonly Func<int> broadcastPort;
    private readonly object sendLock = new();

    private volatile UdpClient listener;
    private Thread thread;
    private UdpClient sender;

    public UdpTransport(Func<bool> enabled, Func<int> listenPort, Func<int> broadcastPort)
    {
        this.enabled = enabled;
        this.listenPort = listenPort;
        this.broadcastPort = broadcastPort;
    }

    public string Name => "UDP";

    public bool IsRunning => listener != null;

    /// <summary>
    /// UDP sends don't need the listener: 2.x broadcast whether or not it was started, so this
    /// only follows the UDP setting.
    /// </summary>
    public bool CanSend => enabled();

    /// <summary>
    /// Whether received messages are handled: the listener is up and UDP is on. Turning UDP off
    /// leaves the listener open until the relay is stopped, so this checks the setting too.
    /// </summary>
    public bool IsAccepting => listener != null && enabled();

    public bool Start(out string error)
    {
        error = null;
        if (listener != null)
            return true;

        int port = listenPort();
        UdpClient client = null;
        try
        {
            // Created and bound here, on the main thread, so a port that is in use is reported
            // straight away instead of after "started".
            client = new UdpClient(AddressFamily.InterNetwork);
            client.Client.Bind(new IPEndPoint(IPAddress.Any, port));
            client.EnableBroadcast = true;
        }
        catch (Exception ex)
        {
            client?.Close();
            error = $"UDP port {port} couldn't be opened: {ex.Message}";
            return false;
        }

        listener = client;
        thread = new Thread(() => Listen(client)) { IsBackground = true, Name = "ZtreamerBot UDP" };
        thread.Start();
        Utilities.Log($"UDP listener started on port {port} (deprecated).");
        return true;
    }

    public void Stop()
    {
        UdpClient client = listener;
        if (client == null)
            return;
        listener = null;
        // Closing the socket ends the blocking Receive in the listener thread.
        client.Close();
        if (thread != null && thread != Thread.CurrentThread)
            thread.Join(1000);
        thread = null;
        Utilities.Log("UDP listener stopped.");
    }

    public bool Send(string json)
    {
        if (!CanSend)
            return false;
        try
        {
            byte[] datagram = Encoding.UTF8.GetBytes(json);
            lock (sendLock)
            {
                sender ??= new UdpClient { EnableBroadcast = true };
                sender.Send(datagram, datagram.Length, new IPEndPoint(IPAddress.Broadcast, broadcastPort()));
            }
            return true;
        }
        catch (Exception ex)
        {
            Utilities.Log($"UDP send failed: {ex.Message}", Utilities.LogLevel.Error);
            lock (sendLock)
            {
                sender?.Close();
                sender = null;
            }
            return false;
        }
    }

    private void Listen(UdpClient client)
    {
        var remote = new IPEndPoint(IPAddress.Any, 0);
        while (true)
        {
            try
            {
                byte[] bytes = client.Receive(ref remote);
                MessageHub.Enqueue(Encoding.UTF8.GetString(bytes), MessageSource.Udp);
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException ex)
            {
                // Interrupted means Stop() closed the socket.
                if (ex.SocketErrorCode == SocketError.Interrupted || client.Client == null)
                    return;
                // Windows reports ICMP "port unreachable" from an earlier send as ConnectionReset; keep listening.
                if (ex.SocketErrorCode == SocketError.ConnectionReset)
                    continue;
                Failed(client, ex);
                return;
            }
            catch (Exception ex)
            {
                Failed(client, ex);
                return;
            }
        }
    }

    private void Failed(UdpClient client, Exception ex)
    {
        if (listener != client)
            return; // Stop() closed it.
        Utilities.Log($"UDP listener stopped after an error: {ex.Message}", Utilities.LogLevel.Error);
        MessageHub.Post(() =>
        {
            if (listener != client)
                return;
            listener = null;
            thread = null;
            client.Close();
        });
    }
}
