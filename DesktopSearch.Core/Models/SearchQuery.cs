namespace DesktopSearch.Core.Models;

public enum EntryTypeFilter
{
    All = 0,
    FilesOnly = 1,
    FoldersOnly = 2
}

public enum SearchSortField
{
    Relevance = 0,
    Name = 1,
    Path = 2,
    Size = 3,
    Modified = 4,
    Extension = 5
}

public sealed record QueryTerm(
    string Text,
    bool IsNegated,
    bool IsExactPhrase,
    bool IsWildcard,
    bool IsRegex,
    bool MatchFullPath);

public sealed record QueryTermGroup(IReadOnlyList<QueryTerm> AndTerms);

/// <summary>
/// Unified search query compiled from Quick Search syntax and/or Advanced Search UI fields.
/// </summary>
public sealed class SearchQuery
{
    public string RawText { get; set; } = string.Empty;
    public List<QueryTermGroup> OrGroups { get; set; } = [];
    public HashSet<string>? Extensions { get; set; }
    public long? MinSizeBytes { get; set; }
    public long? MaxSizeBytes { get; set; }
    public DateTime? ModifiedAfterUtc { get; set; }
    public DateTime? ModifiedBeforeUtc { get; set; }
    public DateTime? CreatedAfterUtc { get; set; }
    public DateTime? CreatedBeforeUtc { get; set; }
    public EntryTypeFilter TypeFilter { get; set; } = EntryTypeFilter.All;
    public string? ScopePath { get; set; }
    public bool MatchCase { get; set; }
    public bool WholeWord { get; set; }
    public bool UseRegex { get; set; }
    public SearchSortField SortBy { get; set; } = SearchSortField.Relevance;
    public bool SortDescending { get; set; }
    public int MaxResults { get; set; } = 1000;
}

public sealed record SearchResult(
    IReadOnlyList<IndexedEntry> Items,
    int TotalMatches,
    TimeSpan Elapsed);
