using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;

namespace RXLogViewer.Models;

public sealed class LogEntry : INotifyPropertyChanged
{
    private bool _isBookmarked;
    private string? _highlightBackgroundHex;
    private string? _highlightForegroundHex;
    private bool _isSearchMatch;
    private bool _isActiveSearchMatch;

    public int EntryNumber { get; set; }
    public int LineNumber { get; set; }
    public DateTime? Timestamp { get; set; }
    public string TimestampText { get; set; } = string.Empty;
    public LogLevel Level { get; set; } = LogLevel.Unknown;
    public string LevelText { get; set; } = string.Empty;
    public string Logger { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public string RawText { get; set; } = string.Empty;
    public Dictionary<string, string> ExtraFields { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Full readable system message displayed in the bottom detail box (message + multi-line details/exception + extra fields).
    /// </summary>
    public string FullSystemMessage
    {
        get
        {
            if (string.IsNullOrEmpty(Details) && ExtraFields.Count == 0)
            {
                return Message;
            }

            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(Message))
            {
                sb.AppendLine(Message);
            }

            if (!string.IsNullOrEmpty(Details))
            {
                if (sb.Length > 0)
                {
                    sb.AppendLine();
                }

                sb.Append(Details);
            }

            if (ExtraFields.Count > 0)
            {
                if (sb.Length > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine();
                }

                sb.AppendLine("--- Zusatzfelder ---");
                foreach (var kvp in ExtraFields)
                {
                    sb.Append(kvp.Key).Append(": ").AppendLine(kvp.Value);
                }
            }

            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>
    /// Compact single-line summary of Details/Exception shown in the DataGrid column.
    /// </summary>
    public string DetailsPreview
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Details))
            {
                if (ExtraFields.Count == 0)
                {
                    return string.Empty;
                }

                return string.Join(", ", ExtraFields.Select(k => $"{k.Key}={k.Value}"));
            }

            var firstLineBreak = Details.IndexOfAny(['\r', '\n']);
            if (firstLineBreak < 0)
            {
                return Details;
            }

            var extraLines = Details.Count(c => c == '\n');
            return $"{Details[..firstLineBreak]}  (+{extraLines} Zeilen)";
        }
    }

    public bool HasMultiLineDetails => !string.IsNullOrWhiteSpace(Details);

    public bool IsBookmarked
    {
        get => _isBookmarked;
        set
        {
            if (_isBookmarked != value)
            {
                _isBookmarked = value;
                OnPropertyChanged();
            }
        }
    }

    public string? HighlightBackgroundHex
    {
        get => _highlightBackgroundHex;
        set
        {
            if (!string.Equals(_highlightBackgroundHex, value, StringComparison.Ordinal))
            {
                _highlightBackgroundHex = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasCustomHighlight));
            }
        }
    }

    public string? HighlightForegroundHex
    {
        get => _highlightForegroundHex;
        set
        {
            if (!string.Equals(_highlightForegroundHex, value, StringComparison.Ordinal))
            {
                _highlightForegroundHex = value;
                OnPropertyChanged();
            }
        }
    }

    public bool HasCustomHighlight => !string.IsNullOrWhiteSpace(_highlightBackgroundHex);

    public bool IsSearchMatch
    {
        get => _isSearchMatch;
        set
        {
            if (_isSearchMatch != value)
            {
                _isSearchMatch = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsActiveSearchMatch
    {
        get => _isActiveSearchMatch;
        set
        {
            if (_isActiveSearchMatch != value)
            {
                _isActiveSearchMatch = value;
                OnPropertyChanged();
            }
        }
    }

    public string GetFieldValue(HighlightTargetField field) => field switch
    {
        HighlightTargetField.Timestamp => TimestampText,
        HighlightTargetField.Level => LevelText,
        HighlightTargetField.Logger => Logger,
        HighlightTargetField.Message => Message,
        HighlightTargetField.SystemMessage => FullSystemMessage,
        HighlightTargetField.Any => GetCombinedSearchText(),
        _ => string.Empty
    };

    public string GetCombinedSearchText()
    {
        var sb = new StringBuilder(TimestampText.Length + LevelText.Length + Logger.Length + Message.Length + Details.Length + 32);
        sb.Append(LineNumber).Append(' ')
          .Append(TimestampText).Append(' ')
          .Append(LevelText).Append(' ')
          .Append(Logger).Append(' ')
          .Append(Message);

        if (!string.IsNullOrEmpty(Details))
        {
            sb.Append('\n').Append(Details);
        }

        if (ExtraFields.Count > 0)
        {
            foreach (var kvp in ExtraFields)
            {
                sb.Append(' ').Append(kvp.Key).Append('=').Append(kvp.Value);
            }
        }

        return sb.ToString();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
