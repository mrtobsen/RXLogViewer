using System.IO;
using RXLogViewer.Models;
using RXLogViewer.Services;
using RXLogViewer.ViewModels;
using Xunit;

namespace RXLogViewer.Tests;

public sealed class LogParserAndFilterTests
{
    private sealed class FakeDialogService : IDialogService
    {
        public string? LastCopiedText { get; private set; }
        public int ImportDialogCallCount { get; private set; }
        public IReadOnlyList<string> ShowOpenFilesDialog(string? initialDirectory) => Array.Empty<string>();
        public ImportConfiguration? ShowImportDialog(string filePath, UserSettings settings)
        {
            ImportDialogCallCount++;
            return null;
        }
        public List<HighlightRule>? ShowHighlightRulesDialog(IReadOnlyList<HighlightRule> currentRules, HighlightRule? initialDraft = null) => null;
        public void ShowError(string title, string message) { }
        public void CopyToClipboard(string text) => LastCopiedText = text;
    }

    [Fact]
    public void StandardNLogParser_GroupsMultiLineStacktracesCorrectly()
    {
        var lines = new[]
        {
            "2026-04-12 08:00:01.1042|INFO|RX.Server.Bootstrap|Startup Server - Initializing",
            "2026-04-12 08:02:18.5520|ERROR|RX.Orders.PaymentGateway|Payment failed|System.Net.Http.HttpRequestException: 503",
            "   at RX.Orders.PaymentGateway.AuthorizeAsync() in PaymentGateway.cs:line 148",
            "   at RX.Orders.OrderProcessor.ProcessAsync() in OrderProcessor.cs:line 89",
            "2026-04-12 08:02:19.0001|DEBUG|RX.Orders.OrderProcessor|Retrying request"
        };

        var config = new ImportConfiguration
        {
            Preset = LogPatternPreset.FindById("standard-nlog")
        };

        var (engine, validation) = LogParserEngine.TryCreate(config);
        Assert.True(validation.IsValid);
        Assert.NotNull(engine);

        var entries = engine!.ParseLines(lines);
        Assert.Equal(3, entries.Count);

        Assert.Equal(LogLevel.Info, entries[0].Level);
        Assert.Equal("RX.Server.Bootstrap", entries[0].Logger);
        Assert.Equal("Startup Server - Initializing", entries[0].Message);

        Assert.Equal(LogLevel.Error, entries[1].Level);
        Assert.Equal("Payment failed", entries[1].Message);
        Assert.Contains("HttpRequestException: 503", entries[1].Details);
        Assert.Contains("PaymentGateway.cs:line 148", entries[1].Details);
        Assert.Contains("OrderProcessor.cs:line 89", entries[1].Details);
        Assert.True(entries[1].HasMultiLineDetails);

        Assert.Equal(LogLevel.Debug, entries[2].Level);
        Assert.Equal(5, entries[2].LineNumber);
    }

    [Fact]
    public void CustomNLogLayoutConverter_ParsesBracketedLayout()
    {
        var config = new ImportConfiguration
        {
            Preset = LogPatternPreset.FindById("custom-nlog-layout"),
            CustomPattern = "${longdate} [${level:uppercase=true}] ${logger} - ${message}"
        };

        var (engine, validation) = LogParserEngine.TryCreate(config);
        Assert.True(validation.IsValid, validation.ErrorMessage);

        var entries = engine!.ParseLines(new[]
        {
            "2026-04-12 10:15:30.1234 [WARN] RX.Security.Audit - Suspicious login attempt",
            "   SourceIP=10.0.0.42"
        });

        Assert.Single(entries);
        Assert.Equal(LogLevel.Warn, entries[0].Level);
        Assert.Equal("RX.Security.Audit", entries[0].Logger);
        Assert.Equal("Suspicious login attempt", entries[0].Message);
        Assert.Contains("SourceIP=10.0.0.42", entries[0].Details);
    }

    [Fact]
    public void JsonLinesParser_ExtractsStandardAndExtraFields()
    {
        var config = new ImportConfiguration
        {
            Preset = LogPatternPreset.FindById("json-lines")
        };

        var (engine, validation) = LogParserEngine.TryCreate(config);
        Assert.True(validation.IsValid);

        var entries = engine!.ParseLines(new[]
        {
            """{"time":"2026-04-12 09:00:01.4510","level":"ERROR","logger":"RX.Billing","message":"PDF failed","exception":"Disk full","tenant":"acme"}"""
        });

        Assert.Single(entries);
        Assert.Equal(LogLevel.Error, entries[0].Level);
        Assert.Equal("RX.Billing", entries[0].Logger);
        Assert.Equal("PDF failed", entries[0].Message);
        Assert.Equal("Disk full", entries[0].Details);
        Assert.Equal("acme", entries[0].ExtraFields["tenant"]);
    }

    [Fact]
    public void DelimiterSemicolonParser_ParsesFieldsAndContinuations()
    {
        var config = new ImportConfiguration
        {
            Preset = LogPatternPreset.FindById("semicolon")
        };

        var (engine, validation) = LogParserEngine.TryCreate(config);
        Assert.True(validation.IsValid);

        var entries = engine!.ParseLines(new[]
        {
            "2026-04-12 11:00:00;DEBUG;RX.Worker;Job started",
            "   extra context line",
            "2026-04-12 11:00:05;INFO;RX.Worker;Job finished"
        });

        Assert.Equal(2, entries.Count);
        Assert.Equal(LogLevel.Debug, entries[0].Level);
        Assert.Contains("extra context line", entries[0].Details);
        Assert.Equal(LogLevel.Info, entries[1].Level);
    }

    [Fact]
    public void HighlightRuleEngine_HighlightsDebugRedAndMessageTextYellow()
    {
        var rules = new List<HighlightRule>
        {
            new()
            {
                Name = "Debug Red",
                TargetField = HighlightTargetField.Level,
                MatchMode = HighlightMatchMode.Equals,
                Pattern = "Debug",
                BackgroundHex = "#FECACA",
                ForegroundHex = "#7F1D1D",
                IsEnabled = true
            },
            new()
            {
                Name = "Startup Yellow",
                TargetField = HighlightTargetField.Any,
                MatchMode = HighlightMatchMode.Contains,
                Pattern = "Startup Server",
                BackgroundHex = "#FEF08A",
                ForegroundHex = "#713F12",
                IsEnabled = true
            }
        };

        var engine = new HighlightRuleEngine(rules);

        var debugEntry = new LogEntry { Level = LogLevel.Debug, LevelText = "DEBUG", Message = "Trace config" };
        var startupEntry = new LogEntry { Level = LogLevel.Info, LevelText = "INFO", Message = "Startup Server - Ready" };
        var normalEntry = new LogEntry { Level = LogLevel.Info, LevelText = "INFO", Message = "Heartbeat OK" };

        engine.ApplyToEntries(new[] { debugEntry, startupEntry, normalEntry });

        Assert.Equal("#FECACA", debugEntry.HighlightBackgroundHex);
        Assert.Equal("#FEF08A", startupEntry.HighlightBackgroundHex);
        Assert.Null(normalEntry.HighlightBackgroundHex);
    }

    [Fact]
    public async Task DocumentViewModel_Filtering_Search_Bookmarks_AndJumpToNextOccurrence_WorkTogether()
    {
        var tempSettingsPath = Path.Combine(Path.GetTempPath(), $"rxlog_test_{Guid.NewGuid():N}.json");
        try
        {
            var vm = new MainViewModel(
                new LogFileService(),
                new SettingsService(tempSettingsPath),
                new FakeDialogService());

            var sampleEntries = new List<LogEntry>
            {
                new() { EntryNumber = 1, LineNumber = 1, TimestampText = "2026-04-12 08:00:01", Level = LogLevel.Info, LevelText = "INFO", Logger = "RX.Bootstrap", Message = "Startup Server - Phase 1" },
                new() { EntryNumber = 2, LineNumber = 2, TimestampText = "2026-04-12 08:00:02", Level = LogLevel.Debug, LevelText = "DEBUG", Logger = "RX.Config", Message = "Loaded config" },
                new() { EntryNumber = 3, LineNumber = 3, TimestampText = "2026-04-12 08:00:03", Level = LogLevel.Error, LevelText = "ERROR", Logger = "RX.Payment", Message = "Timeout", Details = "System.TimeoutException: Gateway unreachable" },
                new() { EntryNumber = 4, LineNumber = 4, TimestampText = "2026-04-12 08:05:00", Level = LogLevel.Info, LevelText = "INFO", Logger = "RX.Bootstrap", Message = "Startup Server - Phase 2" },
                new() { EntryNumber = 5, LineNumber = 5, TimestampText = "2026-04-12 08:10:00", Level = LogLevel.Info, LevelText = "INFO", Logger = "RX.Bootstrap", Message = "Startup Server - Ready" }
            };

            var doc = await vm.OpenDirectEntriesTabAsync(sampleEntries, "test.log");
            Assert.Equal(5, doc.TotalEntriesCount);
            Assert.Equal(5, doc.FilteredEntriesCount);

            // 1. Jump to next occurrence of "Startup Server" (with wrap-around)
            doc.SelectedEntry = sampleEntries[0];
            Assert.True(doc.JumpToOccurrence(HighlightTargetField.Message, "Startup Server", forward: true, exactMatch: false));
            Assert.Equal(4, doc.SelectedEntry!.LineNumber);

            Assert.True(doc.JumpToOccurrence(HighlightTargetField.Message, "Startup Server", forward: true, exactMatch: false));
            Assert.Equal(5, doc.SelectedEntry!.LineNumber);

            Assert.True(doc.JumpToOccurrence(HighlightTargetField.Message, "Startup Server", forward: true, exactMatch: false));
            Assert.Equal(1, doc.SelectedEntry!.LineNumber);

            // 2. Bookmarks
            doc.ToggleBookmark(sampleEntries[1]);
            doc.ToggleBookmark(sampleEntries[4]);
            Assert.Equal(2, doc.BookmarkCount);

            doc.SelectedEntry = sampleEntries[0];
            Assert.True(doc.NavigateBookmark(forward: true));
            Assert.Equal(2, doc.SelectedEntry!.LineNumber);
            Assert.True(doc.NavigateBookmark(forward: true));
            Assert.Equal(5, doc.SelectedEntry!.LineNumber);

            doc.ShowOnlyBookmarks = true;
            await doc.ApplyFiltersAndSearchAsync(immediate: true);
            Assert.Equal(2, doc.FilteredEntriesCount);

            // 3. Reset filters & full-text search
            doc.ResetAllFilters();
            await doc.ApplyFiltersAndSearchAsync(immediate: true);
            Assert.Equal(5, doc.FilteredEntriesCount);

            doc.SearchText = "TimeoutException";
            doc.SearchCaseSensitive = true;
            await doc.ApplyFiltersAndSearchAsync(immediate: true);
            Assert.Equal(1, doc.SearchMatchCount);
            Assert.True(doc.NavigateSearchMatch(forward: true));
            Assert.Equal(3, doc.SelectedEntry!.LineNumber);

            // 4. Global quick highlight rule marks all matching rows across open tabs
            await vm.AddQuickHighlightRuleAsync(
                HighlightTargetField.Message,
                "Startup Server",
                HighlightColorPalette.Swatches[0],
                HighlightMatchMode.Contains);

            Assert.Equal(3, sampleEntries.Count(e => e.HighlightBackgroundHex == HighlightColorPalette.Swatches[0].BackgroundHex));
        }
        finally
        {
            if (File.Exists(tempSettingsPath)) File.Delete(tempSettingsPath);
        }
    }

    [Fact]
    public async Task ImportDialogViewModel_LivePreview_AndSavedProfiles_WorkCleanly()
    {
        var standardSample = Path.Combine(AppContext.BaseDirectory, "samples", "sample-standard-nlog.log");
        Assert.True(File.Exists(standardSample), $"Missing sample file: {standardSample}");

        var fileService = new LogFileService();
        var settings = new UserSettings();
        var vm = new ImportDialogViewModel(standardSample, settings, fileService);
        await vm.LoadSampleAsync();

        Assert.False(vm.HasValidationError);
        Assert.NotEmpty(vm.FirstEntryFields);
        Assert.NotEmpty(vm.PreviewTableEntries);
        Assert.Contains("Startup Server", vm.CurrentRawEntryText);

        // Save a new named profile and mark as Default
        vm.ProfileNameInput = "Mein Produktions-Format";
        vm.SelectedPreset = LogPatternPreset.FindById("semicolon");
        vm.SaveCurrentProfile();
        vm.SetSelectedProfileAsDefault();
        vm.CommitProfileChangesToSettings();

        var defaultProfile = settings.GetDefaultProfile();
        Assert.Equal("Mein Produktions-Format", defaultProfile.Name);
        Assert.Equal("semicolon", defaultProfile.PresetId);
        Assert.True(defaultProfile.IsDefault);
    }

    [Fact]
    public async Task TimestampRangeFilter_SupportsFromOnly_ToOnly_Both_AndReset()
    {
        var tempSettingsPath = Path.Combine(Path.GetTempPath(), $"rxlog_ts_{Guid.NewGuid():N}.json");
        try
        {
            var vm = new MainViewModel(
                new LogFileService(),
                new SettingsService(tempSettingsPath),
                new FakeDialogService());

            var entries = new List<LogEntry>
            {
                new() { EntryNumber = 1, LineNumber = 1, Timestamp = new DateTime(2026, 12, 4, 8, 0, 0), TimestampText = "2026-12-04 08:00:00", Level = LogLevel.Info, LevelText = "INFO", Logger = "A", Message = "M1" },
                new() { EntryNumber = 2, LineNumber = 2, Timestamp = new DateTime(2026, 12, 4, 12, 30, 15), TimestampText = "2026-12-04 12:30:15", Level = LogLevel.Warn, LevelText = "WARN", Logger = "A", Message = "M2" },
                new() { EntryNumber = 3, LineNumber = 3, Timestamp = new DateTime(2026, 12, 4, 18, 45, 0), TimestampText = "2026-12-04 18:45:00", Level = LogLevel.Error, LevelText = "ERROR", Logger = "A", Message = "M3" },
                new() { EntryNumber = 4, LineNumber = 4, Timestamp = new DateTime(2026, 12, 5, 9, 0, 0), TimestampText = "2026-12-05 09:00:00", Level = LogLevel.Info, LevelText = "INFO", Logger = "A", Message = "M4" }
            };

            var doc = await vm.OpenDirectEntriesTabAsync(entries, "range.log");
            Assert.Equal(4, doc.FilteredEntriesCount);

            doc.TimestampFromDate = new DateTime(2026, 12, 4);
            doc.TimestampFromTime = "12:00:00";
            await doc.ApplyFiltersAndSearchAsync(immediate: true);
            Assert.True(doc.HasActiveTimestampRange);
            Assert.Equal(3, doc.FilteredEntriesCount);
            Assert.Equal(2, doc.FilteredEntries[0].LineNumber);

            doc.TimestampToDate = new DateTime(2026, 12, 4);
            doc.TimestampToTime = "18:45:00";
            await doc.ApplyFiltersAndSearchAsync(immediate: true);
            Assert.Equal(2, doc.FilteredEntriesCount);
            Assert.Equal(new[] { 2, 3 }, doc.FilteredEntries.Select(e => e.LineNumber).ToArray());

            doc.ClearTimestampRange();
            await doc.ApplyFiltersAndSearchAsync(immediate: true);
            Assert.False(doc.HasActiveTimestampRange);
            Assert.Equal(4, doc.FilteredEntriesCount);

            doc.TimestampToDate = new DateTime(2026, 12, 4);
            doc.TimestampToTime = "12:30:15";
            await doc.ApplyFiltersAndSearchAsync(immediate: true);
            Assert.Equal(2, doc.FilteredEntriesCount);
            Assert.Equal(new[] { 1, 2 }, doc.FilteredEntries.Select(e => e.LineNumber).ToArray());

            doc.ResetAllFilters();
            await doc.ApplyFiltersAndSearchAsync(immediate: true);
            Assert.False(doc.HasActiveTimestampRange);
            Assert.Equal(4, doc.FilteredEntriesCount);
        }
        finally
        {
            if (File.Exists(tempSettingsPath)) File.Delete(tempSettingsPath);
        }
    }

    [Fact]
    public async Task MultiSelectionStructuredCopy_FormatsChronologicallyWithExpectedLayout()
    {
        var tempSettingsPath = Path.Combine(Path.GetTempPath(), $"rxlog_copy_{Guid.NewGuid():N}.json");
        try
        {
            var fakeDialogs = new FakeDialogService();
            var vm = new MainViewModel(
                new LogFileService(),
                new SettingsService(tempSettingsPath),
                fakeDialogs);

            var e1 = new LogEntry
            {
                EntryNumber = 1,
                LineNumber = 1,
                TimestampText = "2026-12-04 22:30:15",
                Level = LogLevel.Error,
                LevelText = "ERROR",
                Logger = "AuthService",
                Message = "Authentifizierung fehlgeschlagen.",
                Details = "NullReferenceException at line 42...",
                ExtraFields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["status"] = "500" }
            };

            var e2 = new LogEntry
            {
                EntryNumber = 2,
                LineNumber = 2,
                TimestampText = "2026-12-04 22:30:17",
                Level = LogLevel.Debug,
                LevelText = "DEBUG",
                Logger = "Noise",
                Message = "Unselected entry"
            };

            var e3 = new LogEntry
            {
                EntryNumber = 3,
                LineNumber = 3,
                TimestampText = "2026-12-04 22:30:18",
                Level = LogLevel.Info,
                LevelText = "INFO",
                Logger = "SystemMonitor",
                Message = "Automatischer Neustart des Dienstes eingeleitet."
            };

            var doc = await vm.OpenDirectEntriesTabAsync(new[] { e1, e2, e3 }, "copy.log");

            doc.UpdateSelectedEntries(new[] { e3, e1 });
            Assert.Equal(2, doc.SelectedEntriesCount);
            Assert.Equal("📋 Kopieren (2)", doc.CopySelectedButtonLabel);

            await doc.CopySelectedEntriesAsync();

            var expected =
                "[2026-12-04 22:30:15] [ERROR] [Status: 500] Logger: AuthService" + Environment.NewLine +
                "Nachricht: Authentifizierung fehlgeschlagen." + Environment.NewLine +
                "Systemmeldung: NullReferenceException at line 42..." + Environment.NewLine +
                Environment.NewLine +
                "[2026-12-04 22:30:18] [INFO] Logger: SystemMonitor" + Environment.NewLine +
                "Nachricht: Automatischer Neustart des Dienstes eingeleitet.";

            Assert.Equal(expected, fakeDialogs.LastCopiedText);
        }
        finally
        {
            if (File.Exists(tempSettingsPath)) File.Delete(tempSettingsPath);
        }
    }

    [Fact]
    public async Task MultiTab_DragAndDrop_DirectOpen_TabIsolation_AndDefaultProfilePersistence()
    {
        var tempSettingsPath = Path.Combine(Path.GetTempPath(), $"rxlog_tabs_{Guid.NewGuid():N}.json");
        var customSemiLog = Path.Combine(Path.GetTempPath(), $"rxlog_semi_{Guid.NewGuid():N}.log");
        try
        {
            var standardSample = Path.Combine(AppContext.BaseDirectory, "samples", "sample-standard-nlog.log");
            var jsonSample = Path.Combine(AppContext.BaseDirectory, "samples", "sample-json-nlog.jsonl");

            var fakeDialogs = new FakeDialogService();
            var settingsService = new SettingsService(tempSettingsPath);
            var vm = new MainViewModel(new LogFileService(), settingsService, fakeDialogs);

            // 1. Drop TWO files at once -> opens directly in 2 tabs WITHOUT popping up Import Dialog!
            await vm.HandleFilesDropAsync(new[] { standardSample, jsonSample });
            Assert.Equal(0, fakeDialogs.ImportDialogCallCount);
            Assert.Equal(2, vm.Documents.Count);
            Assert.Equal(20, vm.Documents[0].TotalEntriesCount);
            Assert.Equal(5, vm.Documents[1].TotalEntriesCount);
            Assert.Same(vm.Documents[1], vm.ActiveDocument);

            // 2. Dropping an already-open file activates its existing tab instead of duplicating
            await vm.HandleFilesDropAsync(new[] { standardSample });
            Assert.Equal(2, vm.Documents.Count);
            Assert.Same(vm.Documents[0], vm.ActiveDocument);

            // 3. Per-tab filter isolation: filtering Tab 1 does not affect Tab 2
            vm.Documents[0].MessageFilterText = "Startup Server";
            await vm.Documents[0].ApplyFiltersAndSearchAsync(immediate: true);
            Assert.Equal(4, vm.Documents[0].FilteredEntriesCount);
            Assert.Equal(5, vm.Documents[1].FilteredEntriesCount);

            // 4. Tab navigation & closing
            vm.SwitchTab(+1);
            Assert.Same(vm.Documents[1], vm.ActiveDocument);
            vm.CloseOtherTabs(vm.Documents[0]);
            Assert.Single(vm.Documents);
            Assert.Same(vm.Documents[0], vm.ActiveDocument);

            // 5. Save custom Semicolon profile as Default & verify next session automatically uses it on drop
            vm.SaveImportProfile(new SavedImportProfile
            {
                Name = "Firmen-Semikolon",
                PresetId = "semicolon",
                EncodingName = "Auto (UTF-8)",
                SkipEmptyLines = true
            }, makeDefault: true);

            await File.WriteAllLinesAsync(customSemiLog, new[]
            {
                "2026-12-05 10:00:00;INFO;Company.App;Hello from custom default",
                "2026-12-05 10:00:01;ERROR;Company.App;Boom"
            });

            var vmSession2 = new MainViewModel(new LogFileService(), settingsService, fakeDialogs);
            Assert.Equal("Firmen-Semikolon", vmSession2.DefaultProfileName);
            await vmSession2.HandleFilesDropAsync(new[] { customSemiLog });

            Assert.Single(vmSession2.Documents);
            Assert.Equal(2, vmSession2.Documents[0].TotalEntriesCount);
            Assert.Equal("Company.App", vmSession2.Documents[0].FilteredEntries[0].Logger);
            Assert.Equal(LogLevel.Error, vmSession2.Documents[0].FilteredEntries[1].Level);
        }
        finally
        {
            if (File.Exists(tempSettingsPath)) File.Delete(tempSettingsPath);
            if (File.Exists(customSemiLog)) File.Delete(customSemiLog);
        }
    }

    [Fact]
    public void ThemePreference_IsPersistedAcrossSessions()
    {
        var tempSettingsPath = Path.Combine(Path.GetTempPath(), $"rxlog_theme_{Guid.NewGuid():N}.json");
        try
        {
            var settingsService = new SettingsService(tempSettingsPath);
            var vm1 = new MainViewModel(new LogFileService(), settingsService, new FakeDialogService());
            Assert.False(vm1.IsDarkMode);

            vm1.IsDarkMode = true;
            Assert.True(ThemeService.IsDarkMode);

            var vm2 = new MainViewModel(new LogFileService(), settingsService, new FakeDialogService());
            Assert.True(vm2.IsDarkMode);

            vm2.IsDarkMode = false;
            Assert.False(ThemeService.IsDarkMode);
        }
        finally
        {
            if (File.Exists(tempSettingsPath)) File.Delete(tempSettingsPath);
        }
    }

    [Fact]
    public async Task CustomRegexProfile_SavedInImportDialog_PersistsImmediately_AppearsInSettings_AndOpensXLogDirectly()
    {
        var tempSettingsPath = Path.Combine(Path.GetTempPath(), $"rxlog_xlog_profile_{Guid.NewGuid():N}.json");
        var tempXlogPath = Path.Combine(Path.GetTempPath(), $"rxlog_sample_{Guid.NewGuid():N}.xlog");
        try
        {
            await File.WriteAllLinesAsync(tempXlogPath, new[]
            {
                "[2026-12-09 07:30:01] <ERROR> (XLog.Engine) :: Disk threshold reached",
                "   Detail: Volume C: 98% full",
                "[2026-12-09 07:30:05] <INFO> (XLog.Engine) :: Cleanup completed"
            });

            var settingsService = new SettingsService(tempSettingsPath);
            var settings = settingsService.Load();
            var fileService = new LogFileService();

            // 1. User configures a Custom Regex in ImportDialogViewModel, names it, and marks it ★ Als Standard
            var importVm = new ImportDialogViewModel(
                tempXlogPath,
                settings,
                fileService,
                onSettingsChanged: () => settingsService.Save(settings));

            await importVm.LoadSampleAsync();
            importVm.SelectedPreset = LogPatternPreset.FindById("custom-regex");
            importVm.CustomPattern = @"^\[(?<timestamp>[^\]]+)\]\s+<(?<level>[^>]+)>\s+\((?<logger>[^)]+)\)\s+::\s+(?<message>.*)$";
            importVm.ProfileNameInput = "Mein XLog Profil";

            Assert.False(importVm.HasValidationError);
            Assert.Equal(2, importVm.PreviewTableEntries.Count);

            // Click "★ Als Standard" -> must persist immediately to settings.json (even without clicking Import!)
            Assert.True(importVm.SetSelectedProfileAsDefaultCommand.CanExecute(null));
            importVm.SetSelectedProfileAsDefaultCommand.Execute(null);

            // 2. Verify a fresh MainViewModel (Settings menu) immediately sees the saved profile as ★ Default
            var fakeDialogs = new FakeDialogService();
            var mainVm = new MainViewModel(fileService, settingsService, fakeDialogs);

            Assert.Contains(mainVm.SavedImportProfiles, p => p.Name == "Mein XLog Profil" && p.IsDefault);
            Assert.Equal("Mein XLog Profil", mainVm.DefaultProfileName);

            // 3. Opening the .xlog file directly (without Import Dialog) uses the saved Custom Regex Default profile
            Assert.False(mainVm.AlwaysShowImportDialog);
            await mainVm.OpenFilesAsync(new[] { tempXlogPath }, forceImportDialog: false);

            Assert.Equal(0, fakeDialogs.ImportDialogCallCount);
            Assert.Single(mainVm.Documents);
            var doc = mainVm.Documents[0];
            Assert.Equal(2, doc.TotalEntriesCount);
            Assert.Equal(LogLevel.Error, doc.FilteredEntries[0].Level);
            Assert.Equal("XLog.Engine", doc.FilteredEntries[0].Logger);
            Assert.Equal("Disk threshold reached", doc.FilteredEntries[0].Message);
            Assert.Contains("Volume C: 98% full", doc.FilteredEntries[0].Details);
            Assert.Equal(LogLevel.Info, doc.FilteredEntries[1].Level);
        }
        finally
        {
            if (File.Exists(tempSettingsPath)) File.Delete(tempSettingsPath);
            if (File.Exists(tempXlogPath)) File.Delete(tempXlogPath);
        }
    }
}
