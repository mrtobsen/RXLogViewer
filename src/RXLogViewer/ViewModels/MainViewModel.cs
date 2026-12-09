using System.Collections.ObjectModel;
using System.IO;
using RXLogViewer.Models;
using RXLogViewer.Services;

namespace RXLogViewer.ViewModels;

/// <summary>
/// Application shell ViewModel managing multiple open log document tabs,
/// global highlight rules, saved import configurations (with Default profile),
/// Light/Dark theme persistence, and Drag & Drop multi-file opening.
/// </summary>
public sealed class MainViewModel : ViewModelBase
{
    private readonly LogFileService _fileService;
    private readonly SettingsService _settingsService;
    private readonly IDialogService _dialogService;
    private readonly UserSettings _settings;

    private LogDocumentViewModel? _activeDocument;
    private SavedImportProfile? _selectedDefaultProfile;
    private bool _isDarkMode;
    private bool _alwaysShowImportDialog;
    private string _globalStatusMessage = "Bereit. Ziehen Sie eine oder mehrere NLog-Dateien in den Editor oder öffnen Sie sie über „Datei öffnen“.";

    public MainViewModel(LogFileService fileService, SettingsService settingsService, IDialogService dialogService)
    {
        _fileService = fileService;
        _settingsService = settingsService;
        _dialogService = dialogService;

        _settings = _settingsService.Load();
        _settings.EnsureDefaultProfiles();

        HighlightRules = _settings.HighlightRules ?? new List<HighlightRule>();
        _isDarkMode = _settings.IsDarkMode;
        _alwaysShowImportDialog = _settings.AlwaysShowImportDialog;
        ThemeService.ApplyTheme(_isDarkMode);

        SyncSavedProfilesFromSettings();

        OpenFileCommand = new AsyncRelayCommand(() => OpenFilesViaDialogAsync(forceImportDialog: false));
        OpenFileWithImportDialogCommand = new AsyncRelayCommand(() => OpenFilesViaDialogAsync(forceImportDialog: true));
        OpenSampleLogCommand = new AsyncRelayCommand(OpenSampleLogAsync);

        ReopenImportDialogCommand = new AsyncRelayCommand(
            p => ReopenImportDialogForTabAsync(p as LogDocumentViewModel ?? ActiveDocument),
            p =>
            {
                var doc = p as LogDocumentViewModel ?? ActiveDocument;
                return doc is not null && !string.IsNullOrWhiteSpace(doc.FilePath) && File.Exists(doc.FilePath);
            });

        CloseTabCommand = new RelayCommand(p => CloseTab(p as LogDocumentViewModel ?? ActiveDocument), p => (p as LogDocumentViewModel ?? ActiveDocument) is not null);
        CloseOtherTabsCommand = new RelayCommand(p => CloseOtherTabs(p as LogDocumentViewModel ?? ActiveDocument), _ => Documents.Count > 1);
        CloseAllTabsCommand = new RelayCommand(CloseAllTabs, () => Documents.Count > 0);
        NextTabCommand = new RelayCommand(() => SwitchTab(delta: +1), () => Documents.Count > 1);
        PreviousTabCommand = new RelayCommand(() => SwitchTab(delta: -1), () => Documents.Count > 1);
        CopyTabPathCommand = new RelayCommand(CopyTabPath, p => !string.IsNullOrWhiteSpace((p as LogDocumentViewModel ?? ActiveDocument)?.FilePath));

        ManageHighlightRulesCommand = new RelayCommand(() => OpenHighlightRulesDialog(null));
        ToggleThemeCommand = new RelayCommand(() => IsDarkMode = !IsDarkMode);
        SelectDefaultProfileCommand = new RelayCommand(p =>
        {
            if (p is SavedImportProfile profile)
            {
                SelectedDefaultProfile = profile;
            }
        });
    }

    public event Action<LogEntry>? ScrollToEntryRequested;
    public event Action? VisualRefreshRequested;
    public event Action<LogDocumentViewModel?>? ActiveDocumentChanged;

    public ObservableCollection<LogDocumentViewModel> Documents { get; } = new();
    public ObservableCollection<SavedImportProfile> SavedImportProfiles { get; } = new();
    public List<HighlightRule> HighlightRules { get; private set; }
    public IReadOnlyList<HighlightColorSwatch> QuickHighlightSwatches => HighlightColorPalette.Swatches;

    public AsyncRelayCommand OpenFileCommand { get; }
    public AsyncRelayCommand OpenFileWithImportDialogCommand { get; }
    public AsyncRelayCommand OpenSampleLogCommand { get; }
    public AsyncRelayCommand ReopenImportDialogCommand { get; }

    public RelayCommand CloseTabCommand { get; }
    public RelayCommand CloseOtherTabsCommand { get; }
    public RelayCommand CloseAllTabsCommand { get; }
    public RelayCommand NextTabCommand { get; }
    public RelayCommand PreviousTabCommand { get; }
    public RelayCommand CopyTabPathCommand { get; }

    public RelayCommand ManageHighlightRulesCommand { get; }
    public RelayCommand ToggleThemeCommand { get; }
    public RelayCommand SelectDefaultProfileCommand { get; }

    public LogDocumentViewModel? ActiveDocument
    {
        get => _activeDocument;
        set
        {
            if (ReferenceEquals(_activeDocument, value))
            {
                return;
            }

            if (_activeDocument is not null)
            {
                _activeDocument.ScrollToEntryRequested -= ForwardScrollToEntry;
            }

            _activeDocument = value;

            if (_activeDocument is not null)
            {
                _activeDocument.ScrollToEntryRequested += ForwardScrollToEntry;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(HasOpenDocuments));
            OnPropertyChanged(nameof(WindowTitle));
            RaiseTabCommandsCanExecute();
            ActiveDocumentChanged?.Invoke(_activeDocument);
        }
    }

    public bool HasOpenDocuments => Documents.Count > 0;

    public string WindowTitle
    {
        get
        {
            if (ActiveDocument is null)
            {
                return "RX Log Viewer";
            }

            return Documents.Count > 1
                ? $"RX Log Viewer — {ActiveDocument.TabTitle} ({Documents.Count} Tabs)"
                : $"RX Log Viewer — {ActiveDocument.TabTitle}";
        }
    }

    public string GlobalStatusMessage
    {
        get => _globalStatusMessage;
        set => SetProperty(ref _globalStatusMessage, value);
    }

    public bool IsDarkMode
    {
        get => _isDarkMode;
        set
        {
            if (SetProperty(ref _isDarkMode, value))
            {
                _settings.IsDarkMode = value;
                _settingsService.Save(_settings);
                ThemeService.ApplyTheme(value);
                OnPropertyChanged(nameof(ThemeDisplayLabel));
                VisualRefreshRequested?.Invoke();
                SetStatusMessage(value ? "Dark Mode aktiviert." : "Light Mode aktiviert.");
            }
        }
    }

    public string ThemeDisplayLabel => IsDarkMode ? "🌙 Dark Mode" : "☀️ Light Mode";

    public bool AlwaysShowImportDialog
    {
        get => _alwaysShowImportDialog;
        set
        {
            if (SetProperty(ref _alwaysShowImportDialog, value))
            {
                _settings.AlwaysShowImportDialog = value;
                _settingsService.Save(_settings);
                SetStatusMessage(value
                    ? "Import-Dialog wird künftig vor jedem Öffnen angezeigt."
                    : $"Dateien werden direkt mit dem Standard-Profil „{DefaultProfileName}“ geöffnet.");
            }
        }
    }

    public SavedImportProfile? SelectedDefaultProfile
    {
        get => _selectedDefaultProfile;
        set
        {
            if (value is null || ReferenceEquals(_selectedDefaultProfile, value))
            {
                return;
            }

            foreach (var p in _settings.SavedImportProfiles)
            {
                p.IsDefault = p.Id == value.Id;
            }

            _settings.LastPresetId = value.PresetId;
            _settings.LastEncodingName = value.EncodingName;
            _settingsService.Save(_settings);

            SyncSavedProfilesFromSettings();
            SetStatusMessage($"Standard-Import-Konfiguration geändert: „{value.Name}“.");
        }
    }

    public string DefaultProfileName => _settings.GetDefaultProfile().Name;

    public int ActiveHighlightRuleCount => HighlightRules.Count(r => r.IsEnabled && !string.IsNullOrWhiteSpace(r.Pattern));

    public string HighlightRulesButtonLabel => ActiveHighlightRuleCount > 0
        ? $"Markierungen ({ActiveHighlightRuleCount})"
        : "Markierungen";

    public async Task OpenFilesViaDialogAsync(bool forceImportDialog)
    {
        var paths = _dialogService.ShowOpenFilesDialog(_settings.LastDirectory);
        if (paths.Count == 0)
        {
            return;
        }

        await OpenFilesAsync(paths, forceImportDialog);
    }

    public async Task OpenSampleLogAsync()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "samples", "sample-standard-nlog.log"),
            Path.Combine(Environment.CurrentDirectory, "samples", "sample-standard-nlog.log")
        };

        var samplePath = candidates.FirstOrDefault(File.Exists);
        if (samplePath is null)
        {
            _dialogService.ShowError("Beispiel-Log nicht gefunden", "Die Beispiel-Logdatei konnte im Ausgabeverzeichnis nicht gefunden werden.");
            return;
        }

        await OpenFilesAsync(new[] { samplePath }, forceImportDialog: false);
    }

    public Task HandleFilesDropAsync(IEnumerable<string> filePaths)
    {
        var validFiles = filePaths
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return validFiles.Count == 0
            ? Task.CompletedTask
            : OpenFilesAsync(validFiles, forceImportDialog: false);
    }

    public async Task OpenFilesAsync(IEnumerable<string> filePaths, bool forceImportDialog)
    {
        var loadTasks = new List<Task>();

        foreach (var filePath in filePaths)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                continue;
            }

            // If this file is already open in a tab (and user did not explicitly request re-import dialog), switch to it
            var existing = Documents.FirstOrDefault(d => string.Equals(d.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
            if (existing is not null && !forceImportDialog)
            {
                ActiveDocument = existing;
                existing.TransientStatusMessage = $"Datei „{existing.TabTitle}“ ist bereits in diesem Tab geöffnet.";
                continue;
            }

            ImportConfiguration? config;
            if (forceImportDialog || AlwaysShowImportDialog)
            {
                config = _dialogService.ShowImportDialog(filePath, _settings);
                SyncSavedProfilesFromSettings();
                if (config is null)
                {
                    continue;
                }

                PersistSettingsAfterImportDialog(config, filePath);
            }
            else
            {
                config = BuildDirectImportConfiguration(filePath);
                _settings.LastDirectory = Path.GetDirectoryName(filePath);
                _settingsService.Save(_settings);
            }

            var targetDoc = existing ?? CreateAndAddDocument(filePath);
            ActiveDocument = targetDoc;
            loadTasks.Add(targetDoc.LoadFileAsync(config, HighlightRules));
        }

        if (loadTasks.Count > 0)
        {
            await Task.WhenAll(loadTasks);
        }
    }

    public async Task ReopenImportDialogForTabAsync(LogDocumentViewModel? doc)
    {
        if (doc is null || string.IsNullOrWhiteSpace(doc.FilePath) || !File.Exists(doc.FilePath))
        {
            return;
        }

        var config = _dialogService.ShowImportDialog(doc.FilePath, _settings);
        SyncSavedProfilesFromSettings();
        if (config is null)
        {
            return;
        }

        PersistSettingsAfterImportDialog(config, doc.FilePath);
        ActiveDocument = doc;
        await doc.LoadFileAsync(config, HighlightRules);
    }

    public async Task<LogDocumentViewModel> OpenDirectEntriesTabAsync(
        IEnumerable<LogEntry> entries,
        string? filePath = null,
        string? patternDisplay = null)
    {
        var doc = CreateAndAddDocument(filePath ?? string.Empty);
        ActiveDocument = doc;
        await doc.LoadEntriesDirectlyAsync(entries, HighlightRules, filePath, patternDisplay);
        return doc;
    }

    public void CloseTab(LogDocumentViewModel? doc)
    {
        if (doc is null) return;
        var idx = Documents.IndexOf(doc);
        if (idx < 0) return;

        doc.CancelLoad();
        Documents.RemoveAt(idx);

        if (ReferenceEquals(ActiveDocument, doc))
        {
            ActiveDocument = Documents.Count == 0
                ? null
                : Documents[Math.Min(idx, Documents.Count - 1)];
        }

        OnPropertyChanged(nameof(HasOpenDocuments));
        OnPropertyChanged(nameof(WindowTitle));
        RaiseTabCommandsCanExecute();
    }

    public void CloseOtherTabs(LogDocumentViewModel? keepDoc)
    {
        if (keepDoc is null || !Documents.Contains(keepDoc)) return;

        foreach (var doc in Documents.Where(d => !ReferenceEquals(d, keepDoc)).ToList())
        {
            doc.CancelLoad();
            Documents.Remove(doc);
        }

        ActiveDocument = keepDoc;
        OnPropertyChanged(nameof(HasOpenDocuments));
        OnPropertyChanged(nameof(WindowTitle));
        RaiseTabCommandsCanExecute();
    }

    public void CloseAllTabs()
    {
        foreach (var doc in Documents.ToList())
        {
            doc.CancelLoad();
        }

        Documents.Clear();
        ActiveDocument = null;
        OnPropertyChanged(nameof(HasOpenDocuments));
        OnPropertyChanged(nameof(WindowTitle));
        RaiseTabCommandsCanExecute();
        GlobalStatusMessage = "Alle Tabs wurden geschlossen.";
    }

    public void SwitchTab(int delta)
    {
        if (Documents.Count < 2) return;
        var currentIdx = ActiveDocument is not null ? Documents.IndexOf(ActiveDocument) : 0;
        var nextIdx = (currentIdx + delta + Documents.Count) % Documents.Count;
        ActiveDocument = Documents[nextIdx];
    }

    public void OpenHighlightRulesDialog(HighlightRule? initialDraft)
    {
        var updatedRules = _dialogService.ShowHighlightRulesDialog(HighlightRules, initialDraft);
        if (updatedRules is null) return;

        HighlightRules = updatedRules;
        _settings.HighlightRules = HighlightRules;
        _settingsService.Save(_settings);

        OnPropertyChanged(nameof(ActiveHighlightRuleCount));
        OnPropertyChanged(nameof(HighlightRulesButtonLabel));
        _ = ReapplyHighlightRulesAcrossAllTabsAsync();
    }

    public async Task AddQuickHighlightRuleAsync(
        HighlightTargetField field,
        string value,
        HighlightColorSwatch swatch,
        HighlightMatchMode matchMode = HighlightMatchMode.Contains)
    {
        if (string.IsNullOrWhiteSpace(value)) return;

        var trimmed = value.Trim();
        var rule = new HighlightRule
        {
            Name = $"{HighlightRule.GetFieldDisplayName(field)}: {Truncate(trimmed, 30)}",
            TargetField = field,
            MatchMode = matchMode,
            Pattern = trimmed,
            CaseSensitive = false,
            BackgroundHex = swatch.BackgroundHex,
            ForegroundHex = swatch.ForegroundHex,
            IsEnabled = true
        };

        HighlightRules.Insert(0, rule);
        _settings.HighlightRules = HighlightRules;
        _settingsService.Save(_settings);

        OnPropertyChanged(nameof(ActiveHighlightRuleCount));
        OnPropertyChanged(nameof(HighlightRulesButtonLabel));

        var matchedCount = await ReapplyHighlightRulesAcrossAllTabsAsync(rule);
        SetStatusMessage($"Markierungsregel aktiv ({swatch.Name}): „{Truncate(trimmed, 40)}“ — {matchedCount} Zeilen markiert.");
    }

    public async Task<int> ReapplyHighlightRulesAcrossAllTabsAsync(HighlightRule? countSpecificRule = null)
    {
        var totalMatched = 0;
        foreach (var doc in Documents.ToList())
        {
            totalMatched += await doc.ApplyHighlightRulesAsync(HighlightRules, countSpecificRule);
        }

        VisualRefreshRequested?.Invoke();
        return totalMatched;
    }

    public ImportConfiguration BuildDirectImportConfiguration(string filePath)
    {
        var defaultProfile = _settings.GetDefaultProfile();

        // Convenience: if a .jsonl file is dropped and default is standard-nlog, use a saved JSON profile if available
        if (Path.GetExtension(filePath).Equals(".jsonl", StringComparison.OrdinalIgnoreCase) &&
            defaultProfile.PresetId.Equals("standard-nlog", StringComparison.OrdinalIgnoreCase))
        {
            var jsonProfile = _settings.SavedImportProfiles.FirstOrDefault(p =>
                p.PresetId.Equals("json-lines", StringComparison.OrdinalIgnoreCase));
            if (jsonProfile is not null)
            {
                return jsonProfile.ToImportConfiguration(filePath);
            }
        }

        return defaultProfile.ToImportConfiguration(filePath);
    }

    public void SaveImportProfile(SavedImportProfile profile, bool makeDefault)
    {
        _settings.EnsureDefaultProfiles();
        var existing = _settings.SavedImportProfiles.FirstOrDefault(p => p.Id == profile.Id);
        if (existing is not null)
        {
            existing.Name = profile.Name;
            existing.PresetId = profile.PresetId;
            existing.CustomPattern = profile.CustomPattern;
            existing.EncodingName = profile.EncodingName;
            existing.SkipEmptyLines = profile.SkipEmptyLines;
        }
        else
        {
            _settings.SavedImportProfiles.Add(profile.Clone());
        }

        if (makeDefault)
        {
            foreach (var p in _settings.SavedImportProfiles)
            {
                p.IsDefault = p.Id == profile.Id;
            }
        }

        _settingsService.Save(_settings);
        SyncSavedProfilesFromSettings();
    }

    private LogDocumentViewModel CreateAndAddDocument(string filePath)
    {
        var doc = new LogDocumentViewModel(_fileService, _dialogService, filePath);
        Documents.Add(doc);
        OnPropertyChanged(nameof(HasOpenDocuments));
        OnPropertyChanged(nameof(WindowTitle));
        RaiseTabCommandsCanExecute();
        return doc;
    }

    private void PersistSettingsAfterImportDialog(ImportConfiguration config, string filePath)
    {
        _settings.LastPresetId = config.Preset.Id;
        _settings.LastEncodingName = config.EncodingName;
        _settings.LastDirectory = Path.GetDirectoryName(filePath);
        if (config.Preset.Kind == LogPatternKind.CustomNLogLayout)
        {
            _settings.LastCustomNLogLayout = config.CustomPattern;
        }
        else if (config.Preset.Kind == LogPatternKind.CustomRegex)
        {
            _settings.LastCustomRegex = config.CustomPattern;
        }

        _settingsService.Save(_settings);
        SyncSavedProfilesFromSettings();
    }

    private void SyncSavedProfilesFromSettings()
    {
        _settings.EnsureDefaultProfiles();
        SavedImportProfiles.Clear();
        foreach (var p in _settings.SavedImportProfiles)
        {
            SavedImportProfiles.Add(p);
        }

        _selectedDefaultProfile = _settings.GetDefaultProfile();
        OnPropertyChanged(nameof(SelectedDefaultProfile));
        OnPropertyChanged(nameof(DefaultProfileName));
    }

    private void CopyTabPath(object? parameter)
    {
        var doc = parameter as LogDocumentViewModel ?? ActiveDocument;
        if (doc is null || string.IsNullOrWhiteSpace(doc.FilePath)) return;

        _dialogService.CopyToClipboard(doc.FilePath);
        SetStatusMessage($"Dateipfad kopiert: {doc.FilePath}");
    }

    private void ForwardScrollToEntry(LogEntry entry)
        => ScrollToEntryRequested?.Invoke(entry);

    private void SetStatusMessage(string message)
    {
        GlobalStatusMessage = message;
        if (ActiveDocument is not null)
        {
            ActiveDocument.TransientStatusMessage = message;
        }
    }

    private void RaiseTabCommandsCanExecute()
    {
        ReopenImportDialogCommand.RaiseCanExecuteChanged();
        CloseTabCommand.RaiseCanExecuteChanged();
        CloseOtherTabsCommand.RaiseCanExecuteChanged();
        CloseAllTabsCommand.RaiseCanExecuteChanged();
        NextTabCommand.RaiseCanExecuteChanged();
        PreviousTabCommand.RaiseCanExecuteChanged();
        CopyTabPathCommand.RaiseCanExecuteChanged();
    }

    private static string Truncate(string value, int maxLen)
        => value.Length <= maxLen ? value : value[..(maxLen - 1)] + "…";
}
