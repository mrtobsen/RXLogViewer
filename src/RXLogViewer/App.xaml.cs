using System.IO;
using System.Windows;
using RXLogViewer.Services;
using RXLogViewer.ViewModels;
using RXLogViewer.Views;

namespace RXLogViewer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(
                $"Ein unerwarteter Fehler ist aufgetreten:\n\n{args.Exception.Message}",
                "RX Log Viewer — Fehler",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        var fileService = new LogFileService();
        var settingsService = new SettingsService();
        var dialogService = new DialogService(fileService, settingsService);

        var mainViewModel = new MainViewModel(fileService, settingsService, dialogService);
        var mainWindow = new MainWindow(mainViewModel);

        MainWindow = mainWindow;
        mainWindow.Show();

        // Open any log file(s) passed via command-line arguments (or dragged onto the .exe) directly as tabs
        var existingFiles = e.Args.Where(File.Exists).ToList();
        if (existingFiles.Count > 0)
        {
            _ = mainViewModel.HandleFilesDropAsync(existingFiles);
        }
    }
}
