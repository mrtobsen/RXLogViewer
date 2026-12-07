using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using RXLogViewer.Models;

namespace RXLogViewer.Services;

public sealed class LogParserValidationResult
{
    public bool IsValid { get; init; }
    public string? ErrorMessage { get; init; }
    public string? GeneratedRegex { get; init; }
}

/// <summary>
/// Parses lines using presets, delimiters, NLog layouts, custom regex, or JSON lines,
/// and cleanly associates multi-line continuations (stacktraces, payloads) with their parent entry.
/// </summary>
public sealed class LogParserEngine
{
    private static readonly Regex StandardNLogRegex = new(
        @"^(?<timestamp>\d{4}-\d{2}-\d{2}[\sT]\d{2}:\d{2}:\d{2}(?:[.,]\d+)?(?:Z|[+-]\d{2}:?\d{2})?)\s*\|\s*(?<level>TRACE|DEBUG|INFO|INFORMATION|WARN|WARNING|ERROR|FATAL|CRITICAL|OFF|TRC|DBG|INF|WRN|ERR|FTL)\s*\|\s*(?<logger>[^|\r\n]*?)\s*\|\s*(?<message>[^|\r\n]*?)(?:\|(?<exception>.*))?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex TimestampStartRegex = new(
        @"^\s*(?:\d{4}[-/.]\d{2}[-/.]\d{2}(?:[\sT]\d{2}:\d{2}:\d{2}(?:[.,]\d+)?)?|\d{2}\.\d{2}\.\d{4}\s+\d{2}:\d{2}:\d{2}|\d{2}:\d{2}:\d{2}(?:[.,]\d+)?)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly ImportConfiguration _config;
    private readonly Regex? _compiledRegex;
    private readonly char? _delimiter;

    public string? GeneratedRegexPattern { get; }

    private LogParserEngine(ImportConfiguration config, Regex? compiledRegex, char? delimiter, string? generatedPattern)
    {
        _config = config;
        _compiledRegex = compiledRegex;
        _delimiter = delimiter;
        GeneratedRegexPattern = generatedPattern;
    }

    public static (LogParserEngine? Engine, LogParserValidationResult Validation) TryCreate(ImportConfiguration config)
    {
        try
        {
            switch (config.Preset.Kind)
            {
                case LogPatternKind.StandardNLog:
                    return (
                        new LogParserEngine(config, StandardNLogRegex, null, StandardNLogRegex.ToString()),
                        new LogParserValidationResult { IsValid = true, GeneratedRegex = StandardNLogRegex.ToString() });

                case LogPatternKind.DelimiterPipe:
                    return (
                        new LogParserEngine(config, null, '|', null),
                        new LogParserValidationResult { IsValid = true });

                case LogPatternKind.DelimiterSemicolon:
                    return (
                        new LogParserEngine(config, null, ';', null),
                        new LogParserValidationResult { IsValid = true });

                case LogPatternKind.DelimiterTab:
                    return (
                        new LogParserEngine(config, null, '\t', null),
                        new LogParserValidationResult { IsValid = true });

                case LogPatternKind.JsonLines:
                    return (
                        new LogParserEngine(config, null, null, null),
                        new LogParserValidationResult { IsValid = true });

                case LogPatternKind.CustomNLogLayout:
                {
                    var patternText = string.IsNullOrWhiteSpace(config.CustomPattern)
                        ? config.Preset.DefaultPattern
                        : config.CustomPattern;

                    var regexStr = NLogLayoutConverter.ConvertToRegexPattern(patternText);
                    var regex = new Regex(regexStr, RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
                    return (
                        new LogParserEngine(config, regex, null, regexStr),
                        new LogParserValidationResult { IsValid = true, GeneratedRegex = regexStr });
                }

                case LogPatternKind.CustomRegex:
                {
                    var patternText = string.IsNullOrWhiteSpace(config.CustomPattern)
                        ? config.Preset.DefaultPattern
                        : config.CustomPattern;

                    var regex = new Regex(patternText, RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
                    return (
                        new LogParserEngine(config, regex, null, patternText),
                        new LogParserValidationResult { IsValid = true, GeneratedRegex = patternText });
                }

                default:
                    return (null, new LogParserValidationResult { IsValid = false, ErrorMessage = "Unbekannter Mustertyp." });
            }
        }
        catch (Exception ex)
        {
            return (null, new LogParserValidationResult
            {
                IsValid = false,
                ErrorMessage = $"Ungültiges Muster: {ex.Message}"
            });
        }
    }

    public List<LogEntry> ParseLines(IEnumerable<string> lines, CancellationToken ct = default)
    {
        var results = new List<LogEntry>();
        var session = CreateSession();

        var lineNumber = 0;
        foreach (var line in lines)
        {
            ct.ThrowIfCancellationRequested();
            lineNumber++;
            var completed = session.ProcessLine(line, lineNumber);
            if (completed is not null)
            {
                results.Add(completed);
            }
        }

        var tail = session.Flush();
        if (tail is not null)
        {
            results.Add(tail);
        }

        return results;
    }

    public StreamingParseSession CreateSession() => new(this);

    private LogEntry? TryParseNewEntry(string line, int lineNumber, bool hasExistingEntry)
    {
        return _config.Preset.Kind switch
        {
            LogPatternKind.StandardNLog => ParseWithRegex(line, lineNumber, _compiledRegex!),
            LogPatternKind.CustomNLogLayout => ParseWithRegex(line, lineNumber, _compiledRegex!),
            LogPatternKind.CustomRegex => ParseWithRegex(line, lineNumber, _compiledRegex!),
            LogPatternKind.JsonLines => ParseJsonLine(line, lineNumber),
            LogPatternKind.DelimiterPipe or LogPatternKind.DelimiterSemicolon or LogPatternKind.DelimiterTab =>
                ParseDelimitedLine(line, lineNumber, _delimiter!.Value, hasExistingEntry),
            _ => null
        };
    }

    private static LogEntry? ParseWithRegex(string line, int lineNumber, Regex regex)
    {
        var match = regex.Match(line);
        if (!match.Success)
        {
            return null;
        }

        var entry = new LogEntry
        {
            LineNumber = lineNumber,
            RawText = line
        };

        var groupNames = regex.GetGroupNames();
        var hasNamedGroups = false;

        foreach (var groupName in groupNames)
        {
            if (groupName == "0" || int.TryParse(groupName, out _))
            {
                continue;
            }

            var group = match.Groups[groupName];
            if (!group.Success)
            {
                continue;
            }

            hasNamedGroups = true;
            var value = group.Value.Trim();

            switch (groupName.ToLowerInvariant())
            {
                case "timestamp":
                case "time":
                case "date":
                case "longdate":
                    entry.TimestampText = value;
                    entry.Timestamp = TryParseTimestamp(value);
                    break;

                case "level":
                case "severity":
                case "status":
                    entry.Level = LogLevelParser.Parse(value);
                    entry.LevelText = string.IsNullOrEmpty(value)
                        ? LogLevelParser.ToDisplayName(entry.Level)
                        : value.ToUpperInvariant();
                    break;

                case "logger":
                case "source":
                case "callsite":
                    entry.Logger = value;
                    break;

                case "message":
                case "msg":
                    entry.Message = value;
                    break;

                case "exception":
                case "details":
                case "system":
                case "systemmessage":
                    entry.Details = value;
                    break;

                default:
                    if (!string.IsNullOrEmpty(value))
                    {
                        entry.ExtraFields[groupName] = value;
                    }
                    break;
            }
        }

        // Fallback if the user provided a custom regex with numbered capture groups only
        if (!hasNamedGroups && match.Groups.Count > 1)
        {
            ApplyPositionalFields(entry, match.Groups.Cast<Group>().Skip(1).Select(g => g.Value.Trim()).ToArray());
        }

        if (string.IsNullOrEmpty(entry.LevelText))
        {
            entry.LevelText = LogLevelParser.ToDisplayName(entry.Level);
        }

        return entry;
    }

    private static LogEntry? ParseDelimitedLine(string line, int lineNumber, char delimiter, bool hasExistingEntry)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        // Indented lines (e.g., "   at Namespace.Class.Method()") belong to the previous entry as stacktrace continuations
        if (hasExistingEntry && (line[0] == ' ' || line[0] == '\t') && delimiter != '\t')
        {
            return null;
        }

        var parts = line.Split(delimiter);
        if (parts.Length < 2)
        {
            return null;
        }

        // When we already have an active entry, verify this line actually begins a new structured log record
        // (e.g., starts with a timestamp OR contains a recognizable log level in column 0 or 1, OR has >= 4 columns).
        if (hasExistingEntry)
        {
            var looksLikeTimestamp = TimestampStartRegex.IsMatch(parts[0]);
            var hasLevelInCol0 = LogLevelParser.Parse(parts[0]) != LogLevel.Unknown;
            var hasLevelInCol1 = parts.Length > 1 && LogLevelParser.Parse(parts[1]) != LogLevel.Unknown;

            if (!looksLikeTimestamp && !hasLevelInCol0 && !hasLevelInCol1)
            {
                return null;
            }
        }

        var entry = new LogEntry
        {
            LineNumber = lineNumber,
            RawText = line
        };

        ApplyPositionalFields(entry, parts.Select(p => p.Trim()).ToArray());
        return entry;
    }

    private static void ApplyPositionalFields(LogEntry entry, string[] fields)
    {
        if (fields.Length == 0)
        {
            return;
        }

        if (fields.Length == 1)
        {
            entry.Message = fields[0];
            entry.LevelText = LogLevelParser.ToDisplayName(entry.Level);
            return;
        }

        // Standard layout assumption: Timestamp | Level | Logger | Message [| Exception/SystemMessage...]
        if (fields.Length == 2)
        {
            if (TimestampStartRegex.IsMatch(fields[0]))
            {
                entry.TimestampText = fields[0];
                entry.Timestamp = TryParseTimestamp(fields[0]);
                entry.Message = fields[1];
            }
            else if (LogLevelParser.Parse(fields[0]) != LogLevel.Unknown)
            {
                entry.Level = LogLevelParser.Parse(fields[0]);
                entry.LevelText = fields[0].ToUpperInvariant();
                entry.Message = fields[1];
            }
            else
            {
                entry.Logger = fields[0];
                entry.Message = fields[1];
            }
        }
        else if (fields.Length == 3)
        {
            entry.TimestampText = fields[0];
            entry.Timestamp = TryParseTimestamp(fields[0]);
            entry.Level = LogLevelParser.Parse(fields[1]);
            entry.LevelText = string.IsNullOrEmpty(fields[1]) ? LogLevelParser.ToDisplayName(entry.Level) : fields[1].ToUpperInvariant();
            entry.Message = fields[2];
        }
        else
        {
            entry.TimestampText = fields[0];
            entry.Timestamp = TryParseTimestamp(fields[0]);
            entry.Level = LogLevelParser.Parse(fields[1]);
            entry.LevelText = string.IsNullOrEmpty(fields[1]) ? LogLevelParser.ToDisplayName(entry.Level) : fields[1].ToUpperInvariant();
            entry.Logger = fields[2];
            entry.Message = fields[3];

            if (fields.Length > 4)
            {
                entry.Details = string.Join(" | ", fields.Skip(4).Where(f => !string.IsNullOrEmpty(f)));
            }
        }

        if (string.IsNullOrEmpty(entry.LevelText))
        {
            entry.LevelText = LogLevelParser.ToDisplayName(entry.Level);
        }
    }

    private static LogEntry? ParseJsonLine(string line, int lineNumber)
    {
        var trimmed = line.Trim();
        if (!trimmed.StartsWith('{') || !trimmed.EndsWith('}'))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var entry = new LogEntry
            {
                LineNumber = lineNumber,
                RawText = line
            };

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var key = prop.Name;
                var value = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString() ?? string.Empty
                    : prop.Value.ToString();

                switch (key.ToLowerInvariant())
                {
                    case "time":
                    case "timestamp":
                    case "@t":
                    case "date":
                    case "longdate":
                        entry.TimestampText = value;
                        entry.Timestamp = TryParseTimestamp(value);
                        break;

                    case "level":
                    case "@l":
                    case "severity":
                    case "status":
                        entry.Level = LogLevelParser.Parse(value);
                        entry.LevelText = string.IsNullOrEmpty(value)
                            ? LogLevelParser.ToDisplayName(entry.Level)
                            : value.ToUpperInvariant();
                        break;

                    case "logger":
                    case "source":
                    case "sourcecontext":
                    case "category":
                        entry.Logger = value;
                        break;

                    case "message":
                    case "msg":
                    case "@m":
                    case "@mt":
                        entry.Message = value;
                        break;

                    case "exception":
                    case "@x":
                    case "error":
                    case "stacktrace":
                    case "details":
                        entry.Details = value;
                        break;

                    default:
                        if (!string.IsNullOrEmpty(value))
                        {
                            entry.ExtraFields[key] = value;
                        }
                        break;
                }
            }

            if (string.IsNullOrEmpty(entry.LevelText))
            {
                entry.LevelText = LogLevelParser.ToDisplayName(entry.Level);
            }

            return entry;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static DateTime? TryParseTimestamp(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        // Normalize German comma milliseconds e.g. "2026-04-12 08:00:01,104" -> "2026-04-12 08:00:01.104"
        var normalized = text.Replace(',', '.');
        if (DateTime.TryParse(normalized, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dt))
        {
            return dt;
        }

        if (DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out dt))
        {
            return dt;
        }

        return null;
    }

    public sealed class StreamingParseSession
    {
        private readonly LogParserEngine _engine;
        private LogEntry? _currentEntry;
        private StringBuilder? _detailsBuffer;
        private StringBuilder? _rawBuffer;
        private int _entryCounter;

        internal StreamingParseSession(LogParserEngine engine)
        {
            _engine = engine;
        }

        public LogEntry? ProcessLine(string line, int lineNumber)
        {
            if (_engine._config.SkipEmptyLines && string.IsNullOrWhiteSpace(line) && _currentEntry is null)
            {
                return null;
            }

            var parsed = _engine.TryParseNewEntry(line, lineNumber, _currentEntry is not null);
            if (parsed is not null)
            {
                var finished = FinalizeCurrent();
                _entryCounter++;
                parsed.EntryNumber = _entryCounter;
                _currentEntry = parsed;
                _detailsBuffer = string.IsNullOrEmpty(parsed.Details) ? null : new StringBuilder(parsed.Details);
                _rawBuffer = new StringBuilder(line);
                return finished;
            }

            // Continuation line (e.g., stacktrace, inner exception, JSON/XML payload)
            if (_currentEntry is not null)
            {
                if (_engine._config.SkipEmptyLines && string.IsNullOrWhiteSpace(line))
                {
                    return null;
                }

                _detailsBuffer ??= new StringBuilder();
                if (_detailsBuffer.Length > 0)
                {
                    _detailsBuffer.AppendLine();
                }

                _detailsBuffer.Append(line);
                _rawBuffer!.AppendLine().Append(line);
            }

            return null;
        }

        public LogEntry? Flush() => FinalizeCurrent();

        private LogEntry? FinalizeCurrent()
        {
            if (_currentEntry is null)
            {
                return null;
            }

            if (_detailsBuffer is not null)
            {
                _currentEntry.Details = _detailsBuffer.ToString();
            }

            if (_rawBuffer is not null)
            {
                _currentEntry.RawText = _rawBuffer.ToString();
            }

            var completed = _currentEntry;
            _currentEntry = null;
            _detailsBuffer = null;
            _rawBuffer = null;
            return completed;
        }
    }
}
