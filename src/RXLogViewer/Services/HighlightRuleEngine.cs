using System.Text.RegularExpressions;
using RXLogViewer.Models;

namespace RXLogViewer.Services;

/// <summary>
/// Evaluates automatic row highlight rules cleanly and efficiently against log entries.
/// </summary>
public sealed class HighlightRuleEngine
{
    private readonly List<CompiledRule> _compiledRules = new();

    public HighlightRuleEngine(IEnumerable<HighlightRule> rules)
    {
        foreach (var rule in rules)
        {
            if (!rule.IsEnabled || string.IsNullOrWhiteSpace(rule.Pattern))
            {
                continue;
            }

            Regex? compiledRegex = null;
            if (rule.MatchMode == HighlightMatchMode.Regex)
            {
                try
                {
                    var options = RegexOptions.Compiled | RegexOptions.CultureInvariant;
                    if (!rule.CaseSensitive)
                    {
                        options |= RegexOptions.IgnoreCase;
                    }

                    compiledRegex = new Regex(rule.Pattern, options, TimeSpan.FromMilliseconds(250));
                }
                catch
                {
                    // Skip invalid regex rules gracefully without interrupting UI
                    continue;
                }
            }

            _compiledRules.Add(new CompiledRule(rule, compiledRegex));
        }
    }

    public (string? BackgroundHex, string? ForegroundHex) Evaluate(LogEntry entry)
    {
        foreach (var compiled in _compiledRules)
        {
            if (IsMatch(compiled, entry))
            {
                return (compiled.Rule.BackgroundHex, compiled.Rule.ForegroundHex);
            }
        }

        return (null, null);
    }

    public void ApplyToEntries(IEnumerable<LogEntry> entries)
    {
        foreach (var entry in entries)
        {
            var (bg, fg) = Evaluate(entry);
            entry.HighlightBackgroundHex = bg;
            entry.HighlightForegroundHex = fg;
        }
    }

    private static bool IsMatch(CompiledRule compiled, LogEntry entry)
    {
        var rule = compiled.Rule;
        var fieldValue = entry.GetFieldValue(rule.TargetField);
        if (string.IsNullOrEmpty(fieldValue))
        {
            return false;
        }

        var comparison = rule.CaseSensitive
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;

        return rule.MatchMode switch
        {
            HighlightMatchMode.Contains => fieldValue.Contains(rule.Pattern, comparison),
            HighlightMatchMode.Equals => string.Equals(fieldValue.Trim(), rule.Pattern.Trim(), comparison),
            HighlightMatchMode.StartsWith => fieldValue.StartsWith(rule.Pattern, comparison),
            HighlightMatchMode.Regex => compiled.Regex is not null && SafeRegexMatch(compiled.Regex, fieldValue),
            _ => false
        };
    }

    private static bool SafeRegexMatch(Regex regex, string input)
    {
        try
        {
            return regex.IsMatch(input);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private sealed record CompiledRule(HighlightRule Rule, Regex? Regex);
}
