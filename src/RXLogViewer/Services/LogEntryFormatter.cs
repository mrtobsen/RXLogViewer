using System.Text;
using RXLogViewer.Models;

namespace RXLogViewer.Services;

/// <summary>
/// Formats one or more selected LogEntry instances into a clean, readable multi-line text representation
/// suitable for copying into tickets, chats, or incident reports.
/// </summary>
public static class LogEntryFormatter
{
    private static readonly string[] StatusFieldKeys = ["status", "statuscode", "httpstatus", "http_status"];

    public static string FormatEntry(LogEntry entry)
    {
        var sb = new StringBuilder();

        // 1. Header line: [Timestamp] [LEVEL] [Status: ...] Logger: ...
        var headerParts = new List<string>(4);

        if (!string.IsNullOrWhiteSpace(entry.TimestampText))
        {
            headerParts.Add($"[{entry.TimestampText.Trim()}]");
        }

        if (!string.IsNullOrWhiteSpace(entry.LevelText))
        {
            headerParts.Add($"[{entry.LevelText.Trim().ToUpperInvariant()}]");
        }

        var (statusKey, statusValue) = FindStatusField(entry);
        if (!string.IsNullOrWhiteSpace(statusValue))
        {
            headerParts.Add($"[Status: {statusValue.Trim()}]");
        }

        if (!string.IsNullOrWhiteSpace(entry.Logger))
        {
            headerParts.Add($"Logger: {entry.Logger.Trim()}");
        }

        if (headerParts.Count > 0)
        {
            sb.AppendLine(string.Join(" ", headerParts));
        }

        // 2. Message line
        sb.Append("Nachricht: ").Append(entry.Message?.Trim() ?? string.Empty);

        // 3. System message / stacktrace (only if present)
        var extraLines = entry.ExtraFields
            .Where(kvp => !string.Equals(kvp.Key, statusKey, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(kvp.Value))
            .Select(kvp => $"{kvp.Key}: {kvp.Value}")
            .ToList();

        var hasDetails = !string.IsNullOrWhiteSpace(entry.Details);
        if (hasDetails || extraLines.Count > 0)
        {
            sb.AppendLine();
            sb.Append("Systemmeldung: ");

            if (hasDetails)
            {
                sb.Append(entry.Details.TrimEnd());
                if (extraLines.Count > 0)
                {
                    sb.AppendLine();
                    sb.Append(string.Join(Environment.NewLine, extraLines));
                }
            }
            else
            {
                sb.Append(string.Join(" | ", extraLines));
            }
        }

        return sb.ToString();
    }

    public static string FormatEntries(IEnumerable<LogEntry> entries)
    {
        var formatted = entries.Select(FormatEntry).ToList();
        return string.Join(Environment.NewLine + Environment.NewLine, formatted);
    }

    private static (string? Key, string? Value) FindStatusField(LogEntry entry)
    {
        if (entry.ExtraFields.Count == 0)
        {
            return (null, null);
        }

        foreach (var candidate in StatusFieldKeys)
        {
            foreach (var kvp in entry.ExtraFields)
            {
                if (kvp.Key.Equals(candidate, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(kvp.Value))
                {
                    return (kvp.Key, kvp.Value);
                }
            }
        }

        return (null, null);
    }
}
