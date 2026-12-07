namespace RXLogViewer.Models;

public enum HighlightTargetField
{
    Any = 0,
    Timestamp = 1,
    Level = 2,
    Logger = 3,
    Message = 4,
    SystemMessage = 5
}

public enum HighlightMatchMode
{
    Contains = 0,
    Equals = 1,
    StartsWith = 2,
    Regex = 3
}

public sealed record HighlightColorSwatch(string Name, string BackgroundHex, string ForegroundHex);

public static class HighlightColorPalette
{
    public static IReadOnlyList<HighlightColorSwatch> Swatches { get; } = new[]
    {
        new HighlightColorSwatch("Rot", "#FECACA", "#7F1D1D"),
        new HighlightColorSwatch("Orange", "#FED7AA", "#7C2D12"),
        new HighlightColorSwatch("Gelb", "#FEF08A", "#713F12"),
        new HighlightColorSwatch("Grün", "#BBF7D0", "#14532D"),
        new HighlightColorSwatch("Türkis", "#A5F3FC", "#164E63"),
        new HighlightColorSwatch("Blau", "#BFDBFE", "#1E3A8A"),
        new HighlightColorSwatch("Lila", "#E9D5FF", "#581C87"),
        new HighlightColorSwatch("Pink", "#FBCFE8", "#831843"),
        new HighlightColorSwatch("Grau", "#E2E8F0", "#1E293B")
    };
}

public sealed class HighlightRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public bool IsEnabled { get; set; } = true;
    public string Name { get; set; } = string.Empty;
    public HighlightTargetField TargetField { get; set; } = HighlightTargetField.Any;
    public HighlightMatchMode MatchMode { get; set; } = HighlightMatchMode.Contains;
    public string Pattern { get; set; } = string.Empty;
    public bool CaseSensitive { get; set; }
    public string BackgroundHex { get; set; } = "#FECACA";
    public string ForegroundHex { get; set; } = "#7F1D1D";

    public HighlightRule Clone() => new()
    {
        Id = Id,
        IsEnabled = IsEnabled,
        Name = Name,
        TargetField = TargetField,
        MatchMode = MatchMode,
        Pattern = Pattern,
        CaseSensitive = CaseSensitive,
        BackgroundHex = BackgroundHex,
        ForegroundHex = ForegroundHex
    };

    public static string GetFieldDisplayName(HighlightTargetField field) => field switch
    {
        HighlightTargetField.Any => "Alle Felder",
        HighlightTargetField.Timestamp => "Zeitstempel",
        HighlightTargetField.Level => "Level / Status",
        HighlightTargetField.Logger => "Logger / Quelle",
        HighlightTargetField.Message => "Nachricht",
        HighlightTargetField.SystemMessage => "Systemmeldung",
        _ => field.ToString()
    };

    public static string GetMatchModeDisplayName(HighlightMatchMode mode) => mode switch
    {
        HighlightMatchMode.Contains => "Enthält",
        HighlightMatchMode.Equals => "Ist gleich",
        HighlightMatchMode.StartsWith => "Beginnt mit",
        HighlightMatchMode.Regex => "Regex",
        _ => mode.ToString()
    };
}
