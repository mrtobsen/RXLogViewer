using System.Collections.ObjectModel;
using System.IO;
using RXLogViewer.Models;
using RXLogViewer.Services;

namespace RXLogViewer.ViewModels;

public sealed class ImportDialogViewModel : ViewModelBase
{
    private readonly LogFileService _fileService;
    private readonly UserSettings _settings;
    private readonly Action? _onSettingsChanged;
    private IReadOnlyList<string> _sampleLines = Array.Empty<string>();
    private List<LogEntry> _parsedPreviewEntries = new();

    private SavedImportProfile? _selectedSavedProfile;
    private string _profileNameInput = string.Empty;
    private bool _setAsDefaultOnImport;
    private string _profileFeedbackMessage = string.Empty;
    private bool _suppressProfileSync;

    private LogPatternPreset _selectedPreset;
    private string _customPattern = string.Empty;
    private string _selectedEncoding;
    private bool _skipEmptyLines = true;
    private bool _isLoadingSample;
    private long _fileSizeBytes;
    private int _currentPreviewIndex;
    private string _statusMessage = string.Empty;
    private bool _hasValidationError;
    private string _validationError = string.Empty;
    private string _generatedRegexPreview = string.Empty;
    private string _currentRawEntryText = string.Empty;
    private string _rawSampleSnippet = string.Empty;

    public ImportDialogViewModel(
        string filePath,
        UserSettings settings,
        LogFileService fileService,
        Action? onSettingsChanged = null)
    {
        FilePath = filePath;
        FileName = Path.GetFileName(filePath);
        _settings = settings;
        _settings.EnsureDefaultProfiles();
        _fileService = fileService;
        _onSettingsChanged = onSettingsChanged;

        Presets = LogPatternPreset.All;
        Encodings = LogFileService.AvailableEncodings;

        foreach (var profile in _settings.SavedImportProfiles)
        {
            SavedProfiles.Add(profile.Clone());
        }

        var initialProfile = SavedProfiles.FirstOrDefault(p => p.IsDefault) ?? SavedProfiles[0];
        _selectedSavedProfile = initialProfile;
        _profileNameInput = initialProfile.Name;
        _selectedPreset = LogPatternPreset.FindById(initialProfile.PresetId);
        _selectedEncoding = Encodings.Contains(initialProfile.EncodingName) ? initialProfile.EncodingName : Encodings[0];
        _skipEmptyLines = initialProfile.SkipEmptyLines;
        _customPattern = string.IsNullOrWhiteSpace(initialProfile.CustomPattern)
            ? GetSavedCustomPatternForPreset(_selectedPreset)
            : initialProfile.CustomPattern;

        SaveProfileCommand = new RelayCommand(SaveCurrentProfile, () => !string.IsNullOrWhiteSpace(ProfileNameInput) && !HasValidationError);
        SetSelectedProfileAsDefaultCommand = new RelayCommand(
            SetSelectedProfileAsDefault,
            () => !HasValidationError && (!string.IsNullOrWhiteSpace(ProfileNameInput) || SelectedSavedProfile is not null));
        DeleteProfileCommand = new RelayCommand(DeleteSelectedProfile, () => SelectedSavedProfile is not null && SavedProfiles.Count > 1);

        PreviousPreviewEntryCommand = new RelayCommand(
            () => CurrentPreviewIndex = Math.Max(0, CurrentPreviewIndex - 1),
            () => CurrentPreviewIndex > 0);

        NextPreviewEntryCommand = new RelayCommand(
            () => CurrentPreviewIndex = Math.Min(_parsedPreviewEntries.Count - 1, CurrentPreviewIndex + 1),
            () => CurrentPreviewIndex < _parsedPreviewEntries.Count - 1);

        ConfirmImportCommand = new RelayCommand(
            () => RequestClose?.Invoke(true),
            () => !HasValidationError && !IsLoadingSample);

        CancelCommand = new RelayCommand(() => RequestClose?.Invoke(false));
    }

    public event Action<bool>? RequestClose;

    public string FilePath { get; }
    public string FileName { get; }
    public IReadOnlyList<LogPatternPreset> Presets { get; }
    public IReadOnlyList<string> Encodings { get; }
    public ObservableCollection<SavedImportProfile> SavedProfiles { get; } = new();
    public ObservableCollection<PreviewFieldViewModel> FirstEntryFields { get; } = new();
    public ObservableCollection<LogEntry> PreviewTableEntries { get; } = new();

    public RelayCommand SaveProfileCommand { get; }
    public RelayCommand SetSelectedProfileAsDefaultCommand { get; }
    public RelayCommand DeleteProfileCommand { get; }
    public RelayCommand PreviousPreviewEntryCommand { get; }
    public RelayCommand NextPreviewEntryCommand { get; }
    public RelayCommand ConfirmImportCommand { get; }
    public RelayCommand CancelCommand { get; }

    public string FileSizeDisplay => FormatFileSize(_fileSizeBytes);

    public SavedImportProfile? SelectedSavedProfile
    {
        get => _selectedSavedProfile;
        set
        {
            if (SetProperty(ref _selectedSavedProfile, value))
            {
                SetSelectedProfileAsDefaultCommand.RaiseCanExecuteChanged();
                DeleteProfileCommand.RaiseCanExecuteChanged();

                if (!_suppressProfileSync && value is not null)
                {
                    ApplyProfileToEditor(value);
                }
            }
        }
    }

    public string ProfileNameInput
    {
        get => _profileNameInput;
        set
        {
            if (SetProperty(ref _profileNameInput, value))
            {
                SaveProfileCommand.RaiseCanExecuteChanged();
                SetSelectedProfileAsDefaultCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool SetAsDefaultOnImport
    {
        get => _setAsDefaultOnImport;
        set => SetProperty(ref _setAsDefaultOnImport, value);
    }

    public string ProfileFeedbackMessage
    {
        get => _profileFeedbackMessage;
        private set => SetProperty(ref _profileFeedbackMessage, value);
    }

    public LogPatternPreset SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            if (SetProperty(ref _selectedPreset, value))
            {
                if (!_suppressProfileSync)
                {
                    CustomPattern = GetSavedCustomPatternForPreset(value);
                }
                OnPropertyChanged(nameof(IsCustomPatternEnabled));
                OnPropertyChanged(nameof(CustomPatternLabel));
                RefreshPreview();
            }
        }
    }

    public bool IsCustomPatternEnabled => SelectedPreset.RequiresCustomPattern;

    public string CustomPatternLabel => SelectedPreset.Kind == LogPatternKind.CustomNLogLayout
        ? "NLog-Layout-String:"
        : "Benutzerdefiniertes Regex:";

    public string CustomPattern
    {
        get => _customPattern;
        set
        {
            if (SetProperty(ref _customPattern, value))
            {
                RefreshPreview();
            }
        }
    }

    public string SelectedEncoding
    {
        get => _selectedEncoding;
        set
        {
            if (SetProperty(ref _selectedEncoding, value))
            {
                _ = LoadSampleAsync();
            }
        }
    }

    public bool SkipEmptyLines
    {
        get => _skipEmptyLines;
        set
        {
            if (SetProperty(ref _skipEmptyLines, value))
            {
                RefreshPreview();
            }
        }
    }

    public bool IsLoadingSample
    {
        get => _isLoadingSample;
        private set
        {
            if (SetProperty(ref _isLoadingSample, value))
            {
                ConfirmImportCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasValidationError
    {
        get => _hasValidationError;
        private set
        {
            if (SetProperty(ref _hasValidationError, value))
            {
                ConfirmImportCommand.RaiseCanExecuteChanged();
                SaveProfileCommand.RaiseCanExecuteChanged();
                SetSelectedProfileAsDefaultCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string ValidationError
    {
        get => _validationError;
        private set => SetProperty(ref _validationError, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string GeneratedRegexPreview
    {
        get => _generatedRegexPreview;
        private set => SetProperty(ref _generatedRegexPreview, value);
    }

    public string CurrentRawEntryText
    {
        get => _currentRawEntryText;
        private set => SetProperty(ref _currentRawEntryText, value);
    }

    public string RawSampleSnippet
    {
        get => _rawSampleSnippet;
        private set => SetProperty(ref _rawSampleSnippet, value);
    }

    public int CurrentPreviewIndex
    {
        get => _currentPreviewIndex;
        set
        {
            if (SetProperty(ref _currentPreviewIndex, value))
            {
                UpdateSelectedPreviewEntry();
            }
        }
    }

    public string PreviewEntryNavigationLabel => _parsedPreviewEntries.Count == 0
        ? "Kein Eintrag erkannt"
        : $"Geparster Eintrag {CurrentPreviewIndex + 1} von {_parsedPreviewEntries.Count} (aus Vorschau)";

    public async Task LoadSampleAsync()
    {
        IsLoadingSample = true;
        try
        {
            var sample = await _fileService.ReadPreviewLinesAsync(FilePath, SelectedEncoding, maxLines: 60, maxBytes: 65536);
            _fileSizeBytes = sample.FileSizeBytes;
            _sampleLines = sample.Lines;
            OnPropertyChanged(nameof(FileSizeDisplay));

            RawSampleSnippet = string.Join(Environment.NewLine, _sampleLines.Take(12));
            RefreshPreview();
        }
        catch (Exception ex)
        {
            HasValidationError = true;
            ValidationError = $"Fehler beim Lesen der Dateivorschau: {ex.Message}";
            StatusMessage = ValidationError;
        }
        finally
        {
            IsLoadingSample = false;
        }
    }

    public void SaveCurrentProfile()
    {
        var name = ProfileNameInput.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;

        var saved = UpsertCurrentProfile(name, makeDefault: false, out var wasUpdated);
        RefreshSavedProfilesList(saved.Id);
        PersistProfilesToSettings();
        ProfileFeedbackMessage = wasUpdated
            ? $"Konfiguration „{name}“ aktualisiert und gespeichert."
            : $"Konfiguration „{name}“ dauerhaft gespeichert.";
    }

    public void SetSelectedProfileAsDefault()
    {
        var name = string.IsNullOrWhiteSpace(ProfileNameInput)
            ? SelectedSavedProfile?.Name
            : ProfileNameInput.Trim();

        if (string.IsNullOrWhiteSpace(name)) return;

        var saved = UpsertCurrentProfile(name, makeDefault: true, out _);
        RefreshSavedProfilesList(saved.Id);
        PersistProfilesToSettings();
        ProfileFeedbackMessage = $"„{saved.Name}“ gespeichert und als Standard (Default) für künftige Dateien gesetzt.";
    }

    public void DeleteSelectedProfile()
    {
        if (SelectedSavedProfile is null || SavedProfiles.Count <= 1) return;

        var removedName = SelectedSavedProfile.Name;
        var wasDefault = SelectedSavedProfile.IsDefault;
        SavedProfiles.Remove(SelectedSavedProfile);

        if (wasDefault && SavedProfiles.Count > 0)
        {
            SavedProfiles[0].IsDefault = true;
        }

        var nextId = SavedProfiles.FirstOrDefault()?.Id ?? Guid.Empty;
        RefreshSavedProfilesList(nextId);
        PersistProfilesToSettings();
        ProfileFeedbackMessage = $"Konfiguration „{removedName}“ entfernt.";
    }

    public void CommitProfileChangesToSettings()
    {
        if (SetAsDefaultOnImport)
        {
            var name = string.IsNullOrWhiteSpace(ProfileNameInput)
                ? SelectedPreset.DisplayName
                : ProfileNameInput.Trim();

            var saved = UpsertCurrentProfile(name, makeDefault: true, out _);
            RefreshSavedProfilesList(saved.Id);
        }

        PersistProfilesToSettings();
    }

    private SavedImportProfile UpsertCurrentProfile(string name, bool makeDefault, out bool wasUpdated)
    {
        var existing = SavedProfiles.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        SavedImportProfile target;

        if (existing is not null)
        {
            existing.PresetId = SelectedPreset.Id;
            existing.CustomPattern = SelectedPreset.RequiresCustomPattern ? CustomPattern : string.Empty;
            existing.EncodingName = SelectedEncoding;
            existing.SkipEmptyLines = SkipEmptyLines;
            target = existing;
            wasUpdated = true;
        }
        else
        {
            target = new SavedImportProfile
            {
                Name = name,
                PresetId = SelectedPreset.Id,
                CustomPattern = SelectedPreset.RequiresCustomPattern ? CustomPattern : string.Empty,
                EncodingName = SelectedEncoding,
                SkipEmptyLines = SkipEmptyLines,
                IsDefault = false
            };
            SavedProfiles.Add(target);
            wasUpdated = false;
        }

        if (makeDefault)
        {
            foreach (var p in SavedProfiles)
            {
                p.IsDefault = p.Id == target.Id;
            }
        }

        return target;
    }

    private void PersistProfilesToSettings()
    {
        _settings.SavedImportProfiles = SavedProfiles.Select(p => p.Clone()).ToList();
        _settings.EnsureDefaultProfiles();

        var defaultProfile = _settings.GetDefaultProfile();
        _settings.LastPresetId = defaultProfile.PresetId;
        _settings.LastEncodingName = defaultProfile.EncodingName;
        if (SelectedPreset.Kind == LogPatternKind.CustomNLogLayout)
        {
            _settings.LastCustomNLogLayout = CustomPattern;
        }
        else if (SelectedPreset.Kind == LogPatternKind.CustomRegex)
        {
            _settings.LastCustomRegex = CustomPattern;
        }

        _onSettingsChanged?.Invoke();
    }

    public ImportConfiguration BuildConfiguration() => new()
    {
        FilePath = FilePath,
        Preset = SelectedPreset,
        CustomPattern = CustomPattern,
        EncodingName = SelectedEncoding,
        SkipEmptyLines = SkipEmptyLines,
        ProfileName = string.IsNullOrWhiteSpace(ProfileNameInput) ? SelectedSavedProfile?.Name : ProfileNameInput.Trim()
    };

    public void RefreshPreview()
    {
        var config = BuildConfiguration();
        var (engine, validation) = LogParserEngine.TryCreate(config);

        HasValidationError = !validation.IsValid;
        ValidationError = validation.ErrorMessage ?? string.Empty;
        GeneratedRegexPreview = validation.GeneratedRegex ?? string.Empty;

        FirstEntryFields.Clear();
        PreviewTableEntries.Clear();
        _parsedPreviewEntries.Clear();

        if (!validation.IsValid || engine is null)
        {
            CurrentRawEntryText = string.Empty;
            StatusMessage = ValidationError;
            OnPropertyChanged(nameof(PreviewEntryNavigationLabel));
            PreviousPreviewEntryCommand.RaiseCanExecuteChanged();
            NextPreviewEntryCommand.RaiseCanExecuteChanged();
            return;
        }

        _parsedPreviewEntries = engine.ParseLines(_sampleLines);

        foreach (var entry in _parsedPreviewEntries.Take(10))
        {
            PreviewTableEntries.Add(entry);
        }

        _currentPreviewIndex = 0;
        OnPropertyChanged(nameof(CurrentPreviewIndex));
        UpdateSelectedPreviewEntry();

        StatusMessage = _parsedPreviewEntries.Count > 0
            ? $"{_parsedPreviewEntries.Count} Log-Einträge aus den ersten {_sampleLines.Count} Zeilen erkannt."
            : $"Achtung: Mit diesem Muster wurde kein Log-Eintrag in den ersten {_sampleLines.Count} Zeilen erkannt.";
    }

    private void ApplyProfileToEditor(SavedImportProfile profile)
    {
        _suppressProfileSync = true;
        try
        {
            ProfileNameInput = profile.Name;
            _selectedPreset = LogPatternPreset.FindById(profile.PresetId);
            _customPattern = string.IsNullOrWhiteSpace(profile.CustomPattern) && _selectedPreset.RequiresCustomPattern
                ? _selectedPreset.DefaultPattern
                : profile.CustomPattern;
            _skipEmptyLines = profile.SkipEmptyLines;

            var encodingChanged = !string.Equals(_selectedEncoding, profile.EncodingName, StringComparison.Ordinal);
            if (Encodings.Contains(profile.EncodingName))
            {
                _selectedEncoding = profile.EncodingName;
            }

            OnPropertyChanged(nameof(SelectedPreset));
            OnPropertyChanged(nameof(IsCustomPatternEnabled));
            OnPropertyChanged(nameof(CustomPatternLabel));
            OnPropertyChanged(nameof(CustomPattern));
            OnPropertyChanged(nameof(SkipEmptyLines));
            OnPropertyChanged(nameof(SelectedEncoding));

            if (encodingChanged)
            {
                _ = LoadSampleAsync();
            }
            else
            {
                RefreshPreview();
            }
        }
        finally
        {
            _suppressProfileSync = false;
        }
    }

    private void RefreshSavedProfilesList(Guid selectId)
    {
        _suppressProfileSync = true;
        try
        {
            var copy = SavedProfiles.ToList();
            SavedProfiles.Clear();
            foreach (var item in copy)
            {
                SavedProfiles.Add(item);
            }

            SelectedSavedProfile = SavedProfiles.FirstOrDefault(p => p.Id == selectId) ?? SavedProfiles.FirstOrDefault();
            SetSelectedProfileAsDefaultCommand.RaiseCanExecuteChanged();
            DeleteProfileCommand.RaiseCanExecuteChanged();
        }
        finally
        {
            _suppressProfileSync = false;
        }
    }

    private void UpdateSelectedPreviewEntry()
    {
        FirstEntryFields.Clear();
        OnPropertyChanged(nameof(PreviewEntryNavigationLabel));
        PreviousPreviewEntryCommand.RaiseCanExecuteChanged();
        NextPreviewEntryCommand.RaiseCanExecuteChanged();

        if (_parsedPreviewEntries.Count == 0 || CurrentPreviewIndex < 0 || CurrentPreviewIndex >= _parsedPreviewEntries.Count)
        {
            CurrentRawEntryText = _sampleLines.FirstOrDefault() ?? string.Empty;
            return;
        }

        var entry = _parsedPreviewEntries[CurrentPreviewIndex];
        CurrentRawEntryText = entry.RawText;

        FirstEntryFields.Add(new PreviewFieldViewModel("Zeilennummer", entry.LineNumber.ToString(), false));
        FirstEntryFields.Add(new PreviewFieldViewModel("Zeitstempel", DisplayOrPlaceholder(entry.TimestampText), string.IsNullOrWhiteSpace(entry.TimestampText)));
        FirstEntryFields.Add(new PreviewFieldViewModel("Level / Status", DisplayOrPlaceholder(entry.LevelText), string.IsNullOrWhiteSpace(entry.LevelText)));
        FirstEntryFields.Add(new PreviewFieldViewModel("Logger / Quelle", DisplayOrPlaceholder(entry.Logger), string.IsNullOrWhiteSpace(entry.Logger)));
        FirstEntryFields.Add(new PreviewFieldViewModel("Nachricht", DisplayOrPlaceholder(entry.Message), string.IsNullOrWhiteSpace(entry.Message)));
        FirstEntryFields.Add(new PreviewFieldViewModel("Systemmeldung / Exception", DisplayOrPlaceholder(entry.Details), string.IsNullOrWhiteSpace(entry.Details)));

        foreach (var kvp in entry.ExtraFields)
        {
            FirstEntryFields.Add(new PreviewFieldViewModel($"Zusatzfeld: {kvp.Key}", kvp.Value, string.IsNullOrWhiteSpace(kvp.Value)));
        }
    }

    private string GetSavedCustomPatternForPreset(LogPatternPreset preset) => preset.Kind switch
    {
        LogPatternKind.CustomNLogLayout => string.IsNullOrWhiteSpace(_settings.LastCustomNLogLayout)
            ? preset.DefaultPattern
            : _settings.LastCustomNLogLayout,
        LogPatternKind.CustomRegex => string.IsNullOrWhiteSpace(_settings.LastCustomRegex)
            ? preset.DefaultPattern
            : _settings.LastCustomRegex,
        _ => preset.DefaultPattern
    };

    private static string DisplayOrPlaceholder(string? text)
        => string.IsNullOrWhiteSpace(text) ? "(nicht erkannt / leer)" : text;

    private static string FormatFileSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F2} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }
}
