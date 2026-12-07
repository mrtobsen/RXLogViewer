using System.Text;
using System.Text.RegularExpressions;

namespace RXLogViewer.Services;

/// <summary>
/// Converts NLog layout strings such as "${longdate}|${level:uppercase=true}|${logger}|${message}"
/// into a compiled regular expression with named capture groups.
/// </summary>
public static class NLogLayoutConverter
{
    public static string ConvertToRegexPattern(string nlogLayout)
    {
        if (string.IsNullOrWhiteSpace(nlogLayout))
        {
            throw new ArgumentException("Das NLog-Layout darf nicht leer sein.", nameof(nlogLayout));
        }

        var tokens = Tokenize(nlogLayout);
        var sb = new StringBuilder();
        sb.Append('^');

        var usedGroupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.IsLiteral)
            {
                sb.Append(Regex.Escape(token.Text));
                continue;
            }

            // Special handling for ${onexception:...}
            if (token.Name.Equals("onexception", StringComparison.OrdinalIgnoreCase))
            {
                var inner = token.RawArguments;
                if (!string.IsNullOrEmpty(inner))
                {
                    var innerPattern = ConvertInnerFragment(inner, usedGroupNames, nextLiteral: i + 1 < tokens.Count && tokens[i + 1].IsLiteral ? tokens[i + 1].Text : null);
                    sb.Append("(?:").Append(innerPattern).Append(")?");
                }
                continue;
            }

            var nextLiteral = i + 1 < tokens.Count && tokens[i + 1].IsLiteral ? tokens[i + 1].Text : null;
            var isLast = i == tokens.Count - 1 || (i == tokens.Count - 2 && tokens[i + 1].Name.Equals("onexception", StringComparison.OrdinalIgnoreCase));

            sb.Append(MapRendererToRegex(token.Name, usedGroupNames, nextLiteral, isLast));
        }

        sb.Append('$');
        return sb.ToString();
    }

    private static string ConvertInnerFragment(string fragment, HashSet<string> usedGroupNames, string? nextLiteral)
    {
        var innerTokens = Tokenize(fragment);
        var sb = new StringBuilder();
        for (var i = 0; i < innerTokens.Count; i++)
        {
            var tok = innerTokens[i];
            if (tok.IsLiteral)
            {
                sb.Append(Regex.Escape(tok.Text));
            }
            else
            {
                var lookahead = i + 1 < innerTokens.Count && innerTokens[i + 1].IsLiteral
                    ? innerTokens[i + 1].Text
                    : nextLiteral;
                sb.Append(MapRendererToRegex(tok.Name, usedGroupNames, lookahead, isLast: i == innerTokens.Count - 1));
            }
        }
        return sb.ToString();
    }

    private static string MapRendererToRegex(string rendererName, HashSet<string> usedGroups, string? nextLiteral, bool isLast)
    {
        var normalized = rendererName.Trim().ToLowerInvariant();

        string groupName;
        string body;

        switch (normalized)
        {
            case "longdate":
                groupName = "timestamp";
                body = @"\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2}(?:[.,]\d+)?";
                break;

            case "shortdate":
                groupName = "timestamp";
                body = @"\d{4}-\d{2}-\d{2}";
                break;

            case "date":
                groupName = "timestamp";
                body = @"\d{4}[-/.]\d{2}[-/.]\d{2}(?:[\sT]\d{2}:\d{2}:\d{2}(?:[.,]\d+)?(?:Z|[+-]\d{2}:?\d{2})?)?";
                break;

            case "time":
                groupName = "timestamp";
                body = @"\d{2}:\d{2}:\d{2}(?:[.,]\d+)?";
                break;

            case "level":
                groupName = "level";
                body = @"\s*(?:TRACE|DEBUG|INFO|INFORMATION|WARN|WARNING|ERROR|FATAL|CRITICAL|OFF|TRC|DBG|INF|WRN|ERR|FTL)\s*";
                break;

            case "logger":
                groupName = "logger";
                body = BuildDelimitedValuePattern(nextLiteral, isLast);
                break;

            case "message":
                groupName = "message";
                body = isLast ? ".*" : BuildNonGreedyPattern(nextLiteral);
                break;

            case "exception":
                groupName = "exception";
                body = isLast ? ".*" : ".*?";
                break;

            case "threadid":
            case "processid":
                groupName = SanitizeGroupName(normalized);
                body = @"\d+";
                break;

            default:
                groupName = SanitizeGroupName(normalized);
                body = isLast ? ".*" : BuildDelimitedValuePattern(nextLiteral, isLast: false);
                break;
        }

        // Ensure unique regex group name in case a layout repeats a renderer
        var finalGroup = groupName;
        var suffix = 2;
        while (!usedGroups.Add(finalGroup))
        {
            finalGroup = $"{groupName}{suffix++}";
        }

        return $"(?<{finalGroup}>{body})";
    }

    private static string BuildDelimitedValuePattern(string? nextLiteral, bool isLast)
    {
        if (isLast || string.IsNullOrEmpty(nextLiteral))
        {
            return ".*?";
        }

        var firstChar = nextLiteral[0];
        if (firstChar is '|' or ';' or '\t' or ']' or ')' or '}')
        {
            return $"[^{Regex.Escape(firstChar.ToString())}\\r\\n]*?";
        }

        return ".*?";
    }

    private static string BuildNonGreedyPattern(string? nextLiteral)
    {
        if (!string.IsNullOrEmpty(nextLiteral) && nextLiteral[0] is '|' or ';' or '\t')
        {
            return $"[^{Regex.Escape(nextLiteral[0].ToString())}\\r\\n]*?";
        }

        return ".*?";
    }

    private static string SanitizeGroupName(string raw)
    {
        var sb = new StringBuilder();
        foreach (var ch in raw)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
        }

        var result = sb.ToString();
        if (result.Length == 0 || char.IsDigit(result[0]))
        {
            return "field_" + result;
        }

        return result;
    }

    private sealed record LayoutToken(bool IsLiteral, string Text, string Name, string RawArguments);

    private static List<LayoutToken> Tokenize(string layout)
    {
        var tokens = new List<LayoutToken>();
        var literal = new StringBuilder();
        var i = 0;

        while (i < layout.Length)
        {
            if (layout[i] == '$' && i + 1 < layout.Length && layout[i + 1] == '{')
            {
                if (literal.Length > 0)
                {
                    tokens.Add(new LayoutToken(true, literal.ToString(), string.Empty, string.Empty));
                    literal.Clear();
                }

                var start = i + 2;
                var depth = 1;
                var j = start;
                while (j < layout.Length && depth > 0)
                {
                    if (layout[j] == '$' && j + 1 < layout.Length && layout[j + 1] == '{')
                    {
                        depth++;
                        j += 2;
                        continue;
                    }

                    if (layout[j] == '}')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            break;
                        }
                    }

                    j++;
                }

                if (depth == 0)
                {
                    var content = layout[start..j];
                    var colonIdx = content.IndexOf(':');
                    var name = colonIdx >= 0 ? content[..colonIdx] : content;
                    var args = colonIdx >= 0 ? content[(colonIdx + 1)..] : string.Empty;
                    tokens.Add(new LayoutToken(false, layout[i..(j + 1)], name.Trim(), args));
                    i = j + 1;
                }
                else
                {
                    // Unclosed "${" — treat literally
                    literal.Append(layout[i]);
                    i++;
                }
            }
            else
            {
                literal.Append(layout[i]);
                i++;
            }
        }

        if (literal.Length > 0)
        {
            tokens.Add(new LayoutToken(true, literal.ToString(), string.Empty, string.Empty));
        }

        return tokens;
    }
}
