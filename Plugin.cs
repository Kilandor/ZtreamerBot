using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;
using ZeepSDK.Messaging;
using ZeepSDK.Scripting;
using ZeepSDK.Settings;

namespace ZtreamerBot
{
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    [BepInDependency("ZeepSDK")]
    public class Plugin : BaseUnityPlugin
    {
        public static Plugin Instance;
        public static ManualLogSource baseLogger;

        /// <summary>
        /// 2.x API: raised with every received message, whatever its type. Now raised on the main thread.
        /// Kept as a public field so mods compiled against 2.x keep working. Use <see cref="Ztreamer.Register"/>.
        /// </summary>
        [Obsolete("Use Ztreamer.Register(type) and the channel's MessageReceived event. Removed in 4.0.")]
        public Action<string> StreamerBotUDPAction;

        public ConfigEntry<bool> modEnabled;
        public ConfigEntry<bool> autoStart;

        public ConfigEntry<bool> webSocketEnabled;
        public ConfigEntry<int> webSocketPort;
        public ConfigEntry<bool> webSocketAllowLan;
        public ConfigEntry<string> webSocketToken;

        public ConfigEntry<bool> udpEnabled;
        public ConfigEntry<bool> udpRelayToWebSocket;
        public ConfigEntry<int> udpListenPort;
        public ConfigEntry<int> udpBroadcastPort;

        public static ConfigEntry<bool> generateToken;
        public static ConfigEntry<bool> startServer;
        public static ConfigEntry<bool> stopServer;
        public ConfigEntry<bool> debugEnabled;

        private WebSocketTransport webSocket;
        private UdpTransport udp;
        private bool running;
        private bool startedOnce;

        // The token clients were last checked against, and when a typed change should be applied.
        // The token new connections are checked against: the setting once typing has stopped.
        // Read on Fleck's threads.
        private volatile string appliedToken;
        private float applyTokenAt = -1f;
        private const float TokenTypingDelay = 1f;

        private void Awake()
        {
            Instance = this;
            baseLogger = Logger;
            ConfigSetup();

            webSocket = new WebSocketTransport(() => webSocketPort.Value, () => webSocketAllowLan.Value, () => appliedToken);
            udp = new UdpTransport(() => modEnabled.Value && udpEnabled.Value, () => udpListenPort.Value, () => udpBroadcastPort.Value);
            MessageHub.WebSocket = webSocket;
            MessageHub.Udp = udp;

            ScriptingApi.RegisterEvent<OnZtreamerMessageEvent>();
            ScriptingApi.RegisterEvent<OnStreamerbotUDPEvent>();
            ScriptingApi.RegisterFunction<ZuaFunctions.Register>();
            ScriptingApi.RegisterFunction<ZuaFunctions.Unregister>();
            ScriptingApi.RegisterFunction<ZuaFunctions.Send>();
            ScriptingApi.RegisterFunction<ZuaFunctions.DoAction>();
            ScriptingApi.RegisterFunction<ZuaFunctions.IsConnected>();

            Logger.LogInfo($"Plugin {MyPluginInfo.PLUGIN_GUID} {MyPluginInfo.PLUGIN_VERSION} is loaded!");
        }

        private void Start()
        {
            // Once per game launch. (2.x hooked MainMenuUI.Awake, which ran on every return to the menu.)
            if (startedOnce)
                return;
            startedOnce = true;
            if (modEnabled.Value && autoStart.Value)
                StartRelay(fromUser: false);
        }

        private void Update()
        {
            MessageHub.Drain();
            if (applyTokenAt >= 0f && Time.unscaledTime >= applyTokenAt)
                ApplyTokenChange(generated: false);
        }

        private void OnTokenSettingChanged()
        {
            // The settings text field writes on every keystroke, so wait until typing stops.
            applyTokenAt = Time.unscaledTime + TokenTypingDelay;
        }

        /// <summary>Disconnects every client when the token has changed, so they reconnect with the new one.</summary>
        private void ApplyTokenChange(bool generated)
        {
            applyTokenAt = -1f;
            string token = webSocketToken.Value ?? "";
            if (token == appliedToken)
                return;
            appliedToken = token;

            int closed = webSocket.DisconnectAll("token changed");
            Utilities.Log($"Access token changed, disconnected {closed} client(s).");
            MessengerApi.LogSuccess(generated
                ? $"ZtreamerBot: new access token set, disconnected {closed} client(s). Update your clients' URL (?token=...)."
                : $"ZtreamerBot: access token changed, disconnected {closed} client(s).");
        }

        private void OnDestroy()
        {
            StopRelay(fromUser: false);
        }

        private void ConfigSetup()
        {
            // Descriptions are wrapped at about 70 characters so they fit the settings window.
            modEnabled = Config.Bind("1. General", "Plugin Enabled", true, "Turns ZtreamerBot on or off.");
            modEnabled.SettingChanged += OnModEnabledChanged;
            autoStart = Config.Bind("1. General", "Auto-Start when launching zeepkist", true,
                "Start the relay when the game starts.");

            webSocketEnabled = Config.Bind("2. WebSocket", "Enabled", true,
                "Run the WebSocket server that tools such as Streamer.bot connect to.\n" +
                "Stop and start the relay to apply.");
            webSocketPort = Config.Bind("2. WebSocket", "Port", 12335,
                new ConfigDescription("Clients connect to ws://127.0.0.1:<port>/.\n" +
                                      "Stop and start the relay to apply.",
                    new AcceptableValueRange<int>(1, 65535)));
            webSocketAllowLan = Config.Bind("2. WebSocket", "Allow LAN Connections", false,
                "Accept connections from other computers. Set an access token\n" +
                "if you turn this on. Stop and start the relay to apply.");
            webSocketToken = Config.Bind("2. WebSocket", "Access Token", "",
                "Clients connect with ?token=<value> on the URL. Blank: none needed.\n" +
                "Changing it disconnects connected clients.");
            webSocketToken.SettingChanged += (_, _) => OnTokenSettingChanged();
            appliedToken = webSocketToken.Value ?? "";
            generateToken = Config.Bind("2. WebSocket", "Generate Access Token", false,
                "[Button] Sets Access Token to a new random value.\n" +
                "Connected clients are disconnected.");
            generateToken.SettingChanged += (_, _) => GenerateAccessToken();

            udpEnabled = Config.Bind("3. UDP (deprecated)", "Enabled", true,
                "The old UDP relay. Deprecated: removed in ZtreamerBot 4.0.\n" +
                "While on, mods on the 2.x API send over UDP only.\n" +
                "Turning it off ignores UDP right away; stop and start the relay to close the port.");
            udpRelayToWebSocket = Config.Bind("3. UDP (deprecated)", "Relay to WebSocket when UDP is off", true,
                "When UDP is off, send what mods on the 2.x API send to\n" +
                "WebSocket clients instead. Off: those sends are dropped.");
            udpListenPort = BindRenamed("3. UDP (deprecated)", "Listen Port", 12333,
                "Must match the port in Streamer.bot's UDP Broadcast sub-action.\n" +
                "Stop and start the relay to apply.",
                ("1. General", "UDP Listen Port"));
            udpBroadcastPort = BindRenamed("3. UDP (deprecated)", "Broadcast Port", 12334,
                "Must match Streamer.bot's UDP Server port.",
                ("1. General", "UDP Broadcast Port"));

            startServer = Config.Bind("4. Server Controls", "Start Server", false, "[Button] Starts the relay.");
            startServer.SettingChanged += (_, _) => StartRelay(fromUser: true);
            stopServer = Config.Bind("4. Server Controls", "Stop Server", false, "[Button] Stops the relay.");
            stopServer.SettingChanged += (_, _) => StopRelay(fromUser: true);

            debugEnabled = Config.Bind("9. Dev / Debug", "Debug Logs", false, "Extra log output for troubleshooting.");

            // ZeepSDK lists a section's entries alphabetically; this puts them in the order above.
            SettingsApi.RegisterModSettingsDrawers(this, context => SettingsLayout.Build(context, new ConfigEntryBase[]
            {
                modEnabled, autoStart,
                webSocketEnabled, webSocketPort, webSocketAllowLan, webSocketToken, generateToken,
                udpEnabled, udpRelayToWebSocket, udpListenPort, udpBroadcastPort,
                startServer, stopServer,
                debugEnabled
            }));
        }

        /// <summary>Binds a setting and carries over its value from where 2.x kept it.</summary>
        private ConfigEntry<T> BindRenamed<T>(string section, string key, T defaultValue, string description,
            (string section, string key) oldName)
        {
            var orphans = Traverse.Create(Config).Property("OrphanedEntries").GetValue<Dictionary<ConfigDefinition, string>>();
            // Until it's bound, a key read from the file sits in the orphans. When the new key is
            // already there, it wins over the old one.
            bool hadNewKey = orphans != null && orphans.ContainsKey(new ConfigDefinition(section, key));
            ConfigEntry<T> entry = Config.Bind(section, key, defaultValue, description);
            var oldDefinition = new ConfigDefinition(oldName.section, oldName.key);
            if (orphans != null && orphans.TryGetValue(oldDefinition, out string oldValue))
            {
                if (!hadNewKey)
                    entry.SetSerializedValue(oldValue);
                orphans.Remove(oldDefinition);
                Config.Save();
            }
            return entry;
        }

        /// <summary>Sets the access token to 32 random bytes as hex. Runs on the main thread (settings UI).</summary>
        private void GenerateAccessToken()
        {
            byte[] bytes = new byte[32];
            using (var rng = new RNGCryptoServiceProvider())
                rng.GetBytes(bytes);
            var hex = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes)
                hex.Append(b.ToString("x2"));
            webSocketToken.Value = hex.ToString();
            Utilities.Log("Generated a new WebSocket access token.");
            ApplyTokenChange(generated: true);
        }

        private void OnModEnabledChanged(object sender, EventArgs e)
        {
            if (modEnabled.Value)
            {
                Utilities.Log("Plugin enabled; starting the relay.");
                StartRelay(fromUser: true);
            }
            else
            {
                Utilities.Log("Plugin disabled; stopping the relay.");
                StopRelay(fromUser: false);
            }
        }

        /// <summary>Starts every enabled transport. Messages from the user get toasts; the auto-start only logs.</summary>
        public void StartRelay(bool fromUser)
        {
            if (!modEnabled.Value)
            {
                if (fromUser)
                    MessengerApi.LogWarning("ZtreamerBot is disabled in its settings.");
                return;
            }
            // A transport can stop on its own (a UDP receive error), so check what's actually up.
            bool webSocketUp = !webSocketEnabled.Value || webSocket.IsRunning;
            bool udpUp = !udpEnabled.Value || udp.IsRunning;
            if (running && webSocketUp && udpUp)
            {
                if (fromUser)
                    MessengerApi.LogWarning("ZtreamerBot is already running.");
                return;
            }

            var started = new List<string>();
            var failed = new List<string>();
            TryStart(webSocket, webSocketEnabled.Value, started, failed);
            TryStart(udp, udpEnabled.Value, started, failed);
            running = started.Count > 0;

            foreach (string error in failed)
            {
                Utilities.Log(error, Utilities.LogLevel.Error);
                MessengerApi.LogError($"ZtreamerBot: {error}");
            }
            if (running && fromUser)
                MessengerApi.LogSuccess($"ZtreamerBot started ({string.Join(", ", started)}).");
            else if (!running && failed.Count == 0)
                Utilities.Log("Nothing to start: WebSocket and UDP are both turned off.", Utilities.LogLevel.Warning);
        }

        /// <summary>Stops every transport.</summary>
        public void StopRelay(bool fromUser)
        {
            if (!running && !webSocket.IsRunning && !udp.IsRunning)
            {
                if (fromUser)
                    MessengerApi.LogWarning("ZtreamerBot is not running.");
                return;
            }
            webSocket.Stop();
            udp.Stop();
            MessageHub.Clear();
            running = false;
            if (fromUser)
                MessengerApi.LogSuccess("ZtreamerBot stopped.");
        }

        private static void TryStart(ITransport transport, bool enabled, List<string> started, List<string> failed)
        {
            if (!enabled)
                return;
            if (transport.Start(out string error))
                started.Add(transport.Name);
            else
                failed.Add(error);
        }

        [Obsolete("Use StartRelay. Removed in 4.0.")]
        public void StartServer(object sender, EventArgs e) => StartRelay(fromUser: true);

        [Obsolete("Use StopRelay. Removed in 4.0.")]
        public void StopServer(object sender, EventArgs e) => StopRelay(fromUser: true);

        /// <summary>2.x helper, kept for compatibility. Returns an empty dictionary for invalid JSON.</summary>
        [Obsolete("Use ZtreamerMessage.Json. Removed in 4.0.")]
        public Dictionary<string, object> ParseUDPPayload(string json)
        {
            try
            {
                return JsonConvert.DeserializeObject<Dictionary<string, object>>(json) ?? new Dictionary<string, object>();
            }
            catch (Exception ex)
            {
                Utilities.Log($"JSON parse error: {ex.Message}\nPayload: {json}", Utilities.LogLevel.Error);
                return new Dictionary<string, object>();
            }
        }
    }

    /// <summary>2.x API for sending, kept so mods compiled against it keep working.</summary>
    [Obsolete("Use Ztreamer.Register(type) and the channel's Send or DoAction. Removed in 4.0.")]
    public static class UDPBroadcast
    {
        /// <summary>
        /// Sends the data as JSON over UDP. When UDP is off, sends to WebSocket clients instead if
        /// "Relay to WebSocket when UDP is off" is on.
        /// </summary>
        public static void Send<T>(T data)
        {
            if (data == null)
            {
                Utilities.Log("UDPBroadcast.Send() called with null data!", Utilities.LogLevel.Error);
                return;
            }
            string json;
            try
            {
                json = JsonConvert.SerializeObject(data, Formatting.None);
            }
            catch (Exception ex)
            {
                // 2.x logged this and returned; the caller doesn't expect an exception.
                Utilities.Log($"UDPBroadcast.Send() couldn't serialize the data: {ex.Message}", Utilities.LogLevel.Error);
                return;
            }
            // 2.x could be called from any thread; sends are safe from any thread, so send now.
            MessageHub.BroadcastLegacy(json);
        }
    }
}
