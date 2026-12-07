using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using RXLogViewer.Converters;
using RXLogViewer.Models;
using RXLogViewer.ViewModels;

namespace RXLogViewer.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.ScrollToEntryRequested += OnScrollToEntryRequested;
        _viewModel.VisualRefreshRequested += OnVisualRefreshRequested;
        _viewModel.ActiveDocumentChanged += OnActiveDocumentChanged;
    }

    private void OnScrollToEntryRequested(LogEntry entry)
    {
        LogDataGrid.UpdateLayout();
        LogDataGrid.ScrollIntoView(entry);
    }

    private void OnVisualRefreshRequested()
    {
        LogDataGrid.Items.Refresh();
    }

    private void OnActiveDocumentChanged(LogDocumentViewModel? activeDoc)
    {
        if (activeDoc?.SelectedEntry is not null)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (ReferenceEquals(_viewModel.ActiveDocument, activeDoc) && activeDoc.SelectedEntry is not null)
                {
                    LogDataGrid.UpdateLayout();
                    LogDataGrid.ScrollIntoView(activeDoc.SelectedEntry);
                }
            });
        }
    }

    private void LogDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_viewModel.ActiveDocument is null) return;
        var selected = LogDataGrid.SelectedItems.OfType<LogEntry>().ToList();
        _viewModel.ActiveDocument.UpdateSelectedEntries(selected);
    }

    private void LogDataGrid_CopyCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        var doc = _viewModel.ActiveDocument;
        e.CanExecute = doc is not null && (LogDataGrid.SelectedItems.Count > 0 || doc.SelectedEntry is not null);
        e.Handled = true;
    }

    private async void LogDataGrid_CopyExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        e.Handled = true;
        if (_viewModel.ActiveDocument is not null)
        {
            await _viewModel.ActiveDocument.CopySelectedEntriesAsync();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && _viewModel.HasOpenDocuments)
        {
            SearchTextBox.Focus();
            SearchTextBox.SelectAll();
            e.Handled = true;
        }
    }

    private void SearchTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        var doc = _viewModel.ActiveDocument;
        if (doc is null) return;

        if (e.Key == Key.Enter)
        {
            doc.NavigateSearchMatch(forward: Keyboard.Modifiers != ModifierKeys.Shift);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            doc.SearchText = string.Empty;
            e.Handled = true;
        }
    }

    private void FilterControl_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is UIElement element && !element.IsKeyboardFocusWithin)
        {
            if (sender is TextBox tb)
            {
                tb.Focus();
            }
        }
    }

    private void TabHeader_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Middle-click on any tab header closes that tab cleanly
        if (e.ChangedButton == MouseButton.Middle &&
            sender is FrameworkElement { DataContext: LogDocumentViewModel doc })
        {
            _viewModel.CloseTab(doc);
            e.Handled = true;
        }
    }

    private void BookmarkMenuItem_Click(object sender, RoutedEventArgs e)
    {
        BookmarksPopupToggle.IsChecked = false;
    }

    private void SettingsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopupToggle.IsChecked = false;
    }

    private void CloseTimestampPopup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ToggleButton toggle })
        {
            toggle.IsChecked = false;
        }
    }

    // Tunneling Drag & Drop handlers: work everywhere across the editor (including over DataGrid & DetailTextBox)
    private void Window_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        var files = (e.Data.GetData(DataFormats.FileDrop) as string[])
            ?.Where(File.Exists)
            .ToArray() ?? Array.Empty<string>();

        if (files.Length > 0)
        {
            e.Effects = DragDropEffects.Copy;
            DropOverlayTitle.Text = files.Length == 1
                ? $"„{Path.GetFileName(files[0])}“ hier ablegen"
                : $"{files.Length} Logdateien hier ablegen";
            DropOverlaySubtitle.Text = _viewModel.AlwaysShowImportDialog
                ? "Öffnet den Import-Dialog mit Live-Vorschau"
                : $"Wird direkt in {(files.Length == 1 ? "einem neuen Tab" : $"{files.Length} Tabs")} geöffnet (Standard: {_viewModel.DefaultProfileName})";
            DropOverlay.Visibility = Visibility.Visible;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void Window_PreviewDragLeave(object sender, DragEventArgs e)
    {
        // Only hide overlay when pointer actually leaves the window bounds (prevents child-crossing flicker)
        var pos = e.GetPosition(this);
        if (pos.X <= 0 || pos.Y <= 0 || pos.X >= ActualWidth || pos.Y >= ActualHeight)
        {
            DropOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private async void Window_PreviewDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;

        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        e.Handled = true;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            await _viewModel.HandleFilesDropAsync(files);
        }
    }

    private void LogDataGrid_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var doc = _viewModel.ActiveDocument;
        var source = e.OriginalSource as DependencyObject;
        var row = FindVisualParent<DataGridRow>(source);
        if (doc is null || row?.Item is not LogEntry entry)
        {
            e.Handled = true;
            return;
        }

        var isPartOfMultiSelection = LogDataGrid.SelectedItems.Count > 1 && LogDataGrid.SelectedItems.Contains(entry);
        if (!isPartOfMultiSelection)
        {
            LogDataGrid.SelectedItems.Clear();
            LogDataGrid.SelectedItem = entry;
            doc.SelectedEntry = entry;
        }

        var selectedCount = LogDataGrid.SelectedItems.Count;
        var cell = FindVisualParent<DataGridCell>(source);
        var (field, fieldLabel, cellValue, preferExactMatch) = ResolveClickedCellInfo(cell, entry);

        var menu = new ContextMenu();

        // 0. Structured Copy
        var copySelectedHeader = selectedCount > 1
            ? $"📋 {selectedCount} markierte Zeilen strukturiert kopieren (Strg+C)"
            : "📋 Zeile strukturiert kopieren (Strg+C)";
        var copyStructuredItem = new MenuItem { Header = copySelectedHeader };
        copyStructuredItem.Click += async (_, _) => await doc.CopySelectedEntriesAsync();
        menu.Items.Add(copyStructuredItem);

        // 1. Bookmark toggle
        var bookmarkItem = new MenuItem
        {
            Header = entry.IsBookmarked
                ? "☆ Bookmark entfernen (Strg+B)"
                : "★ Bookmark setzen (Strg+B)"
        };
        bookmarkItem.Click += (_, _) => doc.ToggleBookmark(entry);
        menu.Items.Add(bookmarkItem);

        // 2. Jump to next / previous occurrence
        if (!string.IsNullOrWhiteSpace(cellValue))
        {
            var shortVal = Truncate(cellValue, 42);
            menu.Items.Add(new Separator());

            var jumpNextItem = new MenuItem
            {
                Header = $"⬇ Zum nächsten Vorkommen springen ({fieldLabel}: „{shortVal}“)"
            };
            jumpNextItem.Click += (_, _) => doc.JumpToOccurrence(field, cellValue, forward: true, exactMatch: preferExactMatch);
            menu.Items.Add(jumpNextItem);

            var jumpPrevItem = new MenuItem
            {
                Header = $"⬆ Zum vorherigen Vorkommen springen ({fieldLabel}: „{shortVal}“)"
            };
            jumpPrevItem.Click += (_, _) => doc.JumpToOccurrence(field, cellValue, forward: false, exactMatch: preferExactMatch);
            menu.Items.Add(jumpPrevItem);

            menu.Items.Add(new Separator());

            // 3. Quick-highlight across all tabs
            var highlightParent = new MenuItem
            {
                Header = $"🎨 Alle Zeilen mit diesem Wert markieren ({fieldLabel}: „{shortVal}“)"
            };

            var quickMatchMode = preferExactMatch ? HighlightMatchMode.Equals : HighlightMatchMode.Contains;
            foreach (var swatch in HighlightColorPalette.Swatches)
            {
                var swatchItem = CreateColorMenuItem(swatch);
                swatchItem.Click += async (_, _) =>
                    await _viewModel.AddQuickHighlightRuleAsync(field, cellValue, swatch, quickMatchMode);
                highlightParent.Items.Add(swatchItem);
            }

            highlightParent.Items.Add(new Separator());
            var customRuleItem = new MenuItem { Header = "⚙ Als Markierungsregel anpassen…" };
            customRuleItem.Click += (_, _) => _viewModel.OpenHighlightRulesDialog(new HighlightRule
            {
                Name = $"{fieldLabel}: {Truncate(cellValue, 28)}",
                TargetField = field,
                MatchMode = quickMatchMode,
                Pattern = cellValue,
                BackgroundHex = "#FECACA",
                ForegroundHex = "#7F1D1D",
                IsEnabled = true
            });
            highlightParent.Items.Add(customRuleItem);
            menu.Items.Add(highlightParent);

            // 4. Filter by clicked value
            var filterItem = new MenuItem
            {
                Header = $"🔍 Nach diesem Wert filtern ({fieldLabel})"
            };
            filterItem.Click += (_, _) => doc.ApplyColumnFilterFromValue(field, cellValue);
            menu.Items.Add(filterItem);
        }

        // 5. Additional copy actions
        menu.Items.Add(new Separator());
        if (!string.IsNullOrWhiteSpace(cellValue))
        {
            var copyCellItem = new MenuItem { Header = $"📋 Feldwert kopieren ({fieldLabel})" };
            copyCellItem.Click += (_, _) => SafeCopy(cellValue);
            menu.Items.Add(copyCellItem);
        }

        var copyFullItem = new MenuItem { Header = "📋 Vollständige Systemmeldung kopieren" };
        copyFullItem.Click += (_, _) => SafeCopy(entry.FullSystemMessage);
        menu.Items.Add(copyFullItem);

        LogDataGrid.ContextMenu = menu;
    }

    private void DetailTextBox_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var doc = _viewModel.ActiveDocument;
        var selectedText = DetailTextBox.SelectedText?.Trim();
        var menu = new ContextMenu();

        if (doc is not null && !string.IsNullOrWhiteSpace(selectedText))
        {
            var shortText = Truncate(selectedText.Replace("\r", " ").Replace("\n", " "), 42);

            var jumpNextItem = new MenuItem
            {
                Header = $"⬇ Zum nächsten Vorkommen von „{shortText}“ springen"
            };
            jumpNextItem.Click += (_, _) =>
                doc.JumpToOccurrence(HighlightTargetField.Any, selectedText, forward: true, exactMatch: false);
            menu.Items.Add(jumpNextItem);

            var jumpPrevItem = new MenuItem
            {
                Header = $"⬆ Zum vorherigen Vorkommen von „{shortText}“ springen"
            };
            jumpPrevItem.Click += (_, _) =>
                doc.JumpToOccurrence(HighlightTargetField.Any, selectedText, forward: false, exactMatch: false);
            menu.Items.Add(jumpPrevItem);

            menu.Items.Add(new Separator());

            var highlightSub = new MenuItem
            {
                Header = $"🎨 Alle Zeilen mit „{shortText}“ markieren"
            };
            foreach (var swatch in HighlightColorPalette.Swatches)
            {
                var swatchItem = CreateColorMenuItem(swatch);
                swatchItem.Click += async (_, _) =>
                    await _viewModel.AddQuickHighlightRuleAsync(HighlightTargetField.Any, selectedText, swatch, HighlightMatchMode.Contains);
                highlightSub.Items.Add(swatchItem);
            }

            highlightSub.Items.Add(new Separator());
            var customRuleItem = new MenuItem { Header = "⚙ Als Markierungsregel anpassen…" };
            customRuleItem.Click += (_, _) => _viewModel.OpenHighlightRulesDialog(new HighlightRule
            {
                Name = $"Text: {Truncate(selectedText, 28)}",
                TargetField = HighlightTargetField.Any,
                MatchMode = HighlightMatchMode.Contains,
                Pattern = selectedText,
                BackgroundHex = "#FEF08A",
                ForegroundHex = "#713F12",
                IsEnabled = true
            });
            highlightSub.Items.Add(customRuleItem);
            menu.Items.Add(highlightSub);

            var searchItem = new MenuItem { Header = $"🔎 „{shortText}“ in Volltextsuche übernehmen" };
            searchItem.Click += (_, _) => doc.SearchText = selectedText;
            menu.Items.Add(searchItem);

            menu.Items.Add(new Separator());
            var copySelItem = new MenuItem { Header = "📋 Markierten Text kopieren" };
            copySelItem.Click += (_, _) => SafeCopy(selectedText);
            menu.Items.Add(copySelItem);
        }

        var copyAllItem = new MenuItem { Header = "📋 Gesamte Systemmeldung kopieren" };
        copyAllItem.Click += (_, _) => SafeCopy(DetailTextBox.Text);
        menu.Items.Add(copyAllItem);

        var selectAllItem = new MenuItem { Header = "Alles markieren" };
        selectAllItem.Click += (_, _) => DetailTextBox.SelectAll();
        menu.Items.Add(selectAllItem);

        DetailTextBox.ContextMenu = menu;
    }

    private static (HighlightTargetField Field, string FieldLabel, string Value, bool PreferExactMatch) ResolveClickedCellInfo(
        DataGridCell? cell,
        LogEntry entry)
    {
        var sortMember = cell?.Column?.SortMemberPath ?? string.Empty;
        return sortMember switch
        {
            "TimestampText" => (HighlightTargetField.Timestamp, "Zeitstempel", entry.TimestampText, true),
            "Level" => (HighlightTargetField.Level, "Level / Status", entry.LevelText, true),
            "Logger" => (HighlightTargetField.Logger, "Logger / Quelle", entry.Logger, true),
            "Message" => (HighlightTargetField.Message, "Nachricht", entry.Message, false),
            "DetailsPreview" => (HighlightTargetField.SystemMessage, "Systemmeldung", string.IsNullOrWhiteSpace(entry.Details) ? entry.Message : entry.Details, false),
            _ => (HighlightTargetField.Message, "Nachricht", entry.Message, false)
        };
    }

    private static MenuItem CreateColorMenuItem(HighlightColorSwatch swatch)
    {
        var icon = new Border
        {
            Width = 14,
            Height = 14,
            CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(1),
            BorderBrush = BrushCache.GetBrush("#94A3B8"),
            Background = BrushCache.GetBrush(swatch.BackgroundHex)
        };

        return new MenuItem
        {
            Header = swatch.Name,
            Icon = icon
        };
    }

    private void SafeCopy(string text)
    {
        try
        {
            Clipboard.SetText(text);
            if (_viewModel.ActiveDocument is not null)
            {
                _viewModel.ActiveDocument.TransientStatusMessage = "In die Zwischenablage kopiert.";
            }
        }
        catch
        {
            // Ignore clipboard contention
        }
    }

    private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        var current = child;
        while (current is not null)
        {
            if (current is T match) return match;
            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private static string Truncate(string value, int maxLen)
        => value.Length <= maxLen ? value : value[..(maxLen - 1)] + "…";

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.ScrollToEntryRequested -= OnScrollToEntryRequested;
        _viewModel.VisualRefreshRequested -= OnVisualRefreshRequested;
        _viewModel.ActiveDocumentChanged -= OnActiveDocumentChanged;
        base.OnClosed(e);
    }
}
