namespace DesktopSearch.Core.Models;

/// <summary>
/// Represents a single indexed file or directory in memory.
/// </summary>
public sealed record IndexedEntry(
    int Id,
    int ParentId,
    string Name,
    string FullPath,
    string Extension,
    long SizeBytes,
    DateTime CreatedUtc,
    DateTime ModifiedUtc,
    FileAttributes Attributes,
    bool IsDirectory)
{
    public string DirectoryPath =>
        IsDirectory
            ? FullPath
            : Path.GetDirectoryName(FullPath) ?? string.Empty;
}

/// <summary>
/// Live progress reported during a full or manual re-index.
/// </summary>
public sealed record IndexProgress(
    int FilesScanned,
    int FoldersScanned,
    string CurrentPath,
    TimeSpan Elapsed);

/// <summary>
/// Summary statistics about the current index state.
/// </summary>
public sealed record IndexStatistics(
    int TotalEntries,
    int FileCount,
    int FolderCount,
    DateTime? LastIndexedUtc,
    long IndexFileSizeBytes,
    TimeSpan? LastBuildDuration);
