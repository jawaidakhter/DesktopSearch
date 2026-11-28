using DesktopSearch.Core.Indexing;
using DesktopSearch.Core.Models;
using DesktopSearch.Core.Search;
using Xunit;

namespace DesktopSearch.Tests;

public sealed class IndexEngineAndMonitorTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "ds_eng_test_" + Guid.NewGuid().ToString("N"));

    public IndexEngineAndMonitorTests() => Directory.CreateDirectory(_tempDir);

    [Fact]
    public async Task ScannerAndSearch_FindsAndFiltersFiles()
    {
        var subDir = Path.Combine(_tempDir, "Work");
        Directory.CreateDirectory(subDir);
        await File.WriteAllTextAsync(Path.Combine(subDir, "budget_2026.xlsx"), "hello");
        await File.WriteAllTextAsync(Path.Combine(subDir, "draft_notes.txt"), "world");

        var settings = new IndexSettings
        {
            IncludedFolders = [_tempDir],
            ExcludedFolders = [],
            ExcludedPatterns = []
        };

        var scanner = new FileSystemScanner();
        var (entries, duration) = await scanner.ScanAsync(settings);

        using var engine = new IndexEngine();
        engine.ReplaceAll(entries, DateTime.UtcNow, duration, settings.ComputeIndexingHash());

        var res1 = engine.Search(QueryParser.Parse("budget ext:xlsx"));
        Assert.Single(res1.Items);
        Assert.Equal("budget_2026.xlsx", res1.Items[0].Name);

        var res2 = engine.Search(QueryParser.Parse("folder:"));
        Assert.Contains(res2.Items, i => i.Name == "Work" && i.IsDirectory);
    }

    [Fact]
    public async Task FileChangeMonitor_DetectsCreateRenameDeleteAutomatically()
    {
        var settings = new IndexSettings
        {
            IncludedFolders = [_tempDir],
            ExcludedFolders = [],
            ExcludedPatterns = []
        };

        using var engine = new IndexEngine();
        using var monitor = new FileChangeMonitor(engine, settings);
        monitor.Start(settings);

        var fileA = Path.Combine(_tempDir, "alpha_report.txt");
        var fileB = Path.Combine(_tempDir, "beta_report.txt");

        await File.WriteAllTextAsync(fileA, "initial content");
        await WaitUntilAsync(() => engine.Search(QueryParser.Parse("alpha_report")).TotalMatches == 1);

        File.Move(fileA, fileB);
        await WaitUntilAsync(() =>
            engine.Search(QueryParser.Parse("alpha_report")).TotalMatches == 0 &&
            engine.Search(QueryParser.Parse("beta_report")).TotalMatches == 1);

        File.Delete(fileB);
        await WaitUntilAsync(() => engine.Search(QueryParser.Parse("beta_report")).TotalMatches == 0);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 4000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
                return;
            await Task.Delay(50);
        }
        Assert.True(condition(), "Timed out waiting for FileChangeMonitor to update index.");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
