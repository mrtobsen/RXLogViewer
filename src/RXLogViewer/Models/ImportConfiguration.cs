using System.Text.Json.Serialization;

namespace RXLogViewer.Models;

public sealed class ImportConfiguration
{
    public string FilePath { get; set; } = string.Empty;
    public LogPatternPreset Preset { get; set; } = LogPatternPreset.All[0];
    public string CustomPattern { get; set; } = string.Empty;
    public string EncodingName { get; set; } = "Auto (UTF-8)";
    public bool SkipEmptyLines { get; set; } = true;
    public string? ProfileName { get; set; }

    public string EffectivePatternSummary
    {
        get
        {
            var baseText = Preset.RequiresCustomPattern
                ? $"{Preset.DisplayName}: {CustomPattern}"
                : Preset.DisplayName;

            return string.IsNullOrWhiteSpace(ProfileName)
                ? baseText
                : $"{ProfileName} ({Preset.DisplayName})";
        }
    }
}

public sealed class SavedImportProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Standard NLog";
    public string PresetId { get; set; } = "standard-nlog";
    public string CustomPattern { get; set; } = string.Empty;
    public string EncodingName { get; set; } = "Auto (UTF-8)";
    public bool SkipEmptyLines { get; set; } = true;
    public bool IsDefault { get; set; }

    [JsonIgnore]
    public string DisplayName => IsDefault ? $"★ {Name} (Standard)" : Name;

    [JsonIgnore]
    public string PresetShortDescription => LogPatternPreset.FindById(PresetId).DisplayName;

    public SavedImportProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        PresetId = PresetId,
        CustomPattern = CustomPattern,
        EncodingName = EncodingName,
        SkipEmptyLines = SkipEmptyLines,
        IsDefault = IsDefault
    };

    public ImportConfiguration ToImportConfiguration(string filePath)
    {
        var preset = LogPatternPreset.FindById(PresetId);
        return new ImportConfiguration
        {
            FilePath = filePath,
            Preset = preset,
            CustomPattern = string.IsNullOrWhiteSpace(CustomPattern) && preset.RequiresCustomPattern
                ? preset.DefaultPattern
                : CustomPattern,
            EncodingName = string.IsNullOrWhiteSpace(EncodingName) ? "Auto (UTF-8)" : EncodingName,
            SkipEmptyLines = SkipEmptyLines,
            ProfileName = Name
        };
    }

    public static List<SavedImportProfile> CreateInitialDefaults() => new()
    {
        new SavedImportProfile
        {
            Name = "Standard NLog",
            PresetId = "standard-nlog",
            CustomPattern = string.Empty,
            EncodingName = "Auto (UTF-8)",
            SkipEmptyLines = true,
            IsDefault = true
        },
        new SavedImportProfile
        {
            Name = "JSON-Zeilen (NDJSON)",
            PresetId = "json-lines",
            CustomPattern = string.Empty,
            EncodingName = "Auto (UTF-8)",
            SkipEmptyLines = true,
            IsDefault = false
        }
    };
}

public sealed record ImportProgress(
    long BytesRead,
    long TotalBytes,
    int LinesRead,
    int EntriesParsed)
{
    public double Percentage => TotalBytes > 0 ? Math.Min(100.0, BytesRead * 100.0 / TotalBytes) : 0.0;
}

public sealed class UserSettings
{
    public string LastPresetId { get; set; } = "standard-nlog";
    public string LastCustomNLogLayout { get; set; } = "${longdate} [${level:uppercase=true}] ${logger} - ${message}";
    public string LastCustomRegex { get; set; } = @"^(?<timestamp>\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2}(?:[.,]\d+)?)\s*\|(?<level>\w+)\|(?<logger>[^|]+)\|(?<message>.*)$";
    public string LastEncodingName { get; set; } = "Auto (UTF-8)";
    public string? LastDirectory { get; set; }
    public bool IsDarkMode { get; set; }
    public bool AlwaysShowImportDialog { get; set; }
    public List<SavedImportProfile> SavedImportProfiles { get; set; } = new();
    public List<HighlightRule> HighlightRules { get; set; } = new();

    public void EnsureDefaultProfiles()
    {
        if (SavedImportProfiles is null || SavedImportProfiles.Count == 0)
        {
            SavedImportProfiles = SavedImportProfile.CreateInitialDefaults();
        }

        if (!SavedImportProfiles.Any(p => p.IsDefault))
        {
            SavedImportProfiles[0].IsDefault = true;
        }
    }

    public SavedImportProfile GetDefaultProfile()
    {
        EnsureDefaultProfiles();
        return SavedImportProfiles.FirstOrDefault(p => p.IsDefault) ?? SavedImportProfiles[0];
    }
}
