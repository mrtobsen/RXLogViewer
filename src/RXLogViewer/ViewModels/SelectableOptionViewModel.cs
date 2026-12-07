namespace RXLogViewer.ViewModels;

public sealed class SelectableOptionViewModel : ViewModelBase
{
    private bool _isSelected;
    private readonly Action? _onSelectionChanged;

    public SelectableOptionViewModel(string key, string displayName, bool isSelected, Action? onSelectionChanged = null, int count = 0)
    {
        Key = key;
        DisplayName = displayName;
        _isSelected = isSelected;
        _onSelectionChanged = onSelectionChanged;
        Count = count;
    }

    public string Key { get; }
    public string DisplayName { get; }
    public int Count { get; }

    public string LabelWithCount => Count > 0 ? $"{DisplayName} ({Count})" : DisplayName;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                _onSelectionChanged?.Invoke();
            }
        }
    }

    public void SetSelectedSilently(bool value)
    {
        SetProperty(ref _isSelected, value, nameof(IsSelected));
    }
}

public sealed record PreviewFieldViewModel(string FieldName, string Value, bool IsEmpty);
