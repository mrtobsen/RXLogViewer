using System.IO;
using System.Windows;
using Microsoft.Win32;
using RXLogViewer.Models;
using RXLogViewer.ViewModels;
using RXLogViewer.Views;

namespace RXLogViewer.Services;

public sealed class DialogService : IDialogService
{
    private readonly LogFileService _fileService;
    private readonly SettingsService _settingsService;

    public DialogService(LogFileService fileService, SettingsService settingsService)
    {
        _fileService = fileService;
        _settingsService = settingsService;
    }

    public IReadOnlyList<string> ShowOpenFilesDialog(string? initialDirectory)
    {
        var dialog = new OpenFileDialog
        {
            Title = "NLog-Datei(en) öffnen",
            Filter = "Log-Dateien (*.log;*.xlog;*.txt;*.jsonl;*.json;*.csv)|*.log;*.xlog;*.txt;*.jsonl;*.json;*.csv|XLog-Dateien (*.xlog)|*.xlog|Alle Dateien (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = true
        };

        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        return dialog.ShowDialog(Application.Current?.MainWindow) == true
            ? dialog.FileNames
            : Array.Empty<string>();
    }

    public ImportConfiguration? ShowImportDialog(string filePath, UserSettings settings)
    {
        var vm = new ImportDialogViewModel(
            filePath,
            settings,
            _fileService,
            onSettingsChanged: () => _settingsService.Save(settings));

        var window = new ImportDialogWindow(vm)
        {
            Owner = Application.Current?.MainWindow
        };

        if (window.ShowDialog() == true)
        {
            vm.CommitProfileChangesToSettings();
            return vm.BuildConfiguration();
        }

        return null;
    }

    public List<HighlightRule>? ShowHighlightRulesDialog(IReadOnlyList<HighlightRule> currentRules, HighlightRule? initialDraft = null)
    {
        var vm = new HighlightRulesViewModel(currentRules, initialDraft);
        var window = new HighlightRulesWindow(vm)
        {
            Owner = Application.Current?.MainWindow
        };

        return window.ShowDialog() == true ? vm.BuildResultRules() : null;
    }

    public void ShowError(string title, string message)
    {
        MessageBox.Show(
            Application.Current?.MainWindow,
            message,
            title,
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    public void CopyToClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch
        {
            // Ignore transient clipboard lock exceptions on Windows
        }
    }
}
