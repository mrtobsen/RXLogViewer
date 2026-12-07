using RXLogViewer.Models;

namespace RXLogViewer.Services;

public interface IDialogService
{
    IReadOnlyList<string> ShowOpenFilesDialog(string? initialDirectory);
    ImportConfiguration? ShowImportDialog(string filePath, UserSettings settings);
    List<HighlightRule>? ShowHighlightRulesDialog(IReadOnlyList<HighlightRule> currentRules, HighlightRule? initialDraft = null);
    void ShowError(string title, string message);
    void CopyToClipboard(string text);
}
