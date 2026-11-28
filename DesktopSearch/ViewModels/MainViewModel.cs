using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DesktopSearch.Core.Models;
using DesktopSearch.Core.Search;
using DesktopSearch.Services;

namespace DesktopSearch.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly AppCoordinator _coordinator;
    private CancellationTokenSource? _searchCts;

    [ObservableProperty] private string _queryText = string.Empty;
    [ObservableProperty] private bool _isAdvancedOpen;
    [ObservableProperty] private string _quickFilter = "All";

    // Advanced search fields
    [ObservableProperty] private string _extensionFilter = string.Empty;
    [ObservableProperty] private string _minSizeText = string.Empty;
    [ObservableProperty] private string _maxSizeText = string.Empty;
    [ObservableProperty] private string _datePreset = "Any";
    [ObservableProperty] private DateTime? _modifiedFrom;
    [ObservableProperty] private DateTime? _modifiedTo;
    [ObservableProperty] private string _scopeFolder = string.Empty;
    [ObservableProperty] private bool _matchCase;
    [ObservableProperty] private bool _wholeWord;
    [ObservableProperty] private bool _useRegex;

    [ObservableProperty] private SearchSortField _sortBy = SearchSortField.Relevance;
    [ObservableProperty] private bool _sortDescending;

    [ObservableProperty] private string _statusText = "Starting...";
    [ObservableProperty] private string _matchSummaryText = string.Empty;
    [ObservableProperty] private bool _isIndexing;
    [ObservableProperty] private bool _hasActiveFilter;
    [ObservableProperty] private SearchResultItemViewModel? _selectedResult;

    public ObservableCollection<SearchResultItemViewModel> Results { get; } = [];

    public IReadOnlyList<string> DatePresets { get; } =
        ["Any", "Today", "Yesterday", "Last 7 Days", "Last 30 Days", "Custom"];

    public MainViewModel(AppCoordinator coordinator)
    {
        _coordinator = coordinator;
        _statusText = _coordinator.CurrentStatus;
        _isIndexing = _coordinator.IsIndexing;

        _coordinator.StatusChanged += (_, msg) =>
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
            {
                StatusText = msg;
                IsIndexing = _coordinator.IsIndexing;
            });
        _coordinator.IndexUpdated += (_, _) =>
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() => ScheduleSearch(immediate: true));
    }

    partial void OnQueryTextChanged(string value) => ScheduleSearch();
    partial void OnQuickFilterChanged(string value) => ScheduleSearch(immediate: true);
    partial void OnExtensionFilterChanged(string value) => ScheduleSearch();
    partial void OnMinSizeTextChanged(string value) => ScheduleSearch();
    partial void OnMaxSizeTextChanged(string value) => ScheduleSearch();
    partial void OnDatePresetChanged(string value) => ScheduleSearch(immediate: true);
    partial void OnModifiedFromChanged(DateTime? value) => ScheduleSearch(immediate: true);
    partial void OnModifiedToChanged(DateTime? value) => ScheduleSearch(immediate: true);
    partial void OnScopeFolderChanged(string value) => ScheduleSearch();
    partial void OnMatchCaseChanged(bool value) => ScheduleSearch(immediate: true);
    partial void OnWholeWordChanged(bool value) => ScheduleSearch(immediate: true);
    partial void OnUseRegexChanged(bool value) => ScheduleSearch(immediate: true);
    partial void OnSortByChanged(SearchSortField value) => ScheduleSearch(immediate: true);
    partial void OnSortDescendingChanged(bool value) => ScheduleSearch(immediate: true);

    public void ScheduleSearch(bool immediate = false)
    {
        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        _ = ExecuteSearchAsync(immediate, ct);
    }

    private async Task ExecuteSearchAsync(bool immediate, CancellationToken ct)
    {
        try
        {
            if (!immediate)
                await Task.Delay(60, ct);

            bool hasFilter = ComputeHasActiveFilter();
            HasActiveFilter = hasFilter;

            if (!hasFilter)
            {
                Results.Clear();
                MatchSummaryText = string.Empty;
                return;
            }

            var query = BuildSearchQuery();
            var result = await Task.Run(() => _coordinator.Engine.Search(query, ct), ct);
            if (ct.IsCancellationRequested)
                return;

            Results.Clear();
            foreach (var item in result.Items)
                Results.Add(new SearchResultItemViewModel(item, _coordinator.IconCache));

            MatchSummaryText = result.TotalMatches > result.Items.Count
                ? $"Showing {result.Items.Count:N0} of {result.TotalMatches:N0} matches ({result.Elapsed.TotalMilliseconds:F1} ms)"
                : $"{result.TotalMatches:N0} matches ({result.Elapsed.TotalMilliseconds:F1} ms)";
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer keystroke.
        }
    }

    private bool ComputeHasActiveFilter() =>
        !string.IsNullOrWhiteSpace(QueryText) ||
        !string.Equals(QuickFilter, "All", StringComparison.OrdinalIgnoreCase) ||
        !string.IsNullOrWhiteSpace(ExtensionFilter) ||
        !string.IsNullOrWhiteSpace(MinSizeText) ||
        !string.IsNullOrWhiteSpace(MaxSizeText) ||
        !string.Equals(DatePreset, "Any", StringComparison.OrdinalIgnoreCase) ||
        ModifiedFrom.HasValue ||
        ModifiedTo.HasValue ||
        !string.IsNullOrWhiteSpace(ScopeFolder);

    private SearchQuery BuildSearchQuery()
    {
        var query = new SearchQuery
        {
            MatchCase = MatchCase,
            WholeWord = WholeWord,
            UseRegex = UseRegex,
            SortBy = SortBy,
            SortDescending = SortDescending,
            MaxResults = 1000,
            ScopePath = string.IsNullOrWhiteSpace(ScopeFolder) ? null : ScopeFolder.Trim()
        };

        switch (QuickFilter)
        {
            case "Files":
                query.TypeFilter = EntryTypeFilter.FilesOnly;
                break;
            case "Folders":
                query.TypeFilter = EntryTypeFilter.FoldersOnly;
                break;
            case "Documents":
                query.TypeFilter = EntryTypeFilter.FilesOnly;
                query.Extensions = new HashSet<string>(["pdf", "doc", "docx", "txt", "md", "rtf", "xlsx", "xls", "pptx", "csv"], StringComparer.OrdinalIgnoreCase);
                break;
            case "Images":
                query.TypeFilter = EntryTypeFilter.FilesOnly;
                query.Extensions = new HashSet<string>(["png", "jpg", "jpeg", "gif", "bmp", "webp", "svg", "ico"], StringComparer.OrdinalIgnoreCase);
                break;
            case "Code":
                query.TypeFilter = EntryTypeFilter.FilesOnly;
                query.Extensions = new HashSet<string>(["cs", "xaml", "ts", "tsx", "js", "py", "json", "xml", "cpp", "h", "rs", "go", "html", "css"], StringComparer.OrdinalIgnoreCase);
                break;
        }

        if (!string.IsNullOrWhiteSpace(ExtensionFilter))
        {
            query.Extensions ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ext in ExtensionFilter.Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                query.Extensions.Add(ext.TrimStart('.'));
        }

        if (QueryParser.TryParseByteSize(MinSizeText, out long minBytes))
            query.MinSizeBytes = minBytes;
        if (QueryParser.TryParseByteSize(MaxSizeText, out long maxBytes))
            query.MaxSizeBytes = maxBytes;

        var today = DateTime.Today;
        switch (DatePreset)
        {
            case "Today":
                query.ModifiedAfterUtc = today.ToUniversalTime();
                break;
            case "Yesterday":
                query.ModifiedAfterUtc = today.AddDays(-1).ToUniversalTime();
                query.ModifiedBeforeUtc = today.ToUniversalTime();
                break;
            case "Last 7 Days":
                query.ModifiedAfterUtc = today.AddDays(-7).ToUniversalTime();
                break;
            case "Last 30 Days":
                query.ModifiedAfterUtc = today.AddDays(-30).ToUniversalTime();
                break;
            case "Custom":
                if (ModifiedFrom.HasValue)
                    query.ModifiedAfterUtc = ModifiedFrom.Value.Date.ToUniversalTime();
                if (ModifiedTo.HasValue)
                    query.ModifiedBeforeUtc = ModifiedTo.Value.Date.AddDays(1).ToUniversalTime();
                break;
        }

        return QueryParser.Parse(QueryText, query);
    }

    [RelayCommand]
    private void SetQuickFilter(string filter) => QuickFilter = filter;

    [RelayCommand]
    private void ToggleAdvanced() => IsAdvancedOpen = !IsAdvancedOpen;

    [RelayCommand]
    private void ClearAdvanced()
    {
        ExtensionFilter = string.Empty;
        MinSizeText = string.Empty;
        MaxSizeText = string.Empty;
        DatePreset = "Any";
        ModifiedFrom = null;
        ModifiedTo = null;
        ScopeFolder = string.Empty;
        MatchCase = false;
        WholeWord = false;
        UseRegex = false;
    }

    [RelayCommand]
    private void RebuildIndex() => _ = _coordinator.RebuildIndexAsync();

    [RelayCommand]
    private void CancelRebuild() => _coordinator.CancelRebuild();

    [RelayCommand]
    private void OpenSelected()
    {
        if (SelectedResult is not null)
            AppCoordinator.OpenFile(SelectedResult.FullPath);
    }

    [RelayCommand]
    private void OpenContainingFolder()
    {
        if (SelectedResult is not null)
            AppCoordinator.OpenContainingFolder(SelectedResult.FullPath);
    }

    [RelayCommand]
    private void CopyPath()
    {
        if (SelectedResult is not null)
            System.Windows.Clipboard.SetText(SelectedResult.FullPath);
    }

    [RelayCommand]
    private void OpenSettings() => _coordinator.ShowSettingsWindow();

    [RelayCommand]
    private void ToggleWidget() => _coordinator.ToggleWidgetVisibility();
}
