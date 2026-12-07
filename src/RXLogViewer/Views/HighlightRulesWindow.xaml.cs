using System.Windows;
using RXLogViewer.ViewModels;

namespace RXLogViewer.Views;

public partial class HighlightRulesWindow : Window
{
    private readonly HighlightRulesViewModel _viewModel;

    public HighlightRulesWindow(HighlightRulesViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.RequestClose += OnRequestClose;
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
