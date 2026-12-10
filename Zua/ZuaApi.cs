using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;
using ZeepSDK.Scripting;
using ZeepSDK.Scripting.ZUA;

namespace ZtreamerBot;

/// <summary>
/// Raises ZtreamerBot's Zua events. ScriptingApi.CallFunction already calls every loaded script,
/// so each event is called once however many scripts listen to it.
/// </summary>
internal static class ZuaEvents
{
    internal const string MessageEventName = "Ztreamer_OnMessage";
    internal const string LegacyEventName = "Streamerbot_OnUDP";

    internal static int MessageListeners;
    internal static int LegacyListeners;

    /// <summary>Ztreamer_OnMessage(type, data) for types a script registered.</summary>
    internal static bool RaiseMessage(ZtreamerMessage message)
    {
        if (MessageListeners <= 0)
            return false;
        ScriptingApi.CallFunction(MessageEventName, message.Type, Utilities.ToPlainValue(message.Json));
        return true;
    }

    /// <summary>The 2.x event Streamerbot_OnUDP(data), raised for every JSON message.</summary>
    internal static bool RaiseLegacy(ZtreamerMessage message)
    {
        if (LegacyListeners <= 0)
            return false;
        object data = message.Json != null ? Utilities.ToPlainValue(message.Json) : new Dictionary<string, object>();
        ScriptingApi.CallFunction(LegacyEventName, data);
        return true;
    }

    // Limits on what a script can send, so a mistake fails the send instead of the game.
    private const int MaxDepth = 64;
    private const int MaxValues = 100000;

    /// <summary>
    /// Converts a Lua value into JSON (a table with keys 1..n becomes an array). Returns false, with
    /// the reason in <paramref name="error"/>, for a table that contains itself or is too large.
    /// </summary>
    internal static bool TryToJson(DynValue value, out JToken json, out string error)
    {
        try
        {
            json = new LuaToJson().Convert(value, 0);
            error = null;
            return true;
        }
        catch (InvalidOperationException ex)
        {
            json = null;
            error = ex.Message;
            return false;
        }
    }

    private sealed class LuaToJson
    {
        private readonly HashSet<Table> path = new();
        private int values;

        public JToken Convert(DynValue value, int depth)
        {
            if (++values > MaxValues)
                throw new InvalidOperationException($"the data has more than {MaxValues} values.");
            return value?.Type == DataType.Table ? Convert(value.Table, depth) : ToJson(value);
        }

        private JToken Convert(Table table, int depth)
        {
            if (table == null)
                return new JObject();
            if (depth >= MaxDepth)
                throw new InvalidOperationException($"the data is nested more than {MaxDepth} tables deep.");
            if (!path.Add(table))
                throw new InvalidOperationException("a table contains itself.");
            try
            {
                int length = table.Length;
                bool isArray = length > 0;
                int count = 0;
                foreach (TablePair pair in table.Pairs)
                {
                    if (!pair.Value.IsNil())
                        count++;
                }
                if (count != length)
                    isArray = false;

                if (isArray)
                {
                    var array = new JArray();
                    for (int i = 1; i <= length; i++)
                        array.Add(Convert(table.Get(i), depth + 1));
                    return array;
                }

                var obj = new JObject();
                foreach (TablePair pair in table.Pairs)
                {
                    if (pair.Value.IsNil())
                        continue;
                    string key = pair.Key.Type == DataType.String ? pair.Key.String : pair.Key.ToPrintString();
                    obj[key] = Convert(pair.Value, depth + 1);
                }
                return obj;
            }
            finally
            {
                path.Remove(table);
            }
        }
    }

    /// <summary>Converts a Lua value that isn't a table into JSON.</summary>
    private static JToken ToJson(DynValue value)
    {
        if (value == null)
            return JValue.CreateNull();
        switch (value.Type)
        {
            case DataType.Nil:
            case DataType.Void:
                return JValue.CreateNull();
            case DataType.Boolean:
                return new JValue(value.Boolean);
            case DataType.Number:
                double number = value.Number;
                if (Math.Abs(number % 1) < double.Epsilon && number >= long.MinValue && number <= long.MaxValue)
                    return new JValue((long)number);
                return new JValue(number);
            case DataType.String:
                return new JValue(value.String);
            default:
                return new JValue(value.ToPrintString());
        }
    }
}

/// <summary>Lua: <c>function Ztreamer_OnMessage(type, data)</c>, for types registered with Ztreamer.Register.</summary>
public class OnZtreamerMessageEvent : ILuaEvent
{
    private bool subscribed;

    public string Name => ZuaEvents.MessageEventName;

    public void Subscribe()
    {
        if (subscribed)
            return;
        subscribed = true;
        ZuaEvents.MessageListeners++;
    }

    public void Unsubscribe()
    {
        if (!subscribed)
            return;
        subscribed = false;
        ZuaEvents.MessageListeners--;
    }
}

/// <summary>
/// Lua: <c>function Streamerbot_OnUDP(data)</c>. Deprecated: fires for every message whatever its
/// type; use Ztreamer.Register and Ztreamer_OnMessage. Removed in 4.0.
/// </summary>
public class OnStreamerbotUDPEvent : ILuaEvent
{
    private bool subscribed;

    public string Name => ZuaEvents.LegacyEventName;

    public void Subscribe()
    {
        if (subscribed)
            return;
        subscribed = true;
        ZuaEvents.LegacyListeners++;
    }

    public void Unsubscribe()
    {
        if (!subscribed)
            return;
        subscribed = false;
        ZuaEvents.LegacyListeners--;
    }
}

/// <summary>Zua functions in the <c>Ztreamer</c> namespace.</summary>
public static class ZuaFunctions
{
    /// <summary>Ztreamer.Register(type): returns true, or false and logs why.</summary>
    public class Register : ILuaFunction
    {
        public string Namespace => "Ztreamer";
        public string Name => "Register";
        public Delegate CreateFunction() => new Func<string, bool>(type =>
        {
            string error = Ztreamer.RegisterZuaType(type);
            if (error == null)
                return true;
            Utilities.Log($"Zua Ztreamer.Register: {error}", Utilities.LogLevel.Error);
            return false;
        });
    }

    /// <summary>Ztreamer.Unregister(type).</summary>
    public class Unregister : ILuaFunction
    {
        public string Namespace => "Ztreamer";
        public string Name => "Unregister";
        public Delegate CreateFunction() => new Action<string>(Ztreamer.UnregisterZuaType);
    }

    /// <summary>Ztreamer.Send(type, table): sends the table as JSON with its type. Returns true when sent.</summary>
    public class Send : ILuaFunction
    {
        public string Namespace => "Ztreamer";
        public string Name => "Send";
        public Delegate CreateFunction() => new Func<string, DynValue, bool>((type, data) =>
        {
            if (!Ztreamer.IsZuaType(type))
            {
                Utilities.Log($"Zua Ztreamer.Send: register '{type}' with Ztreamer.Register first.", Utilities.LogLevel.Error);
                return false;
            }
            if (!ZuaEvents.TryToJson(data, out JToken json, out string error))
            {
                Utilities.Log($"Zua Ztreamer.Send: {error}", Utilities.LogLevel.Error);
                return false;
            }
            if (json is not JObject obj)
            {
                Utilities.Log("Zua Ztreamer.Send: data must be a table with named fields.", Utilities.LogLevel.Error);
                return false;
            }
            obj["type"] = type;
            return MessageHub.Broadcast(Utilities.ToJson(obj));
        });
    }

    /// <summary>Ztreamer.DoAction(type, name, args): sends a Streamer.bot style DoAction request.</summary>
    public class DoAction : ILuaFunction
    {
        public string Namespace => "Ztreamer";
        public string Name => "DoAction";
        public Delegate CreateFunction() => new Func<string, string, DynValue, bool>((type, actionName, args) =>
        {
            if (!Ztreamer.IsZuaType(type))
            {
                Utilities.Log($"Zua Ztreamer.DoAction: register '{type}' with Ztreamer.Register first.", Utilities.LogLevel.Error);
                return false;
            }
            if (string.IsNullOrEmpty(actionName))
                return false;
            if (!ZuaEvents.TryToJson(args, out JToken argsJson, out string error))
            {
                Utilities.Log($"Zua Ztreamer.DoAction: {error}", Utilities.LogLevel.Error);
                return false;
            }
            var request = new JObject
            {
                ["type"] = type,
                ["request"] = "DoAction",
                ["action"] = new JObject { ["name"] = actionName },
                ["args"] = argsJson as JObject ?? new JObject(),
                ["id"] = Guid.NewGuid().ToString("N")
            };
            return MessageHub.Broadcast(Utilities.ToJson(request));
        });
    }

    /// <summary>Ztreamer.IsConnected(): true while a WebSocket client is connected.</summary>
    public class IsConnected : ILuaFunction
    {
        public string Namespace => "Ztreamer";
        public string Name => "IsConnected";
        public Delegate CreateFunction() => new Func<bool>(() => Ztreamer.IsConnected);
    }
}
