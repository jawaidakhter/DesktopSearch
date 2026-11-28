using System.Diagnostics;
using System.IO.Enumeration;
using System.Text.RegularExpressions;
using DesktopSearch.Core.Models;

namespace DesktopSearch.Core.Search;

/// <summary>
/// Executes SearchQuery against the in-memory IndexedEntry collection with fast metadata pruning,
/// Span-based text matching, and relevance/column sorting.
/// </summary>
public static class SearchMatcher
{
    public static SearchResult Execute(
        IReadOnlyList<IndexedEntry> entries,
        SearchQuery query,
        Stopwatch stopwatch,
        CancellationToken cancellationToken = default)
    {
        var comparison = query.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var compiledRegexes = CompileRegexes(query);

        string? normalizedScope = null;
        if (!string.IsNullOrWhiteSpace(query.ScopePath))
            normalizedScope = query.ScopePath.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        var matches = new List<(IndexedEntry Entry, int Score)>(capacity: Math.Min(entries.Count, 2048));

        for (int i = 0; i < entries.Count; i++)
        {
            if ((i & 4095) == 0)
                cancellationToken.ThrowIfCancellationRequested();

            var entry = entries[i];

            if (!MatchesMetadata(entry, query, normalizedScope))
                continue;

            int score = ScoreEntry(entry, query, comparison, compiledRegexes);
            if (score < 0)
                continue;

            matches.Add((entry, score));
        }

        int totalMatches = matches.Count;
        IEnumerable<(IndexedEntry Entry, int Score)> ordered = query.SortBy switch
        {
            SearchSortField.Name => query.SortDescending
                ? matches.OrderByDescending(m => m.Entry.Name, StringComparer.OrdinalIgnoreCase)
                : matches.OrderBy(m => m.Entry.Name, StringComparer.OrdinalIgnoreCase),
            SearchSortField.Path => query.SortDescending
                ? matches.OrderByDescending(m => m.Entry.FullPath, StringComparer.OrdinalIgnoreCase)
                : matches.OrderBy(m => m.Entry.FullPath, StringComparer.OrdinalIgnoreCase),
            SearchSortField.Size => query.SortDescending
                ? matches.OrderByDescending(m => m.Entry.SizeBytes)
                : matches.OrderBy(m => m.Entry.SizeBytes),
            SearchSortField.Modified => query.SortDescending
                ? matches.OrderByDescending(m => m.Entry.ModifiedUtc)
                : matches.OrderBy(m => m.Entry.ModifiedUtc),
            SearchSortField.Extension => query.SortDescending
                ? matches.OrderByDescending(m => m.Entry.Extension, StringComparer.OrdinalIgnoreCase)
                : matches.OrderBy(m => m.Entry.Extension, StringComparer.OrdinalIgnoreCase),
            _ => matches
                .OrderByDescending(m => m.Score)
                .ThenBy(m => m.Entry.IsDirectory ? 0 : 1)
                .ThenBy(m => m.Entry.Name.Length)
                .ThenBy(m => m.Entry.Name, StringComparer.OrdinalIgnoreCase)
        };

        var topItems = ordered
            .Take(Math.Max(1, query.MaxResults))
            .Select(m => m.Entry)
            .ToList();

        stopwatch.Stop();
        return new SearchResult(topItems, totalMatches, stopwatch.Elapsed);
    }

    private static bool MatchesMetadata(IndexedEntry entry, SearchQuery query, string? normalizedScope)
    {
        if (query.TypeFilter == EntryTypeFilter.FilesOnly && entry.IsDirectory)
            return false;
        if (query.TypeFilter == EntryTypeFilter.FoldersOnly && !entry.IsDirectory)
            return false;

        if (query.Extensions is { Count: > 0 })
        {
            if (entry.IsDirectory || !query.Extensions.Contains(entry.Extension))
                return false;
        }

        if (query.MinSizeBytes.HasValue && (entry.IsDirectory || entry.SizeBytes < query.MinSizeBytes.Value))
            return false;
        if (query.MaxSizeBytes.HasValue && (entry.IsDirectory || entry.SizeBytes > query.MaxSizeBytes.Value))
            return false;

        if (query.ModifiedAfterUtc.HasValue && entry.ModifiedUtc < query.ModifiedAfterUtc.Value)
            return false;
        if (query.ModifiedBeforeUtc.HasValue && entry.ModifiedUtc > query.ModifiedBeforeUtc.Value)
            return false;

        if (query.CreatedAfterUtc.HasValue && entry.CreatedUtc < query.CreatedAfterUtc.Value)
            return false;
        if (query.CreatedBeforeUtc.HasValue && entry.CreatedUtc > query.CreatedBeforeUtc.Value)
            return false;

        if (normalizedScope is not null)
        {
            if (!entry.FullPath.StartsWith(normalizedScope, StringComparison.OrdinalIgnoreCase))
                return false;
            if (entry.FullPath.Length > normalizedScope.Length &&
                entry.FullPath[normalizedScope.Length] != Path.DirectorySeparatorChar)
                return false;
        }

        return true;
    }

    private static int ScoreEntry(
        IndexedEntry entry,
        SearchQuery query,
        StringComparison comparison,
        Dictionary<QueryTerm, Regex?> compiledRegexes)
    {
        if (query.OrGroups.Count == 0)
            return 1;

        int bestGroupScore = -1;

        foreach (var group in query.OrGroups)
        {
            int groupScore = 0;
            bool allMatched = true;

            foreach (var term in group.AndTerms)
            {
                int termScore = MatchTerm(entry, term, query.WholeWord, comparison, compiledRegexes);
                bool matched = termScore >= 0;

                if (term.IsNegated)
                {
                    if (matched)
                    {
                        allMatched = false;
                        break;
                    }
                }
                else
                {
                    if (!matched)
                    {
                        allMatched = false;
                        break;
                    }
                    groupScore += termScore;
                }
            }

            if (allMatched && groupScore > bestGroupScore)
                bestGroupScore = groupScore;
        }

        return bestGroupScore;
    }

    private static int MatchTerm(
        IndexedEntry entry,
        QueryTerm term,
        bool wholeWord,
        StringComparison comparison,
        Dictionary<QueryTerm, Regex?> compiledRegexes)
    {
        string target = term.MatchFullPath ? entry.FullPath : entry.Name;

        if (term.IsRegex)
        {
            if (compiledRegexes.TryGetValue(term, out var regex) && regex is not null)
                return regex.IsMatch(target) ? 30 : -1;
            return -1;
        }

        if (term.IsWildcard)
        {
            bool ignoreCase = comparison == StringComparison.OrdinalIgnoreCase;
            if (FileSystemName.MatchesSimpleExpression(term.Text, target, ignoreCase))
                return 40;
            return -1;
        }

        if (wholeWord)
        {
            int idx = target.IndexOf(term.Text, comparison);
            while (idx >= 0)
            {
                bool leftOk = idx == 0 || !char.IsLetterOrDigit(target[idx - 1]);
                int end = idx + term.Text.Length;
                bool rightOk = end >= target.Length || !char.IsLetterOrDigit(target[end]);
                if (leftOk && rightOk)
                    return idx == 0 ? 80 : 50;

                idx = target.IndexOf(term.Text, idx + 1, comparison);
            }
            return -1;
        }

        int pos = entry.Name.IndexOf(term.Text, comparison);
        if (pos >= 0)
        {
            if (entry.Name.Equals(term.Text, comparison))
                return 100;
            if (pos == 0)
                return 75;
            if (pos > 0 && !char.IsLetterOrDigit(entry.Name[pos - 1]))
                return 60;
            return 45;
        }

        if (term.MatchFullPath && entry.FullPath.IndexOf(term.Text, comparison) >= 0)
            return 25;

        return -1;
    }

    private static Dictionary<QueryTerm, Regex?> CompileRegexes(SearchQuery query)
    {
        var dict = new Dictionary<QueryTerm, Regex?>();
        var options = RegexOptions.Compiled | (query.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase);

        foreach (var group in query.OrGroups)
        {
            foreach (var term in group.AndTerms)
            {
                if (!term.IsRegex || dict.ContainsKey(term))
                    continue;

                try
                {
                    dict[term] = new Regex(term.Text, options, TimeSpan.FromMilliseconds(200));
                }
                catch
                {
                    dict[term] = null;
                }
            }
        }

        return dict;
    }
}
