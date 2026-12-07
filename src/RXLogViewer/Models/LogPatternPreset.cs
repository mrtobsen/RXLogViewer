namespace RXLogViewer.Models;

public enum LogPatternKind
{
    StandardNLog = 0,
    DelimiterPipe = 1,
    DelimiterSemicolon = 2,
    DelimiterTab = 3,
    JsonLines = 4,
    CustomNLogLayout = 5,
    CustomRegex = 6
}

public sealed record LogPatternPreset(
    string Id,
    string DisplayName,
    string Description,
    LogPatternKind Kind,
    string DefaultPattern,
    bool RequiresCustomPattern,
    string ExampleHint)
{
    public static IReadOnlyList<LogPatternPreset> All { get; } = new[]
    {
        new LogPatternPreset(
            Id: "standard-nlog",
            DisplayName: "Standard NLog (${longdate}|${level}|${logger}|${message})",
            Description: "Klassisches NLog-Standardlayout mit Pipe-Trennzeichen und optionaler Exception-Spalte.",
            Kind: LogPatternKind.StandardNLog,
            DefaultPattern: "${longdate}|${level}|${logger}|${message}${onexception:|${exception:format=tostring}}",
            RequiresCustomPattern: false,
            ExampleHint: "2026-04-12 08:00:01.1042|INFO|RX.Server.Bootstrap|Startup Server"),

        new LogPatternPreset(
            Id: "pipe",
            DisplayName: "Pipe-getrennt (|)",
            Description: "Flexibles Pipe-Format: Zeitstempel | Level | Logger | Nachricht [| Systemmeldung].",
            Kind: LogPatternKind.DelimiterPipe,
            DefaultPattern: "|",
            RequiresCustomPattern: false,
            ExampleHint: "Zeitstempel|Level|Logger|Nachricht|Details"),

        new LogPatternPreset(
            Id: "semicolon",
            DisplayName: "Semikolon-getrennt (;)",
            Description: "CSV/Semikolon-Format: Zeitstempel ; Level ; Logger ; Nachricht [; Systemmeldung].",
            Kind: LogPatternKind.DelimiterSemicolon,
            DefaultPattern: ";",
            RequiresCustomPattern: false,
            ExampleHint: "2026-04-12 08:00:01;INFO;MyApp.Service;Nachricht"),

        new LogPatternPreset(
            Id: "tab",
            DisplayName: "Tabulator-getrennt (\\t)",
            Description: "Tab-separiertes Format: Zeitstempel <TAB> Level <TAB> Logger <TAB> Nachricht [<TAB> Systemmeldung].",
            Kind: LogPatternKind.DelimiterTab,
            DefaultPattern: "\t",
            RequiresCustomPattern: false,
            ExampleHint: "2026-04-12 08:00:01\tINFO\tMyApp.Service\tNachricht"),

        new LogPatternPreset(
            Id: "json-lines",
            DisplayName: "JSON-Zeilen (NDJSON)",
            Description: "Ein JSON-Objekt pro Zeile (NLog JsonLayout mit time/timestamp, level, logger, message, exception).",
            Kind: LogPatternKind.JsonLines,
            DefaultPattern: "JSON",
            RequiresCustomPattern: false,
            ExampleHint: "{\"time\":\"2026-04-12 09:00:00\",\"level\":\"INFO\",\"logger\":\"App\",\"message\":\"Hallo\"}"),

        new LogPatternPreset(
            Id: "custom-nlog-layout",
            DisplayName: "Benutzerdefiniertes NLog-Layout",
            Description: "Eigenes NLog-Layout mit Platzhaltern wie ${longdate}, ${level}, ${logger}, ${message}, ${exception}.",
            Kind: LogPatternKind.CustomNLogLayout,
            DefaultPattern: "${longdate} [${level:uppercase=true}] ${logger} - ${message}",
            RequiresCustomPattern: true,
            ExampleHint: "${longdate}|${level:uppercase=true}|${logger}|${message}|${exception:format=tostring}"),

        new LogPatternPreset(
            Id: "custom-regex",
            DisplayName: "Benutzerdefiniertes Regex",
            Description: "Eigener regulärer Ausdruck mit benannten Gruppen: (?<timestamp>...), (?<level>...), (?<logger>...), (?<message>...), (?<exception>...).",
            Kind: LogPatternKind.CustomRegex,
            DefaultPattern: @"^(?<timestamp>\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2}(?:[.,]\d+)?)\s*\|(?<level>\w+)\|(?<logger>[^|]+)\|(?<message>.*)$",
            RequiresCustomPattern: true,
            ExampleHint: @"^(?<timestamp>\S+\s+\S+)\s+\[(?<level>\w+)\]\s+(?<logger>\S+)\s+-\s+(?<message>.*)$")
    };

    public static LogPatternPreset FindById(string? id)
        => All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}
