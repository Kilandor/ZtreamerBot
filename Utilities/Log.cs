using BepInEx.Logging;

namespace ZtreamerBot;

public partial class Utilities
{
    public enum LogLevel
    {
        Info = 0,
        Warning = 1,
        Debug = 2,
        Error = 3
    }

    /// <summary>
    /// Shows an in-game toast. The messenger doesn't exist until the game has loaded, and a
    /// client can connect before that, so a toast that can't be shown is skipped.
    /// </summary>
    public static void Toast(string message)
    {
        try
        {
            ZeepSDK.Messaging.MessengerApi.Log(message);
        }
        catch (System.Exception ex)
        {
            Log($"Toast skipped ({ex.GetType().Name}): {message}", LogLevel.Debug);
        }
    }

    public static void Log(string message, LogLevel level = LogLevel.Info)
    {
        ManualLogSource logger = Plugin.baseLogger;
        if (logger == null)
            return;
        switch (level)
        {
            default:
            case LogLevel.Info:
                logger.LogInfo(message);
                break;
            case LogLevel.Warning:
                logger.LogWarning(message);
                break;
            case LogLevel.Debug:
                // BepInEx hides its Debug level by default, so debug lines are written as Info
                // once the "Debug Logs" setting is on.
                if (Plugin.Instance != null && Plugin.Instance.debugEnabled != null && Plugin.Instance.debugEnabled.Value)
                    logger.LogInfo("[Debug] " + message);
                break;
            case LogLevel.Error:
                logger.LogError(message);
                break;
        }
    }
}
