using System.Globalization;
using System.Text;
using DesktopSearch.Core.Models;

namespace DesktopSearch.Core.Search;

/// <summary>
/// Parses Everything-style quick search syntax into a unified SearchQuery.
/// Supports AND (space), OR (|), NOT (! or -), "quotes", wildcards (*, ?),
/// and inline prefixes: ext:, size:, dm:, dc:, path:, file:, folder:, regex:.
/// </summary>
public static class QueryParser
{
    public static SearchQuery Parse(string? input, SearchQuery? baseQuery = null)
    {
        var query = baseQuery ?? new SearchQuery();
        query.RawText = input?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(query.RawText))
            return query;

        var tokens = Tokenize(query.RawText);
        var currentAnd = new List<QueryTerm>();

        foreach (var rawToken in tokens)
        {
            if (rawToken == "|")
            {
                if (currentAnd.Count > 0)
                {
                    query.OrGroups.Add(new QueryTermGroup(currentAnd));
                    currentAnd = [];
                }
                continue;
            }

            bool isNegated = false;
            var token = rawToken;
            if (token.Length > 1 && (token[0] == '!' || token[0] == '-'))
            {
                isNegated = true;
                token = token[1..];
            }

            if (!isNegated && TryApplyModifier(token, query))
                continue;

            bool isExact = false;
            if (token.Length >= 2 && token[0] == '"' && token[^1] == '"')
            {
                isExact = true;
                token = token[1..^1];
            }

            if (string.IsNullOrEmpty(token))
                continue;

            bool matchPath = false;
            bool isRegex = query.UseRegex;

            if (token.StartsWith("path:", StringComparison.OrdinalIgnoreCase))
            {
                matchPath = true;
                token = token[5..];
            }
            else if (token.StartsWith("regex:", StringComparison.OrdinalIgnoreCase))
            {
                isRegex = true;
                token = token[6..];
            }

            if (string.IsNullOrEmpty(token))
                continue;

            bool isWildcard = !isRegex && (token.Contains('*') || token.Contains('?'));
            currentAnd.Add(new QueryTerm(token, isNegated, isExact, isWildcard, isRegex, matchPath));
        }

        if (currentAnd.Count > 0)
            query.OrGroups.Add(new QueryTermGroup(currentAnd));

        return query;
    }

    private static List<string> Tokenize(string input)
    {
        var tokens = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
                sb.Append(c);
            }
            else if (!inQuotes && char.IsWhiteSpace(c))
            {
                if (sb.Length > 0)
                {
                    tokens.Add(sb.ToString());
                    sb.Clear();
                }
            }
            else if (!inQuotes && c == '|')
            {
                if (sb.Length > 0)
                {
                    tokens.Add(sb.ToString());
                    sb.Clear();
                }
                tokens.Add("|");
            }
            else
            {
                sb.Append(c);
            }
        }

        if (sb.Length > 0)
            tokens.Add(sb.ToString());

        return tokens;
    }

    private static bool TryApplyModifier(string token, SearchQuery query)
    {
        if (token.Equals("file:", StringComparison.OrdinalIgnoreCase))
        {
            query.TypeFilter = EntryTypeFilter.FilesOnly;
            return true;
        }

        if (token.Equals("folder:", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("dir:", StringComparison.OrdinalIgnoreCase))
        {
            query.TypeFilter = EntryTypeFilter.FoldersOnly;
            return true;
        }

        if (token.StartsWith("ext:", StringComparison.OrdinalIgnoreCase))
        {
            var exts = token[4..].Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (exts.Length > 0)
            {
                query.Extensions ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var ext in exts)
                    query.Extensions.Add(ext.TrimStart('.'));
            }
            return true;
        }

        if (token.StartsWith("size:", StringComparison.OrdinalIgnoreCase))
        {
            return TryParseSizeFilter(token[5..], query);
        }

        if (token.StartsWith("dm:", StringComparison.OrdinalIgnoreCase))
        {
            return TryParseDateFilter(token[3..], isCreated: false, query);
        }

        if (token.StartsWith("dc:", StringComparison.OrdinalIgnoreCase))
        {
            return TryParseDateFilter(token[3..], isCreated: true, query);
        }

        return false;
    }

    private static bool TryParseSizeFilter(string expr, SearchQuery query)
    {
        if (string.IsNullOrWhiteSpace(expr))
            return false;

        int rangeIdx = expr.IndexOf("..", StringComparison.Ordinal);
        if (rangeIdx >= 0)
        {
            if (TryParseByteSize(expr[..rangeIdx], out long min))
                query.MinSizeBytes = min;
            if (TryParseByteSize(expr[(rangeIdx + 2)..], out long max))
                query.MaxSizeBytes = max;
            return true;
        }

        if (expr.StartsWith(">=", StringComparison.Ordinal) && TryParseByteSize(expr[2..], out long gte))
        {
            query.MinSizeBytes = gte;
            return true;
        }
        if (expr.StartsWith("<=", StringComparison.Ordinal) && TryParseByteSize(expr[2..], out long lte))
        {
            query.MaxSizeBytes = lte;
            return true;
        }
        if (expr.StartsWith('>') && TryParseByteSize(expr[1..], out long gt))
        {
            query.MinSizeBytes = gt + 1;
            return true;
        }
        if (expr.StartsWith('<') && TryParseByteSize(expr[1..], out long lt))
        {
            query.MaxSizeBytes = Math.Max(0, lt - 1);
            return true;
        }

        if (TryParseByteSize(expr, out long exact))
        {
            query.MinSizeBytes = exact;
            query.MaxSizeBytes = exact;
            return true;
        }

        return false;
    }

    public static bool TryParseByteSize(string text, out long bytes)
    {
        bytes = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        text = text.Trim();
        long multiplier = 1;

        if (text.EndsWith("gb", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 1024L * 1024L * 1024L;
            text = text[..^2];
        }
        else if (text.EndsWith("mb", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 1024L * 1024L;
            text = text[..^2];
        }
        else if (text.EndsWith("kb", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 1024L;
            text = text[..^2];
        }
        else if (text.EndsWith('b') || text.EndsWith('B'))
        {
            text = text[..^1];
        }

        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && value >= 0)
        {
            bytes = (long)(value * multiplier);
            return true;
        }

        return false;
    }

    private static bool TryParseDateFilter(string expr, bool isCreated, SearchQuery query)
    {
        var todayLocal = DateTime.Today;
        DateTime? after = null;
        DateTime? before = null;

        switch (expr.ToLowerInvariant())
        {
            case "today":
                after = todayLocal.ToUniversalTime();
                break;
            case "yesterday":
                after = todayLocal.AddDays(-1).ToUniversalTime();
                before = todayLocal.ToUniversalTime();
                break;
            case "thisweek":
                int diff = (7 + (todayLocal.DayOfWeek - DayOfWeek.Monday)) % 7;
                after = todayLocal.AddDays(-diff).ToUniversalTime();
                break;
            case "thismonth":
                after = new DateTime(todayLocal.Year, todayLocal.Month, 1).ToUniversalTime();
                break;
            default:
                if (expr.StartsWith('>') && DateTime.TryParse(expr[1..], CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var gtDate))
                    after = gtDate.ToUniversalTime();
                else if (expr.StartsWith('<') && DateTime.TryParse(expr[1..], CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var ltDate))
                    before = ltDate.ToUniversalTime();
                else if (DateTime.TryParse(expr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var eqDate))
                {
                    after = eqDate.Date.ToUniversalTime();
                    before = eqDate.Date.AddDays(1).ToUniversalTime();
                }
                else
                {
                    return false;
                }
                break;
        }

        if (isCreated)
        {
            if (after.HasValue) query.CreatedAfterUtc = after;
            if (before.HasValue) query.CreatedBeforeUtc = before;
        }
        else
        {
            if (after.HasValue) query.ModifiedAfterUtc = after;
            if (before.HasValue) query.ModifiedBeforeUtc = before;
        }

        return true;
    }
}
