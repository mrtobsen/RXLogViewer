using System.Windows;
using RXLogViewer.ViewModels;

namespace RXLogViewer.Views;

public partial class ImportDialogWindow : Window
{
    private readonly ImportDialogViewModel _viewModel;

    public ImportDialogWindow(ImportDialogViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.RequestClose += OnRequestClose;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await _viewModel.LoadSampleAsync();
    }

    private void OnRequestClose(bool confirmed)
    {
        DialogResult = confirmed;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.RequestClose -= OnRequestClose;
        base.OnClosed(e);
    }
}
