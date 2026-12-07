using System.Collections.ObjectModel;
using RXLogViewer.Models;

namespace RXLogViewer.ViewModels;

public sealed record EnumChoice<TEnum>(TEnum Value, string DisplayName);

public sealed class HighlightRuleItemViewModel : ViewModelBase
{
    private bool _isEnabled;
    private string _name;
    private HighlightTargetField _targetField;
    private HighlightMatchMode _matchMode;
    private string _pattern;
    private bool _caseSensitive;
    private string _backgroundHex;
    private string _foregroundHex;

    public HighlightRuleItemViewModel(HighlightRule rule)
    {
        Id = rule.Id;
        _isEnabled = rule.IsEnabled;
        _name = rule.Name;
        _targetField = rule.TargetField;
        _matchMode = rule.MatchMode;
        _pattern = rule.Pattern;
        _caseSensitive = rule.CaseSensitive;
        _backgroundHex = rule.BackgroundHex;
        _foregroundHex = rule.ForegroundHex;
    }

    public Guid Id { get; }

    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetProperty(ref _isEnabled, value);
    }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public HighlightTargetField TargetField
    {
        get => _targetField;
        set
        {
            if (SetProperty(ref _targetField, value))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    public HighlightMatchMode MatchMode
    {
        get => _matchMode;
        set
        {
            if (SetProperty(ref _matchMode, value))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    public string Pattern
    {
        get => _pattern;
        set
        {
            if (SetProperty(ref _pattern, value))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    public bool CaseSensitive
    {
        get => _caseSensitive;
        set => SetProperty(ref _caseSensitive, value);
    }

    public string BackgroundHex
    {
        get => _backgroundHex;
        set => SetProperty(ref _backgroundHex, value);
    }

    public string ForegroundHex
    {
        get => _foregroundHex;
        set => SetProperty(ref _foregroundHex, value);
    }

    public string Summary =>
        $"{HighlightRule.GetFieldDisplayName(TargetField)} {HighlightRule.GetMatchModeDisplayName(MatchMode)} „{Pattern}“";

    public HighlightRule ToModel() => new()
    {
        Id = Id,
        IsEnabled = IsEnabled,
        Name = string.IsNullOrWhiteSpace(Name) ? Summary : Name.Trim(),
        TargetField = TargetField,
        MatchMode = MatchMode,
        Pattern = Pattern,
        CaseSensitive = CaseSensitive,
        BackgroundHex = BackgroundHex,
        ForegroundHex = ForegroundHex
    };
}

public sealed class HighlightRulesViewModel : ViewModelBase
{
    private HighlightRuleItemViewModel? _selectedRule;

    public HighlightRulesViewModel(IReadOnlyList<HighlightRule> existingRules, HighlightRule? initialDraft = null)
    {
        foreach (var rule in existingRules)
        {
            Rules.Add(new HighlightRuleItemViewModel(rule.Clone()));
        }

        if (initialDraft is not null)
        {
            var draftVm = new HighlightRuleItemViewModel(initialDraft.Clone());
            Rules.Insert(0, draftVm);
            _selectedRule = draftVm;
        }
        else
        {
            _selectedRule = Rules.FirstOrDefault();
        }

        FieldChoices = Enum.GetValues<HighlightTargetField>()
            .Select(f => new EnumChoice<HighlightTargetField>(f, HighlightRule.GetFieldDisplayName(f)))
            .ToList();

        MatchModeChoices = Enum.GetValues<HighlightMatchMode>()
            .Select(m => new EnumChoice<HighlightMatchMode>(m, HighlightRule.GetMatchModeDisplayName(m)))
            .ToList();

        ColorSwatches = HighlightColorPalette.Swatches;

        AddRuleCommand = new RelayCommand(AddRule);
        DeleteRuleCommand = new RelayCommand(DeleteSelectedRule, () => SelectedRule is not null);
        MoveUpCommand = new RelayCommand(MoveUp, CanMoveUp);
        MoveDownCommand = new RelayCommand(MoveDown, CanMoveDown);
        ApplySwatchCommand = new RelayCommand(param =>
        {
            if (SelectedRule is not null && param is HighlightColorSwatch swatch)
            {
                SelectedRule.BackgroundHex = swatch.BackgroundHex;
                SelectedRule.ForegroundHex = swatch.ForegroundHex;
            }
        });
        SaveCommand = new RelayCommand(() => RequestClose?.Invoke(true));
        CancelCommand = new RelayCommand(() => RequestClose?.Invoke(false));
    }

    public event Action<bool>? RequestClose;

    public ObservableCollection<HighlightRuleItemViewModel> Rules { get; } = new();
    public IReadOnlyList<EnumChoice<HighlightTargetField>> FieldChoices { get; }
    public IReadOnlyList<EnumChoice<HighlightMatchMode>> MatchModeChoices { get; }
    public IReadOnlyList<HighlightColorSwatch> ColorSwatches { get; }

    public RelayCommand AddRuleCommand { get; }
    public RelayCommand DeleteRuleCommand { get; }
    public RelayCommand MoveUpCommand { get; }
    public RelayCommand MoveDownCommand { get; }
    public RelayCommand ApplySwatchCommand { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand CancelCommand { get; }

    public HighlightRuleItemViewModel? SelectedRule
    {
        get => _selectedRule;
        set
        {
            if (SetProperty(ref _selectedRule, value))
            {
                DeleteRuleCommand.RaiseCanExecuteChanged();
                MoveUpCommand.RaiseCanExecuteChanged();
                MoveDownCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public List<HighlightRule> BuildResultRules()
        => Rules
            .Where(r => !string.IsNullOrWhiteSpace(r.Pattern))
            .Select(r => r.ToModel())
            .ToList();

    private void AddRule()
    {
        var newRule = new HighlightRule
        {
            Name = "Neue Markierungsregel",
            TargetField = HighlightTargetField.Level,
            MatchMode = HighlightMatchMode.Equals,
            Pattern = "DEBUG",
            BackgroundHex = "#FECACA",
            ForegroundHex = "#7F1D1D",
            IsEnabled = true
        };

        var vm = new HighlightRuleItemViewModel(newRule);
        Rules.Insert(0, vm);
        SelectedRule = vm;
    }

    private void DeleteSelectedRule()
    {
        if (SelectedRule is null)
        {
            return;
        }

        var idx = Rules.IndexOf(SelectedRule);
        Rules.Remove(SelectedRule);
        SelectedRule = Rules.Count > 0 ? Rules[Math.Min(idx, Rules.Count - 1)] : null;
    }

    private bool CanMoveUp() => SelectedRule is not null && Rules.IndexOf(SelectedRule) > 0;

    private void MoveUp()
    {
        if (!CanMoveUp() || SelectedRule is null) return;
        var idx = Rules.IndexOf(SelectedRule);
        Rules.Move(idx, idx - 1);
        MoveUpCommand.RaiseCanExecuteChanged();
        MoveDownCommand.RaiseCanExecuteChanged();
    }

    private bool CanMoveDown() => SelectedRule is not null && Rules.IndexOf(SelectedRule) >= 0 && Rules.IndexOf(SelectedRule) < Rules.Count - 1;

    private void MoveDown()
    {
        if (!CanMoveDown() || SelectedRule is null) return;
        var idx = Rules.IndexOf(SelectedRule);
        Rules.Move(idx, idx + 1);
        MoveUpCommand.RaiseCanExecuteChanged();
        MoveDownCommand.RaiseCanExecuteChanged();
    }
}
