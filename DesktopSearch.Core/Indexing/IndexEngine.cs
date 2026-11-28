using System.Diagnostics;
using DesktopSearch.Core.Models;
using DesktopSearch.Core.Search;
using DesktopSearch.Core.Storage;

namespace DesktopSearch.Core.Indexing;

/// <summary>
/// Thread-safe in-memory index store supporting sub-millisecond search,
/// incremental file-system updates, and binary snapshot persistence.
/// </summary>
public sealed class IndexEngine : IDisposable
{
    private readonly ReaderWriterLockSlim _lock = new(LockRecursionPolicy.NoRecursion);
    private readonly List<IndexedEntry> _entries = [];
    private readonly Dictionary<string, int> _pathToIndex = new(StringComparer.OrdinalIgnoreCase);

    private int _nextId = 1;
    private int _fileCount;
    private int _folderCount;
    private DateTime? _lastIndexedUtc;
    private TimeSpan? _lastBuildDuration;
    private uint _settingsHash;

    public IndexStatistics GetStatistics(string? indexFilePath = null)
    {
        long fileSize = 0;
        if (!string.IsNullOrEmpty(indexFilePath) && File.Exists(indexFilePath))
            fileSize = new FileInfo(indexFilePath).Length;

        _lock.EnterReadLock();
        try
        {
            return new IndexStatistics(
                _entries.Count,
                _fileCount,
                _folderCount,
                _lastIndexedUtc,
                fileSize,
                _lastBuildDuration);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    public async Task<bool> LoadAsync(string indexFilePath, uint expectedSettingsHash, CancellationToken ct = default)
    {
        var loaded = await BinaryIndexSerializer.LoadAsync(indexFilePath, ct).ConfigureAwait(false);
        if (loaded is null)
            return false;

        ReplaceAll(loaded.Entries, loaded.LastSavedUtc, TimeSpan.Zero, loaded.SettingsHash);
        return loaded.SettingsHash == expectedSettingsHash;
    }

    public Task SaveAsync(string indexFilePath, uint settingsHash, CancellationToken ct = default)
    {
        List<IndexedEntry> snapshot;
        _lock.EnterReadLock();
        try
        {
            snapshot = [.. _entries];
        }
        finally
        {
            _lock.ExitReadLock();
        }

        return BinaryIndexSerializer.SaveAsync(indexFilePath, snapshot, settingsHash, ct);
    }

    public void ReplaceAll(
        List<IndexedEntry> entries,
        DateTime indexedUtc,
        TimeSpan duration,
        uint settingsHash)
    {
        _lock.EnterWriteLock();
        try
        {
            _entries.Clear();
            _pathToIndex.Clear();
            _entries.AddRange(entries);

            int maxId = 0;
            int files = 0;
            int folders = 0;

            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                _pathToIndex[e.FullPath] = i;
                if (e.Id > maxId) maxId = e.Id;
                if (e.IsDirectory) folders++;
                else files++;
            }

            _nextId = maxId + 1;
            _fileCount = files;
            _folderCount = folders;
            _lastIndexedUtc = indexedUtc;
            _lastBuildDuration = duration;
            _settingsHash = settingsHash;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    public bool UpsertPath(string fullPath, PathFilter filter)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return false;

        var normalized = PathFilter.NormalizePath(fullPath);

        FileSystemInfo? info = null;
        bool isDir = false;
        if (Directory.Exists(normalized))
        {
            info = new DirectoryInfo(normalized);
            isDir = true;
        }
        else if (File.Exists(normalized))
        {
            info = new FileInfo(normalized);
        }

        if (info is null || !filter.IsIncluded(normalized, info.Attributes))
            return RemovePathRecursive(normalized);

        long size = info is FileInfo fi ? fi.Length : 0;
        var ext = isDir ? string.Empty : Path.GetExtension(info.Name).TrimStart('.').ToLowerInvariant();

        _lock.EnterWriteLock();
        try
        {
            if (_pathToIndex.TryGetValue(normalized, out int idx))
            {
                var existing = _entries[idx];
                _entries[idx] = existing with
                {
                    Name = info.Name,
                    Extension = ext,
                    SizeBytes = size,
                    CreatedUtc = info.CreationTimeUtc,
                    ModifiedUtc = info.LastWriteTimeUtc,
                    Attributes = info.Attributes,
                    IsDirectory = isDir
                };
                return true;
            }

            int parentId = -1;
            var parentDir = Path.GetDirectoryName(normalized);
            if (!string.IsNullOrEmpty(parentDir) && _pathToIndex.TryGetValue(parentDir, out int parentIdx))
                parentId = _entries[parentIdx].Id;

            int newId = _nextId++;
            var entry = new IndexedEntry(
                newId,
                parentId,
                info.Name,
                normalized,
                ext,
                size,
                info.CreationTimeUtc,
                info.LastWriteTimeUtc,
                info.Attributes,
                isDir);

            _pathToIndex[normalized] = _entries.Count;
            _entries.Add(entry);
            if (isDir) _folderCount++;
            else _fileCount++;
            return true;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    public bool RemovePathRecursive(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return false;

        var normalized = PathFilter.NormalizePath(fullPath);

        _lock.EnterWriteLock();
        try
        {
            if (!_pathToIndex.ContainsKey(normalized))
                return false;

            var prefix = normalized.EndsWith(Path.DirectorySeparatorChar)
                ? normalized
                : normalized + Path.DirectorySeparatorChar;

            int removed = 0;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                var e = _entries[i];
                if (e.FullPath.Equals(normalized, StringComparison.OrdinalIgnoreCase) ||
                    e.FullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    RemoveAtSwap(i);
                    removed++;
                }
            }

            return removed > 0;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    public bool RenamePath(string oldFullPath, string newFullPath, PathFilter filter)
    {
        bool removed = RemovePathRecursive(oldFullPath);
        bool added = UpsertPath(newFullPath, filter);

        // If a directory was renamed, also index its children.
        if (Directory.Exists(newFullPath))
        {
            try
            {
                var opts = new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    RecurseSubdirectories = true,
                    AttributesToSkip = FileAttributes.ReparsePoint
                };
                foreach (var child in new DirectoryInfo(newFullPath).EnumerateFileSystemInfos("*", opts))
                {
                    if (filter.IsIncluded(child.FullName, child.Attributes))
                        UpsertPath(child.FullName, filter);
                }
            }
            catch
            {
                // Ignore transient errors on renamed subtree.
            }
        }

        return removed || added;
    }

    public SearchResult Search(SearchQuery query, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();

        _lock.EnterReadLock();
        try
        {
            return SearchMatcher.Execute(_entries, query, sw, cancellationToken);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    private void RemoveAtSwap(int index)
    {
        var removed = _entries[index];
        _pathToIndex.Remove(removed.FullPath);
        if (removed.IsDirectory) _folderCount--;
        else _fileCount--;

        int lastIdx = _entries.Count - 1;
        if (index != lastIdx)
        {
            var last = _entries[lastIdx];
            _entries[index] = last;
            _pathToIndex[last.FullPath] = index;
        }
        _entries.RemoveAt(lastIdx);
    }

    public void Dispose()
    {
        _lock.Dispose();
    }
}
