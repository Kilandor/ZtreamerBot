using System;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

// ZtreamerBot 3.0.0 self test. Opens its own WebSocket to the game and checks the relay's
// control messages. Every check logs "[ZTB TEST] PASS/FAIL/INFO ..." to the Streamer.bot log.
public class CPHInline
{
    private const string Url = "ws://127.0.0.1:12335/";
    private int passed;
    private int failed;

    public bool Execute()
    {
        passed = 0;
        failed = 0;
        Log("start: " + Url);
        using (var ws = new ClientWebSocket())
        {
            try
            {
                if (!ws.ConnectAsync(new Uri(Url), CancellationToken.None).Wait(5000) || ws.State != WebSocketState.Open)
                {
                    Fail("connect: no connection within 5 s. Is Zeepkist running with ZtreamerBot started?");
                    return Done();
                }
                Pass("connect");

                // a. hello
                JObject hello = WaitFor(ws, m => Str(m, "event") == "hello", 3000);
                if (hello != null && Str(hello, "type") == "ztreamer" && !string.IsNullOrEmpty(Str(hello, "version")))
                    Pass("hello: version " + Str(hello, "version") + ", types " + hello["types"]);
                else
                    Fail("hello: " + (hello == null ? "none within 3 s" : hello.ToString(Newtonsoft.Json.Formatting.None)));

                // b. ping
                Send(ws, "{\"type\":\"ztreamer\",\"action\":\"ping\",\"id\":\"t1\"}");
                JObject pong = WaitFor(ws, m => Str(m, "event") == "pong", 3000);
                if (pong != null && Str(pong, "id") == "t1")
                    Pass("ping: pong with id t1");
                else
                    Fail("ping: " + (pong == null ? "no pong within 3 s" : pong.ToString(Newtonsoft.Json.Formatting.None)));

                // c. types
                Send(ws, "{\"type\":\"ztreamer\",\"action\":\"types\",\"id\":\"t2\"}");
                JObject types = WaitFor(ws, m => Str(m, "event") == "types", 3000);
                if (types != null && Str(types, "id") == "t2")
                    Pass("types: " + types["types"]);
                else
                    Fail("types: " + (types == null ? "no reply within 3 s" : types.ToString(Newtonsoft.Json.Formatting.None)));

                // d. unknown control action
                Send(ws, "{\"type\":\"ztreamer\",\"action\":\"bogus\"}");
                JObject bogus = WaitFor(ws, m => Str(m, "event") == "error", 3000);
                if (bogus != null && Str(bogus, "error") == "unknown action")
                    Pass("bogus action: error 'unknown action'");
                else
                    Fail("bogus action: " + (bogus == null ? "no error within 3 s" : bogus.ToString(Newtonsoft.Json.Formatting.None)));

                // e. unregistered type. With Workshop2Playlist's legacy handler loaded, no error is expected.
                Send(ws, "{\"type\":\"ztbtest-unregistered\",\"n\":1}");
                JObject unknown = WaitFor(ws, m => Str(m, "event") == "error" && Str(m, "for") == "ztbtest-unregistered", 2000);
                Log("INFO unregistered type: " + (unknown == null
                    ? "no error within 2 s (a legacy handler such as Workshop2Playlist took it)"
                    : "got error '" + Str(unknown, "error") + "' (no legacy handler loaded)"));

                ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None).Wait(2000);
            }
            catch (Exception ex)
            {
                Fail("exception: " + (ex.InnerException ?? ex).Message);
            }
        }
        return Done();
    }

    private bool Done()
    {
        // f. summary
        Log("done: " + passed + " passed, " + failed + " failed");
        return failed == 0;
    }

    private void Pass(string text) { passed++; Log("PASS " + text); }
    private void Fail(string text) { failed++; CPH.LogWarn("[ZTB TEST] FAIL " + text); }
    private void Log(string text) { CPH.LogInfo("[ZTB TEST] " + text); }

    private static string Str(JObject obj, string key)
    {
        JToken token = obj[key];
        return token == null || token.Type == JTokenType.Null ? null : token.ToString();
    }

    private static void Send(ClientWebSocket ws, string json)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None).Wait(3000);
    }

    // Reads messages until one matches, skipping others (the game may broadcast in between), or the time runs out.
    private JObject WaitFor(ClientWebSocket ws, Func<JObject, bool> match, int timeoutMs)
    {
        DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < end)
        {
            string text = Receive(ws, (int)Math.Max(1, (end - DateTime.UtcNow).TotalMilliseconds));
            if (text == null)
                return null;
            JObject obj;
            try { obj = JObject.Parse(text); } catch { continue; }
            if (match(obj))
                return obj;
            Log("(skipped) " + text);
        }
        return null;
    }

    // One full text message, or null on timeout or close. A timed out receive stays pending for the next call.
    private ClientWebSocketReceive pending;

    private string Receive(ClientWebSocket ws, int timeoutMs)
    {
        if (pending == null)
            pending = new ClientWebSocketReceive(ws);
        if (!pending.Task.Wait(timeoutMs))
            return null;
        string result = pending.Task.Result;
        pending = null;
        return result;
    }

    // Keeps one receive in flight across WaitFor calls, so a timeout doesn't lose the next message.
    private class ClientWebSocketReceive
    {
        public readonly System.Threading.Tasks.Task<string> Task;

        public ClientWebSocketReceive(ClientWebSocket ws)
        {
            Task = System.Threading.Tasks.Task.Run(() =>
            {
                var buffer = new byte[65536];
                var text = new StringBuilder();
                while (true)
                {
                    WebSocketReceiveResult r = ws.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).Result;
                    if (r.MessageType == WebSocketMessageType.Close)
                        return (string)null;
                    text.Append(Encoding.UTF8.GetString(buffer, 0, r.Count));
                    if (r.EndOfMessage)
                        return text.ToString();
                }
            });
        }
    }
}
