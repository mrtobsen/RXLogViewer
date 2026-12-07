using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using RXLogViewer.Models;
using RXLogViewer.Services;

namespace RXLogViewer.ViewModels;

/// <summary>
/// Represents a single open log document tab with isolated entries, filters, search, bookmarks,
/// multi-selection, detail view state, and asynchronous loading progress.
/// </summary>
public sealed class LogDocumentViewModel : ViewModelBase
{
    private readonly LogFileService _fileService;
    private readonly IDialogService _dialogService;

    private List<LogEntry> _allEntries = new();
    private List<LogEntry> _filteredList = new();
    private ICollectionView? _filteredEntriesView;
    private List<LogEntry> _searchMatches = new();
    private int _currentSearchMatchIndex = -1;

    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _filterCts;
    private bool _suppressFilterRefresh;

    private LogEntry? _selectedEntry;
    private List<LogEntry> _selectedEntries = new();
    private string _filePath = string.Empty;
    private string _activePatternDisplay = "Kein Muster gewählt";
    private bool _isLoading;
    private double _loadProgressPercent;
    private string _loadProgressText = string.Empty;
    private bool _isFiltering;

    // Column filters
    private string _lineFilterText = string.Empty;
    private string _timestampFilterText = string.Empty;
    private DateTime? _timestampFromDate;
    private string _timestampFromTime = string.Empty;
    private DateTime? _timestampToDate;
    private string _timestampToTime = string.Empty;
    private string _timestampRangeValidationError = string.Empty;
    private string _loggerFilterText = string.Empty;
    private string _messageFilterText = string.Empty;
    private string _detailsFilterText = string.Empty;
    private bool _showOnlyBookmarks;

    // Full-text search
    private string _searchText = string.Empty;
    private bool _searchCaseSensitive;
    private bool _filterToSearchMatchesOnly;

    // Detail pane & copy
    private bool _detailWordWrap = true;
    private bool _showRawInDetail;
    private string _copyFeedbackText = "Kopieren";
    private bool _copySelectedFeedbackActive;
    private string _transientStatusMessage = string.Empty;

    public LogDocumentViewModel(LogFileService fileService, IDialogService dialogService, string? initialFilePath = null)
    {
        _fileService = fileService;
        _dialogService = dialogService;
        _filePath = initialFilePath ?? string.Empty;

        InitializeLevelFilters();

        CancelLoadCommand = new RelayCommand(CancelLoad, () => IsLoading);
        ResetAllFiltersCommand = new RelayCommand(ResetAllFilters);
        ClearTimestampRangeCommand = new RelayCommand(ClearTimestampRange, () => HasActiveTimestampRange);
        SetTimestampFromSelectedCommand = new RelayCommand(SetTimestampFromSelected, () => SelectedEntry?.Timestamp is not null);
        SetTimestampToSelectedCommand = new RelayCommand(SetTimestampToSelected, () => SelectedEntry?.Timestamp is not null);
        SelectAllLevelsCommand = new RelayCommand(() => SetAllOptions(LevelFilterOptions, true));
        ClearAllLevelsCommand = new RelayCommand(() => SetAllOptions(LevelFilterOptions, false));
        SelectAllLoggersCommand = new RelayCommand(() => SetAllOptions(LoggerFilterOptions, true));
        ClearAllLoggersCommand = new RelayCommand(() => SetAllOptions(LoggerFilterOptions, false));

        NextSearchMatchCommand = new RelayCommand(() => NavigateSearchMatch(forward: true), () => _searchMatches.Count > 0);
        PreviousSearchMatchCommand = new RelayCommand(() => NavigateSearchMatch(forward: false), () => _searchMatches.Count > 0);
        ClearSearchCommand = new RelayCommand(() => SearchText = string.Empty, () => !string.IsNullOrEmpty(SearchText));

        ToggleBookmarkCommand = new RelayCommand(ToggleBookmark, p => (p as LogEntry ?? SelectedEntry) is not null);
        NextBookmarkCommand = new RelayCommand(() => NavigateBookmark(forward: true), () => BookmarkCount > 0);
        PreviousBookmarkCommand = new RelayCommand(() => NavigateBookmark(forward: false), () => BookmarkCount > 0);
        JumpToBookmarkCommand = new RelayCommand(JumpToBookmark);
        ClearAllBookmarksCommand = new RelayCommand(ClearAllBookmarks, () => BookmarkCount > 0);

        CopySelectedEntriesCommand = new AsyncRelayCommand(CopySelectedEntriesAsync, () => SelectedEntriesCount > 0 || SelectedEntry is not null);
        CopyDetailCommand = new AsyncRelayCommand(CopyDetailAsync, () => !string.IsNullOrEmpty(DetailText));

        RebuildFilteredView(new List<LogEntry>());
    }

    public event Action<LogEntry>? ScrollToEntryRequested;

    public Guid Id { get; } = Guid.NewGuid();
    public ImportConfiguration? LastImportConfiguration { get; private set; }

    public ObservableCollection<SelectableOptionViewModel> LevelFilterOptions { get; } = new();
    public ObservableCollection<SelectableOptionViewModel> LoggerFilterOptions { get; } = new();
    public ObservableCollection<LogEntry> BookmarkedEntries { get; } = new();

    public RelayCommand CancelLoadCommand { get; }
    public RelayCommand ResetAllFiltersCommand { get; }
    public RelayCommand ClearTimestampRangeCommand { get; }
    public RelayCommand SetTimestampFromSelectedCommand { get; }
    public RelayCommand SetTimestampToSelectedCommand { get; }
    public RelayCommand SelectAllLevelsCommand { get; }
    public RelayCommand ClearAllLevelsCommand { get; }
    public RelayCommand SelectAllLoggersCommand { get; }
    public RelayCommand ClearAllLoggersCommand { get; }

    public RelayCommand NextSearchMatchCommand { get; }
    public RelayCommand PreviousSearchMatchCommand { get; }
    public RelayCommand ClearSearchCommand { get; }

    public RelayCommand ToggleBookmarkCommand { get; }
    public RelayCommand NextBookmarkCommand { get; }
    public RelayCommand PreviousBookmarkCommand { get; }
    public RelayCommand JumpToBookmarkCommand { get; }
    public RelayCommand ClearAllBookmarksCommand { get; }

    public AsyncRelayCommand CopySelectedEntriesCommand { get; }
    public AsyncRelayCommand CopyDetailCommand { get; }

    public string FilePath
    {
        get => _filePath;
        private set
        {
            if (SetProperty(ref _filePath, value))
            {
                OnPropertyChanged(nameof(TabTitle));
            }
        }
    }

    public string TabTitle => string.IsNullOrWhiteSpace(FilePath)
        ? "Unbenannt"
        : Path.GetFileName(FilePath);

    public string TabBadgeText => IsLoading
        ? $"{LoadProgressPercent:F0}%"
        : TotalEntriesCount.ToString("N0");

    public string ActivePatternDisplay
    {
        get => _activePatternDisplay;
        private set => SetProperty(ref _activePatternDisplay, value);
    }

    public ICollectionView? FilteredEntriesView
    {
        get => _filteredEntriesView;
        private set => SetProperty(ref _filteredEntriesView, value);
    }

    public IReadOnlyList<LogEntry> FilteredEntries => _filteredList;

    public LogEntry? SelectedEntry
    {
        get => _selectedEntry;
        set
        {
            if (SetProperty(ref _selectedEntry, value))
            {
                OnPropertyChanged(nameof(DetailText));
                OnPropertyChanged(nameof(HasSelectedEntry));
                OnPropertyChanged(nameof(SelectedEntryHeaderSummary));
                ToggleBookmarkCommand.RaiseCanExecuteChanged();
                CopyDetailCommand.RaiseCanExecuteChanged();
                CopySelectedEntriesCommand.RaiseCanExecuteChanged();
                SetTimestampFromSelectedCommand.RaiseCanExecuteChanged();
                SetTimestampToSelectedCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasSelectedEntry => SelectedEntry is not null;

    public string SelectedEntryHeaderSummary => SelectedEntry is null
        ? "Kein Log-Eintrag ausgewählt"
        : $"Zeile {SelectedEntry.LineNumber}  •  {SelectedEntry.TimestampText}  •  {SelectedEntry.Logger}";

    public string DetailText => SelectedEntry is null
        ? string.Empty
        : (ShowRawInDetail ? SelectedEntry.RawText : SelectedEntry.FullSystemMessage);

    public bool DetailWordWrap
    {
        get => _detailWordWrap;
        set => SetProperty(ref _detailWordWrap, value);
    }

    public bool ShowRawInDetail
    {
        get => _showRawInDetail;
        set
        {
            if (SetProperty(ref _showRawInDetail, value))
            {
                OnPropertyChanged(nameof(DetailText));
                CopyDetailCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string CopyFeedbackText
    {
        get => _copyFeedbackText;
        private set => SetProperty(ref _copyFeedbackText, value);
    }

    public int SelectedEntriesCount => _selectedEntries.Count > 0 ? _selectedEntries.Count : (SelectedEntry is not null ? 1 : 0);

    public string CopySelectedButtonLabel
    {
        get
        {
            if (_copySelectedFeedbackActive)
            {
                return "✓ Kopiert!";
            }

            var count = SelectedEntriesCount;
            return count > 1 ? $"📋 Kopieren ({count})" : "📋 Kopieren";
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
            {
                CancelLoadCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(TabBadgeText));
            }
        }
    }

    public double LoadProgressPercent
    {
        get => _loadProgressPercent;
        private set
        {
            if (SetProperty(ref _loadProgressPercent, value))
            {
                OnPropertyChanged(nameof(TabBadgeText));
            }
        }
    }

    public string LoadProgressText
    {
        get => _loadProgressText;
        private set => SetProperty(ref _loadProgressText, value);
    }

    public bool IsFiltering
    {
        get => _isFiltering;
        private set => SetProperty(ref _isFiltering, value);
    }

    public string TransientStatusMessage
    {
        get => _transientStatusMessage;
        set => SetProperty(ref _transientStatusMessage, value);
    }

    public int TotalEntriesCount => _allEntries.Count;
    public int FilteredEntriesCount => _filteredList.Count;
    public int BookmarkCount => BookmarkedEntries.Count;
    public bool HasBookmarks => BookmarkedEntries.Count > 0;

    public string BookmarksButtonLabel => BookmarkCount > 0
        ? $"Bookmarks ({BookmarkCount})"
        : "Bookmarks";

    // Column filter properties
    public string LineFilterText
    {
        get => _lineFilterText;
        set
        {
            if (SetProperty(ref _lineFilterText, value))
            {
                OnFilterChanged();
            }
        }
    }

    public string TimestampFilterText
    {
        get => _timestampFilterText;
        set
        {
            if (SetProperty(ref _timestampFilterText, value))
            {
                OnFilterChanged();
            }
        }
    }

    public DateTime? TimestampFromDate
    {
        get => _timestampFromDate;
        set
        {
            if (SetProperty(ref _timestampFromDate, value))
            {
                OnTimestampRangeChanged();
            }
        }
    }

    public string TimestampFromTime
    {
        get => _timestampFromTime;
        set
        {
            if (SetProperty(ref _timestampFromTime, value))
            {
                OnTimestampRangeChanged();
            }
        }
    }

    public DateTime? TimestampToDate
    {
        get => _timestampToDate;
        set
        {
            if (SetProperty(ref _timestampToDate, value))
            {
                OnTimestampRangeChanged();
            }
        }
    }

    public string TimestampToTime
    {
        get => _timestampToTime;
        set
        {
            if (SetProperty(ref _timestampToTime, value))
            {
                OnTimestampRangeChanged();
            }
        }
    }

    public string TimestampRangeValidationError
    {
        get => _timestampRangeValidationError;
        private set => SetProperty(ref _timestampRangeValidationError, value);
    }

    public bool HasActiveTimestampRange =>
        TimestampFromDate.HasValue ||
        !string.IsNullOrWhiteSpace(TimestampFromTime) ||
        TimestampToDate.HasValue ||
        !string.IsNullOrWhiteSpace(TimestampToTime);

    public string TimestampRangeSummary
    {
        get
        {
            if (!HasActiveTimestampRange) return "Zeitraum";

            var fromPart = FormatBoundSummary(TimestampFromDate, TimestampFromTime);
            var toPart = FormatBoundSummary(TimestampToDate, TimestampToTime);

            if (!string.IsNullOrEmpty(fromPart) && !string.IsNullOrEmpty(toPart))
                return $"{fromPart} – {toPart}";
            if (!string.IsNullOrEmpty(fromPart))
                return $"Ab {fromPart}";
            return $"Bis {toPart}";
        }
    }

    public string LoggerFilterText
    {
        get => _loggerFilterText;
        set
        {
            if (SetProperty(ref _loggerFilterText, value))
            {
                OnFilterChanged();
            }
        }
    }

    public string MessageFilterText
    {
        get => _messageFilterText;
        set
        {
            if (SetProperty(ref _messageFilterText, value))
            {
                OnFilterChanged();
            }
        }
    }

    public string DetailsFilterText
    {
        get => _detailsFilterText;
        set
        {
            if (SetProperty(ref _detailsFilterText, value))
            {
                OnFilterChanged();
            }
        }
    }

    public bool ShowOnlyBookmarks
    {
        get => _showOnlyBookmarks;
        set
        {
            if (SetProperty(ref _showOnlyBookmarks, value))
            {
                OnFilterChanged();
            }
        }
    }

    public string LevelFilterSummary
    {
        get
        {
            var selected = LevelFilterOptions.Count(o => o.IsSelected);
            if (selected == LevelFilterOptions.Count) return "Alle Level";
            if (selected == 0) return "Keine";
            if (selected <= 2) return string.Join(", ", LevelFilterOptions.Where(o => o.IsSelected).Select(o => o.DisplayName));
            return $"{selected} gewählt";
        }
    }

    public string LoggerFilterSummary
    {
        get
        {
            if (LoggerFilterOptions.Count == 0) return "Alle";
            var selected = LoggerFilterOptions.Count(o => o.IsSelected);
            if (selected == LoggerFilterOptions.Count) return "Alle";
            if (selected == 0) return "Keine";
            return $"{selected}/{LoggerFilterOptions.Count}";
        }
    }

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(LineFilterText) ||
        !string.IsNullOrWhiteSpace(TimestampFilterText) ||
        HasActiveTimestampRange ||
        !string.IsNullOrWhiteSpace(LoggerFilterText) ||
        !string.IsNullOrWhiteSpace(MessageFilterText) ||
        !string.IsNullOrWhiteSpace(DetailsFilterText) ||
        ShowOnlyBookmarks ||
        FilterToSearchMatchesOnly ||
        LevelFilterOptions.Any(o => !o.IsSelected) ||
        (LoggerFilterOptions.Count > 0 && LoggerFilterOptions.Any(o => !o.IsSelected));

    // Full-text search properties
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ClearSearchCommand.RaiseCanExecuteChanged();
                OnFilterChanged();
            }
        }
    }

    public bool SearchCaseSensitive
    {
        get => _searchCaseSensitive;
        set
        {
            if (SetProperty(ref _searchCaseSensitive, value))
            {
                OnFilterChanged();
            }
        }
    }

    public bool FilterToSearchMatchesOnly
    {
        get => _filterToSearchMatchesOnly;
        set
        {
            if (SetProperty(ref _filterToSearchMatchesOnly, value))
            {
                OnFilterChanged();
            }
        }
    }

    public int SearchMatchCount => _searchMatches.Count;

    public string SearchMatchSummary
    {
        get
        {
            if (string.IsNullOrWhiteSpace(SearchText)) return string.Empty;
            if (_searchMatches.Count == 0) return "0 Treffer";

            return _currentSearchMatchIndex >= 0
                ? $"{_currentSearchMatchIndex + 1} / {_searchMatches.Count} Treffer"
                : $"{_searchMatches.Count} Treffer";
        }
    }

    public async Task LoadFileAsync(ImportConfiguration config, IReadOnlyList<HighlightRule> highlightRules)
    {
        CancelLoad();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        LastImportConfiguration = config;
        FilePath = config.FilePath;
        ActivePatternDisplay = config.EffectivePatternSummary;
        IsLoading = true;
        LoadProgressPercent = 0;
        LoadProgressText = "Datei wird eingelesen…";
        TransientStatusMessage = $"Importiere {Path.GetFileName(config.FilePath)}…";

        var progress = new Progress<ImportProgress>(p =>
        {
            LoadProgressPercent = p.Percentage;
            LoadProgressText = $"{p.EntriesParsed:N0} Einträge ({p.LinesRead:N0} Zeilen) — {p.Percentage:F0}%";
        });

        try
        {
            var entries = await _fileService.ParseFileAsync(config, progress, ct);
            await LoadEntriesInternalAsync(entries, highlightRules, config.FilePath, config.EffectivePatternSummary);
            TransientStatusMessage = $"Import abgeschlossen: {entries.Count:N0} Einträge geladen.";
        }
        catch (OperationCanceledException)
        {
            TransientStatusMessage = "Import abgebrochen.";
        }
        catch (Exception ex)
        {
            TransientStatusMessage = $"Fehler beim Import: {ex.Message}";
            _dialogService.ShowError("Import fehlgeschlagen", ex.Message);
        }
        finally
        {
            IsLoading = false;
            LoadProgressText = string.Empty;
        }
    }

    public Task LoadEntriesDirectlyAsync(
        IEnumerable<LogEntry> entries,
        IReadOnlyList<HighlightRule> highlightRules,
        string? filePath = null,
        string? patternDisplay = null)
        => LoadEntriesInternalAsync(entries.ToList(), highlightRules, filePath ?? string.Empty, patternDisplay ?? "Direkt geladen");

    private async Task LoadEntriesInternalAsync(
        List<LogEntry> entries,
        IReadOnlyList<HighlightRule> highlightRules,
        string filePath,
        string patternDisplay)
    {
        _allEntries = entries;
        FilePath = filePath;
        ActivePatternDisplay = patternDisplay;

        var ruleSnapshot = highlightRules.Select(r => r.Clone()).ToList();
        await Task.Run(() =>
        {
            var engine = new HighlightRuleEngine(ruleSnapshot);
            engine.ApplyToEntries(entries);
        });

        _suppressFilterRefresh = true;
        try
        {
            RebuildLoggerFilterOptions(entries);
            RebuildBookmarksList();
        }
        finally
        {
            _suppressFilterRefresh = false;
        }

        OnPropertyChanged(nameof(TotalEntriesCount));
        OnPropertyChanged(nameof(TabBadgeText));

        await ApplyFiltersAndSearchAsync(immediate: true);
        SelectedEntry = _filteredList.Count > 0 ? _filteredList[0] : null;
        _selectedEntries = SelectedEntry is not null ? new List<LogEntry> { SelectedEntry } : new List<LogEntry>();
        OnPropertyChanged(nameof(SelectedEntriesCount));
        OnPropertyChanged(nameof(CopySelectedButtonLabel));
        CopySelectedEntriesCommand.RaiseCanExecuteChanged();
    }

    public async Task<int> ApplyHighlightRulesAsync(IReadOnlyList<HighlightRule> rules, HighlightRule? countSpecificRule = null)
    {
        var snapshot = rules.Select(r => r.Clone()).ToList();
        var entries = _allEntries;

        return await Task.Run(() =>
        {
            var engine = new HighlightRuleEngine(snapshot);
            engine.ApplyToEntries(entries);

            if (countSpecificRule is null)
            {
                return entries.Count(e => e.HasCustomHighlight);
            }

            var singleEngine = new HighlightRuleEngine(new[] { countSpecificRule });
            return entries.Count(e => singleEngine.Evaluate(e).BackgroundHex is not null);
        });
    }

    public void ApplyColumnFilterFromValue(HighlightTargetField field, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;

        switch (field)
        {
            case HighlightTargetField.Timestamp:
                TimestampFilterText = value;
                break;
            case HighlightTargetField.Level:
                var parsed = LogLevelParser.Parse(value);
                _suppressFilterRefresh = true;
                foreach (var opt in LevelFilterOptions)
                {
                    opt.SetSelectedSilently(opt.Key.Equals(parsed.ToString(), StringComparison.OrdinalIgnoreCase));
                }
                _suppressFilterRefresh = false;
                OnFilterChanged();
                break;
            case HighlightTargetField.Logger:
                LoggerFilterText = value;
                break;
            case HighlightTargetField.Message:
                MessageFilterText = value;
                break;
            case HighlightTargetField.SystemMessage:
                DetailsFilterText = value;
                break;
            default:
                SearchText = value;
                break;
        }

        TransientStatusMessage = $"Filter gesetzt ({HighlightRule.GetFieldDisplayName(field)}): „{Truncate(value, 45)}“";
    }

    public bool JumpToOccurrence(HighlightTargetField field, string value, bool forward, bool exactMatch)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;

        var orderedEntries = GetCurrentDisplayOrderEntries();
        if (orderedEntries.Count == 0)
        {
            TransientStatusMessage = "Keine sichtbaren Einträge vorhanden.";
            return false;
        }

        var comparison = StringComparison.OrdinalIgnoreCase;
        var needle = value.Trim();

        bool Matches(LogEntry entry)
        {
            var fieldVal = entry.GetFieldValue(field);
            if (string.IsNullOrEmpty(fieldVal)) return false;

            return exactMatch
                ? string.Equals(fieldVal.Trim(), needle, comparison)
                : fieldVal.Contains(needle, comparison);
        }

        var currentIndex = SelectedEntry is not null ? orderedEntries.IndexOf(SelectedEntry) : -1;
        var matchingIndices = new List<int>();
        for (var i = 0; i < orderedEntries.Count; i++)
        {
            if (Matches(orderedEntries[i]))
            {
                matchingIndices.Add(i);
            }
        }

        if (matchingIndices.Count == 0)
        {
            TransientStatusMessage = $"Kein Vorkommen von „{Truncate(needle, 40)}“ gefunden.";
            return false;
        }

        int targetMatchSlot;
        var wrapped = false;

        if (forward)
        {
            targetMatchSlot = matchingIndices.FindIndex(idx => idx > currentIndex);
            if (targetMatchSlot < 0)
            {
                targetMatchSlot = 0;
                wrapped = currentIndex >= 0;
            }
        }
        else
        {
            targetMatchSlot = matchingIndices.FindLastIndex(idx => idx < currentIndex);
            if (targetMatchSlot < 0)
            {
                targetMatchSlot = matchingIndices.Count - 1;
                wrapped = currentIndex >= 0;
            }
        }

        var targetEntry = orderedEntries[matchingIndices[targetMatchSlot]];
        SelectedEntry = targetEntry;
        ScrollToEntryRequested?.Invoke(targetEntry);

        var wrapNote = wrapped ? " (Umbruch)" : string.Empty;
        var dirLabel = forward ? "Nächstes" : "Vorheriges";
        TransientStatusMessage = $"{dirLabel} Vorkommen von „{Truncate(needle, 40)}“: Zeile {targetEntry.LineNumber} ({targetMatchSlot + 1}/{matchingIndices.Count}){wrapNote}";
        return true;
    }

    public void ToggleBookmark(object? parameter)
    {
        var entry = parameter as LogEntry ?? SelectedEntry;
        if (entry is null) return;

        entry.IsBookmarked = !entry.IsBookmarked;
        RebuildBookmarksList();

        TransientStatusMessage = entry.IsBookmarked
            ? $"Bookmark gesetzt in Zeile {entry.LineNumber}."
            : $"Bookmark entfernt in Zeile {entry.LineNumber}.";

        if (ShowOnlyBookmarks)
        {
            OnFilterChanged();
        }
    }

    public bool NavigateBookmark(bool forward)
    {
        var ordered = GetCurrentDisplayOrderEntries();
        var bookmarkedInView = ordered
            .Select((entry, index) => (entry, index))
            .Where(x => x.entry.IsBookmarked)
            .ToList();

        if (bookmarkedInView.Count == 0)
        {
            TransientStatusMessage = BookmarkedEntries.Count > 0
                ? "Bookmarks sind durch aktive Filter ausgeblendet."
                : "Keine Bookmarks vorhanden (Strg+B zum Setzen).";
            return false;
        }

        var currentIndex = SelectedEntry is not null ? ordered.IndexOf(SelectedEntry) : -1;
        int targetSlot;
        var wrapped = false;

        if (forward)
        {
            targetSlot = bookmarkedInView.FindIndex(x => x.index > currentIndex);
            if (targetSlot < 0)
            {
                targetSlot = 0;
                wrapped = currentIndex >= 0;
            }
        }
        else
        {
            targetSlot = bookmarkedInView.FindLastIndex(x => x.index < currentIndex);
            if (targetSlot < 0)
            {
                targetSlot = bookmarkedInView.Count - 1;
                wrapped = currentIndex >= 0;
            }
        }

        var target = bookmarkedInView[targetSlot].entry;
        SelectedEntry = target;
        ScrollToEntryRequested?.Invoke(target);
        TransientStatusMessage = $"Bookmark {targetSlot + 1}/{bookmarkedInView.Count} — Zeile {target.LineNumber}{(wrapped ? " (Umbruch)" : string.Empty)}";
        return true;
    }

    public void JumpToBookmark(object? parameter)
    {
        if (parameter is not LogEntry target) return;

        if (!_filteredList.Contains(target))
        {
            TransientStatusMessage = $"Bookmark in Zeile {target.LineNumber} ist aktuell durch Filter ausgeblendet.";
            return;
        }

        SelectedEntry = target;
        ScrollToEntryRequested?.Invoke(target);
        TransientStatusMessage = $"Zu Bookmark in Zeile {target.LineNumber} gesprungen.";
    }

    public void ClearAllBookmarks()
    {
        foreach (var entry in _allEntries)
        {
            entry.IsBookmarked = false;
        }

        RebuildBookmarksList();
        TransientStatusMessage = "Alle Bookmarks entfernt.";

        if (ShowOnlyBookmarks)
        {
            OnFilterChanged();
        }
    }

    public void ResetAllFilters()
    {
        _suppressFilterRefresh = true;
        try
        {
            _lineFilterText = string.Empty;
            _timestampFilterText = string.Empty;
            _timestampFromDate = null;
            _timestampFromTime = string.Empty;
            _timestampToDate = null;
            _timestampToTime = string.Empty;
            _timestampRangeValidationError = string.Empty;
            _loggerFilterText = string.Empty;
            _messageFilterText = string.Empty;
            _detailsFilterText = string.Empty;
            _showOnlyBookmarks = false;
            _searchText = string.Empty;
            _filterToSearchMatchesOnly = false;

            foreach (var opt in LevelFilterOptions) opt.SetSelectedSilently(true);
            foreach (var opt in LoggerFilterOptions) opt.SetSelectedSilently(true);

            OnPropertyChanged(nameof(LineFilterText));
            OnPropertyChanged(nameof(TimestampFilterText));
            OnPropertyChanged(nameof(TimestampFromDate));
            OnPropertyChanged(nameof(TimestampFromTime));
            OnPropertyChanged(nameof(TimestampToDate));
            OnPropertyChanged(nameof(TimestampToTime));
            OnPropertyChanged(nameof(TimestampRangeValidationError));
            OnPropertyChanged(nameof(HasActiveTimestampRange));
            OnPropertyChanged(nameof(TimestampRangeSummary));
            OnPropertyChanged(nameof(LoggerFilterText));
            OnPropertyChanged(nameof(MessageFilterText));
            OnPropertyChanged(nameof(DetailsFilterText));
            OnPropertyChanged(nameof(ShowOnlyBookmarks));
            OnPropertyChanged(nameof(SearchText));
            OnPropertyChanged(nameof(FilterToSearchMatchesOnly));
            ClearSearchCommand.RaiseCanExecuteChanged();
            ClearTimestampRangeCommand.RaiseCanExecuteChanged();
        }
        finally
        {
            _suppressFilterRefresh = false;
        }

        OnFilterChanged();
        TransientStatusMessage = "Alle Filter wurden zurückgesetzt.";
    }

    public void ClearTimestampRange()
    {
        _suppressFilterRefresh = true;
        try
        {
            _timestampFromDate = null;
            _timestampFromTime = string.Empty;
            _timestampToDate = null;
            _timestampToTime = string.Empty;
            _timestampRangeValidationError = string.Empty;

            OnPropertyChanged(nameof(TimestampFromDate));
            OnPropertyChanged(nameof(TimestampFromTime));
            OnPropertyChanged(nameof(TimestampToDate));
            OnPropertyChanged(nameof(TimestampToTime));
            OnPropertyChanged(nameof(TimestampRangeValidationError));
            OnPropertyChanged(nameof(HasActiveTimestampRange));
            OnPropertyChanged(nameof(TimestampRangeSummary));
            ClearTimestampRangeCommand.RaiseCanExecuteChanged();
        }
        finally
        {
            _suppressFilterRefresh = false;
        }

        OnFilterChanged();
        TransientStatusMessage = "Zeitraum-Filter zurückgesetzt.";
    }

    public void SetTimestampFromSelected()
    {
        if (SelectedEntry?.Timestamp is not DateTime ts) return;
        _suppressFilterRefresh = true;
        _timestampFromDate = ts.Date;
        _timestampFromTime = ts.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(TimestampFromDate));
        OnPropertyChanged(nameof(TimestampFromTime));
        _suppressFilterRefresh = false;
        OnTimestampRangeChanged();
    }

    public void SetTimestampToSelected()
    {
        if (SelectedEntry?.Timestamp is not DateTime ts) return;
        _suppressFilterRefresh = true;
        _timestampToDate = ts.Date;
        _timestampToTime = ts.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(TimestampToDate));
        OnPropertyChanged(nameof(TimestampToTime));
        _suppressFilterRefresh = false;
        OnTimestampRangeChanged();
    }

    public void UpdateSelectedEntries(IEnumerable<LogEntry> selected)
    {
        _selectedEntries = selected.ToList();
        OnPropertyChanged(nameof(SelectedEntriesCount));
        OnPropertyChanged(nameof(CopySelectedButtonLabel));
        CopySelectedEntriesCommand.RaiseCanExecuteChanged();
    }

    public List<LogEntry> GetOrderedSelectedEntries()
    {
        var selectedSet = _selectedEntries.Count > 0
            ? _selectedEntries.ToHashSet()
            : (SelectedEntry is not null ? new HashSet<LogEntry> { SelectedEntry } : new HashSet<LogEntry>());

        if (selectedSet.Count == 0) return new List<LogEntry>();

        var ordered = GetCurrentDisplayOrderEntries();
        var result = ordered.Where(selectedSet.Contains).ToList();
        if (result.Count == 0)
        {
            result = selectedSet.OrderBy(e => e.LineNumber).ToList();
        }

        return result;
    }

    public async Task CopySelectedEntriesAsync()
    {
        var entries = GetOrderedSelectedEntries();
        if (entries.Count == 0) return;

        var formatted = LogEntryFormatter.FormatEntries(entries);
        _dialogService.CopyToClipboard(formatted);

        _copySelectedFeedbackActive = true;
        OnPropertyChanged(nameof(CopySelectedButtonLabel));
        TransientStatusMessage = entries.Count == 1
            ? $"1 Log-Eintrag (Zeile {entries[0].LineNumber}) strukturiert in die Zwischenablage kopiert."
            : $"{entries.Count} Log-Einträge strukturiert in die Zwischenablage kopiert.";

        await Task.Delay(1500);
        _copySelectedFeedbackActive = false;
        OnPropertyChanged(nameof(CopySelectedButtonLabel));
    }

    public bool NavigateSearchMatch(bool forward)
    {
        if (_searchMatches.Count == 0) return false;

        var ordered = GetCurrentDisplayOrderEntries();
        var orderedMatches = ordered.Where(e => e.IsSearchMatch).ToList();
        if (orderedMatches.Count == 0) return false;

        _searchMatches = orderedMatches;

        if (_currentSearchMatchIndex >= 0 && _currentSearchMatchIndex < _searchMatches.Count)
        {
            _searchMatches[_currentSearchMatchIndex].IsActiveSearchMatch = false;
        }

        var currentIdxInMatches = SelectedEntry is not null ? _searchMatches.IndexOf(SelectedEntry) : -1;
        if (currentIdxInMatches >= 0)
        {
            _currentSearchMatchIndex = forward
                ? (currentIdxInMatches + 1) % _searchMatches.Count
                : (currentIdxInMatches - 1 + _searchMatches.Count) % _searchMatches.Count;
        }
        else
        {
            _currentSearchMatchIndex = forward ? 0 : _searchMatches.Count - 1;
        }

        var target = _searchMatches[_currentSearchMatchIndex];
        target.IsActiveSearchMatch = true;
        SelectedEntry = target;
        ScrollToEntryRequested?.Invoke(target);
        OnPropertyChanged(nameof(SearchMatchSummary));
        return true;
    }

    public async Task ApplyFiltersAndSearchAsync(bool immediate = false)
    {
        _filterCts?.Cancel();
        _filterCts = new CancellationTokenSource();
        var ct = _filterCts.Token;

        if (!immediate)
        {
            try
            {
                await Task.Delay(120, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        IsFiltering = true;

        var entriesSnapshot = _allEntries;
        var lineFilter = LineFilterText.Trim();
        var tsFilter = TimestampFilterText.Trim();
        var fromBound = ParseTimestampBound(TimestampFromDate, TimestampFromTime, isEndBound: false);
        var toBound = ParseTimestampBound(TimestampToDate, TimestampToTime, isEndBound: true);
        var validationMessages = new List<string>();
        if (!string.IsNullOrEmpty(fromBound.Error)) validationMessages.Add($"Von: {fromBound.Error}");
        if (!string.IsNullOrEmpty(toBound.Error)) validationMessages.Add($"Bis: {toBound.Error}");
        TimestampRangeValidationError = string.Join(" | ", validationMessages);

        var loggerTextFilter = LoggerFilterText.Trim();
        var msgFilter = MessageFilterText.Trim();
        var detailsFilter = DetailsFilterText.Trim();
        var onlyBookmarks = ShowOnlyBookmarks;
        var search = SearchText;
        var caseSensitive = SearchCaseSensitive;
        var filterToSearch = FilterToSearchMatchesOnly;

        var allowedLevels = LevelFilterOptions
            .Where(o => o.IsSelected)
            .Select(o => Enum.Parse<LogLevel>(o.Key))
            .ToHashSet();
        var filterByLevel = allowedLevels.Count < LevelFilterOptions.Count;

        var allowedLoggers = LoggerFilterOptions
            .Where(o => o.IsSelected)
            .Select(o => o.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var filterByLoggerSet = LoggerFilterOptions.Count > 0 && allowedLoggers.Count < LoggerFilterOptions.Count;

        try
        {
            var result = await Task.Run(() =>
            {
                var filtered = new List<LogEntry>(entriesSnapshot.Count);
                var matches = new List<LogEntry>();
                var hasSearch = !string.IsNullOrWhiteSpace(search);
                var searchComp = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

                foreach (var entry in entriesSnapshot)
                {
                    ct.ThrowIfCancellationRequested();

                    entry.IsSearchMatch = false;
                    entry.IsActiveSearchMatch = false;

                    if (onlyBookmarks && !entry.IsBookmarked) continue;
                    if (filterByLevel && !allowedLevels.Contains(entry.Level)) continue;
                    if (filterByLoggerSet && !allowedLoggers.Contains(entry.Logger)) continue;

                    if (lineFilter.Length > 0 && !entry.LineNumber.ToString().Contains(lineFilter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (tsFilter.Length > 0 && !entry.TimestampText.Contains(tsFilter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (fromBound.HasFilter || toBound.HasFilter)
                    {
                        if (!entry.Timestamp.HasValue) continue;

                        var ts = entry.Timestamp.Value;
                        if (fromBound.DateTimeValue.HasValue && ts < fromBound.DateTimeValue.Value) continue;
                        if (fromBound.TimeOnlyValue.HasValue && ts.TimeOfDay < fromBound.TimeOnlyValue.Value) continue;
                        if (toBound.DateTimeValue.HasValue && ts > toBound.DateTimeValue.Value) continue;
                        if (toBound.TimeOnlyValue.HasValue && ts.TimeOfDay > toBound.TimeOnlyValue.Value) continue;
                    }

                    if (loggerTextFilter.Length > 0 && !entry.Logger.Contains(loggerTextFilter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (msgFilter.Length > 0 && !entry.Message.Contains(msgFilter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (detailsFilter.Length > 0 &&
                        !entry.Details.Contains(detailsFilter, StringComparison.OrdinalIgnoreCase) &&
                        !entry.FullSystemMessage.Contains(detailsFilter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var isMatch = hasSearch && MatchesFullTextSearch(entry, search, searchComp);
                    if (hasSearch && filterToSearch && !isMatch) continue;

                    if (isMatch)
                    {
                        entry.IsSearchMatch = true;
                        matches.Add(entry);
                    }

                    filtered.Add(entry);
                }

                return (filtered, matches);
            }, ct);

            if (ct.IsCancellationRequested) return;

            _filteredList = result.filtered;
            _searchMatches = result.matches;
            _currentSearchMatchIndex = -1;

            RebuildFilteredView(_filteredList);

            OnPropertyChanged(nameof(FilteredEntries));
            OnPropertyChanged(nameof(FilteredEntriesCount));
            OnPropertyChanged(nameof(SearchMatchCount));
            OnPropertyChanged(nameof(SearchMatchSummary));
            OnPropertyChanged(nameof(HasActiveFilters));
            OnPropertyChanged(nameof(LevelFilterSummary));
            OnPropertyChanged(nameof(LoggerFilterSummary));
            NextSearchMatchCommand.RaiseCanExecuteChanged();
            PreviousSearchMatchCommand.RaiseCanExecuteChanged();
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer filter input
        }
        finally
        {
            IsFiltering = false;
        }
    }

    public void CancelLoad()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        _filterCts?.Cancel();
        _filterCts?.Dispose();
        _filterCts = null;
    }

    private static bool MatchesFullTextSearch(LogEntry entry, string search, StringComparison comparison)
    {
        return entry.TimestampText.Contains(search, comparison)
            || entry.LevelText.Contains(search, comparison)
            || entry.Logger.Contains(search, comparison)
            || entry.Message.Contains(search, comparison)
            || entry.Details.Contains(search, comparison)
            || entry.RawText.Contains(search, comparison)
            || entry.LineNumber.ToString().Contains(search, comparison);
    }

    private void RebuildFilteredView(List<LogEntry> list)
    {
        var previousSort = _filteredEntriesView?.SortDescriptions.ToList();
        var view = CollectionViewSource.GetDefaultView(list);
        if (previousSort is { Count: > 0 } && view is not null)
        {
            foreach (var sd in previousSort)
            {
                view.SortDescriptions.Add(sd);
            }
        }

        FilteredEntriesView = view;
    }

    private List<LogEntry> GetCurrentDisplayOrderEntries()
        => FilteredEntriesView is not null ? FilteredEntriesView.Cast<LogEntry>().ToList() : _filteredList;

    private void InitializeLevelFilters()
    {
        LevelFilterOptions.Clear();
        foreach (var level in Enum.GetValues<LogLevel>())
        {
            LevelFilterOptions.Add(new SelectableOptionViewModel(
                level.ToString(),
                LogLevelParser.ToDisplayName(level),
                isSelected: true,
                onSelectionChanged: OnFilterChanged));
        }
    }

    private void RebuildLoggerFilterOptions(List<LogEntry> entries)
    {
        LoggerFilterOptions.Clear();
        var groups = entries
            .GroupBy(e => e.Logger, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var display = string.IsNullOrWhiteSpace(group.Key) ? "(Leer)" : group.Key;
            LoggerFilterOptions.Add(new SelectableOptionViewModel(
                group.Key,
                display,
                isSelected: true,
                onSelectionChanged: OnFilterChanged,
                count: group.Count()));
        }

        OnPropertyChanged(nameof(LoggerFilterSummary));
    }

    private void RebuildBookmarksList()
    {
        BookmarkedEntries.Clear();
        foreach (var entry in _allEntries.Where(e => e.IsBookmarked))
        {
            BookmarkedEntries.Add(entry);
        }

        OnPropertyChanged(nameof(BookmarkCount));
        OnPropertyChanged(nameof(HasBookmarks));
        OnPropertyChanged(nameof(BookmarksButtonLabel));
        NextBookmarkCommand.RaiseCanExecuteChanged();
        PreviousBookmarkCommand.RaiseCanExecuteChanged();
        ClearAllBookmarksCommand.RaiseCanExecuteChanged();
    }

    private void SetAllOptions(ObservableCollection<SelectableOptionViewModel> options, bool selected)
    {
        _suppressFilterRefresh = true;
        foreach (var opt in options) opt.SetSelectedSilently(selected);
        _suppressFilterRefresh = false;
        OnFilterChanged();
    }

    private void OnFilterChanged()
    {
        if (_suppressFilterRefresh) return;

        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(LevelFilterSummary));
        OnPropertyChanged(nameof(LoggerFilterSummary));
        _ = ApplyFiltersAndSearchAsync(immediate: false);
    }

    private void OnTimestampRangeChanged()
    {
        OnPropertyChanged(nameof(HasActiveTimestampRange));
        OnPropertyChanged(nameof(TimestampRangeSummary));
        ClearTimestampRangeCommand.RaiseCanExecuteChanged();
        OnFilterChanged();
    }

    private async Task CopyDetailAsync()
    {
        if (string.IsNullOrEmpty(DetailText)) return;

        _dialogService.CopyToClipboard(DetailText);
        CopyFeedbackText = "Kopiert!";
        TransientStatusMessage = "Systemmeldung in die Zwischenablage kopiert.";
        await Task.Delay(1500);
        CopyFeedbackText = "Kopieren";
    }

    private sealed record TimestampBound(DateTime? DateTimeValue, TimeSpan? TimeOnlyValue, string? Error)
    {
        public bool HasFilter => DateTimeValue.HasValue || TimeOnlyValue.HasValue;
    }

    private static TimestampBound ParseTimestampBound(DateTime? date, string timeText, bool isEndBound)
    {
        var trimmed = timeText?.Trim() ?? string.Empty;

        if (!date.HasValue && trimmed.Length == 0)
            return new TimestampBound(null, null, null);

        if (date.HasValue && trimmed.Length == 0)
        {
            var dt = isEndBound ? date.Value.Date.AddDays(1).AddTicks(-1) : date.Value.Date;
            return new TimestampBound(dt, null, null);
        }

        if (date.HasValue)
        {
            if (TryParseTimeOfDay(trimmed, isEndBound, out var timeOfDay))
                return new TimestampBound(date.Value.Date + timeOfDay, null, null);

            return new TimestampBound(null, null, "Ungültige Uhrzeit (z. B. 08:15 oder 08:15:30)");
        }

        if (TryParseTimeOfDay(trimmed, isEndBound, out var timeOnly))
            return new TimestampBound(null, timeOnly, null);

        var normalized = trimmed.Replace('T', ' ').Replace(',', '.');
        if (DateTime.TryParse(normalized, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsedDt) ||
            DateTime.TryParse(trimmed, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out parsedDt))
        {
            if (isEndBound && parsedDt.TimeOfDay == TimeSpan.Zero && !trimmed.Contains(':'))
            {
                parsedDt = parsedDt.Date.AddDays(1).AddTicks(-1);
            }
            return new TimestampBound(parsedDt, null, null);
        }

        return new TimestampBound(null, null, "Ungültiges Format (HH:mm:ss oder JJJJ-MM-TT HH:mm:ss)");
    }

    private static bool TryParseTimeOfDay(string text, bool isEndBound, out TimeSpan result)
    {
        result = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text) || text.Contains('-') || text.Contains('/') || !text.Contains(':'))
            return false;

        var normalized = text.Replace(',', '.');
        string[] formats = [@"hh\:mm", @"h\:mm", @"hh\:mm\:ss", @"h\:mm\:ss", @"hh\:mm\:ss\.fff", @"hh\:mm\:ss\.ffff", @"h\:mm\:ss\.fff"];

        foreach (var fmt in formats)
        {
            if (TimeSpan.TryParseExact(normalized, fmt, CultureInfo.InvariantCulture, out var parsed) &&
                parsed >= TimeSpan.Zero && parsed < TimeSpan.FromDays(1))
            {
                if (isEndBound)
                {
                    var colonCount = normalized.Count(c => c == ':');
                    if (colonCount == 1)
                        parsed = parsed.Add(TimeSpan.FromSeconds(60) - TimeSpan.FromTicks(1));
                    else if (!normalized.Contains('.'))
                        parsed = parsed.Add(TimeSpan.FromSeconds(1) - TimeSpan.FromTicks(1));
                }

                result = parsed;
                return true;
            }
        }

        return false;
    }

    private static string FormatBoundSummary(DateTime? date, string timeText)
    {
        var t = timeText?.Trim() ?? string.Empty;
        if (date.HasValue && t.Length > 0) return $"{date.Value:dd.MM.} {t}";
        if (date.HasValue) return date.Value.ToString("dd.MM.yyyy");
        return t;
    }

    private static string Truncate(string value, int maxLen)
        => value.Length <= maxLen ? value : value[..(maxLen - 1)] + "…";
}
