namespace RXLogViewer.Models;

public enum LogLevel
{
    Trace = 0,
    Debug = 1,
    Info = 2,
    Warn = 3,
    Error = 4,
    Fatal = 5,
    Unknown = 6
}

public static class LogLevelParser
{
    public static LogLevel Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return LogLevel.Unknown;
        }

        return raw.Trim().ToUpperInvariant() switch
        {
            "TRACE" or "TRC" or "VERBOSE" or "VRB" => LogLevel.Trace,
            "DEBUG" or "DBG" => LogLevel.Debug,
            "INFO" or "INF" or "INFORMATION" => LogLevel.Info,
            "WARN" or "WRN" or "WARNING" => LogLevel.Warn,
            "ERROR" or "ERR" => LogLevel.Error,
            "FATAL" or "FTL" or "CRITICAL" or "CRIT" => LogLevel.Fatal,
            _ => LogLevel.Unknown
        };
    }

    public static string ToDisplayName(LogLevel level) => level switch
    {
        LogLevel.Trace => "Trace",
        LogLevel.Debug => "Debug",
        LogLevel.Info => "Info",
        LogLevel.Warn => "Warn",
        LogLevel.Error => "Error",
        LogLevel.Fatal => "Fatal",
        _ => "Unknown"
    };
}
