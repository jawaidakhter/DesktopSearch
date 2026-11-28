using DesktopSearch.Core.Models;
using DesktopSearch.Core.Search;
using Xunit;

namespace DesktopSearch.Tests;

public sealed class QueryParserTests
{
    [Fact]
    public void Parse_SupportsOperatorsAndInlineModifiers()
    {
        var query = QueryParser.Parse("report 2026 !draft ext:pdf;docx size:>1mb file:");

        Assert.Equal(EntryTypeFilter.FilesOnly, query.TypeFilter);
        Assert.NotNull(query.Extensions);
        Assert.Contains("pdf", query.Extensions);
        Assert.Contains("docx", query.Extensions);
        Assert.Equal(1024L * 1024L + 1, query.MinSizeBytes);
        Assert.Single(query.OrGroups);
        Assert.Equal(3, query.OrGroups[0].AndTerms.Count);
        Assert.False(query.OrGroups[0].AndTerms[0].IsNegated);
        Assert.True(query.OrGroups[0].AndTerms[2].IsNegated);
        Assert.Equal("draft", query.OrGroups[0].AndTerms[2].Text);
    }

    [Fact]
    public void Parse_SupportsOrGroupsAndQuotedPhrases()
    {
        var query = QueryParser.Parse("\"annual report\" | *.xlsx");

        Assert.Equal(2, query.OrGroups.Count);
        Assert.True(query.OrGroups[0].AndTerms[0].IsExactPhrase);
        Assert.Equal("annual report", query.OrGroups[0].AndTerms[0].Text);
        Assert.True(query.OrGroups[1].AndTerms[0].IsWildcard);
    }
}
