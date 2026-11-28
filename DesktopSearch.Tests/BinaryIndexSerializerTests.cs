using DesktopSearch.Core.Models;
using DesktopSearch.Core.Storage;
using Xunit;

namespace DesktopSearch.Tests;

public sealed class BinaryIndexSerializerTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "ds_ser_test_" + Guid.NewGuid().ToString("N"));

    public BinaryIndexSerializerTests() => Directory.CreateDirectory(_tempDir);

    [Fact]
    public async Task SaveAndLoad_RoundTripsEntriesAndReconstructsPaths()
    {
        var indexPath = Path.Combine(_tempDir, "index.bin");
        var now = DateTime.UtcNow;

        var entries = new List<IndexedEntry>
        {
            new(1, -1, "Docs", @"C:\Docs", "", 0, now, now, FileAttributes.Directory, true),
            new(2, 1, "Sub", @"C:\Docs\Sub", "", 0, now, now, FileAttributes.Directory, true),
            new(3, 2, "report.pdf", @"C:\Docs\Sub\report.pdf", "pdf", 2048, now, now, FileAttributes.Normal, false),
            new(4, 1, "notes.txt", @"C:\Docs\notes.txt", "txt", 128, now, now, FileAttributes.Archive, false)
        };

        await BinaryIndexSerializer.SaveAsync(indexPath, entries, settingsHash: 12345u);
        var loaded = await BinaryIndexSerializer.LoadAsync(indexPath);

        Assert.NotNull(loaded);
        Assert.Equal(12345u, loaded.SettingsHash);
        Assert.Equal(4, loaded.Entries.Count);
        Assert.Equal(@"C:\Docs\Sub\report.pdf", loaded.Entries[2].FullPath);
        Assert.Equal("pdf", loaded.Entries[2].Extension);
        Assert.Equal(2048, loaded.Entries[2].SizeBytes);
    }

    [Fact]
    public async Task Load_ReturnsNull_WhenCrcCorrupted()
    {
        var indexPath = Path.Combine(_tempDir, "corrupt.bin");
        var now = DateTime.UtcNow;
        var entries = new List<IndexedEntry>
        {
            new(1, -1, "Root", @"C:\Root", "", 0, now, now, FileAttributes.Directory, true)
        };

        await BinaryIndexSerializer.SaveAsync(indexPath, entries, settingsHash: 1u);

        var bytes = await File.ReadAllBytesAsync(indexPath);
        bytes[^5] ^= 0xFF; // Flip a bit in the payload/CRC region
        await File.WriteAllBytesAsync(indexPath, bytes);

        var loaded = await BinaryIndexSerializer.LoadAsync(indexPath);
        Assert.Null(loaded);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
