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
