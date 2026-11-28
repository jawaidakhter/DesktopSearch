using System.Collections.Concurrent;
using System.Diagnostics;
using DesktopSearch.Core.Models;

namespace DesktopSearch.Core.Indexing;

/// <summary>
/// Traverses configured local folders in parallel while pruning excluded subtrees early.
/// </summary>
public sealed class FileSystemScanner
{
    private static readonly EnumerationOptions ChildEnumOptions = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint
    };

    public async Task<(List<IndexedEntry> Entries, TimeSpan Duration)> ScanAsync(
        IndexSettings settings,
        IProgress<IndexProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var filter = new PathFilter(settings);
        var entries = new ConcurrentBag<IndexedEntry>();
        var queue = new ConcurrentQueue<(string Path, int Id)>();

        int nextId = 0;
        int filesScanned = 0;
        int foldersScanned = 0;
        long lastReportTick = Environment.TickCount64;

        foreach (var root in filter.IncludedRoots)
        {
            if (!Directory.Exists(root))
                continue;

            var rootInfo = new DirectoryInfo(root);
            if (!filter.IsIncluded(rootInfo.FullName, rootInfo.Attributes, isRoot: true))
                continue;

            int rootId = Interlocked.Increment(ref nextId);
            entries.Add(new IndexedEntry(
                rootId,
                -1,
                string.IsNullOrEmpty(rootInfo.Name) ? rootInfo.FullName : rootInfo.Name,
                rootInfo.FullName,
                string.Empty,
                0,
                rootInfo.CreationTimeUtc,
                rootInfo.LastWriteTimeUtc,
                rootInfo.Attributes,
                IsDirectory: true));

            Interlocked.Increment(ref foldersScanned);
            queue.Enqueue((rootInfo.FullName, rootId));
        }

        int workerCount = Math.Clamp(Environment.ProcessorCount, 2, 8);
        int activeWorkers = 0;

        async Task WorkerAsync()
        {
            await Task.Yield();
            while (!cancellationToken.IsCancellationRequested)
            {
                if (queue.TryDequeue(out var dirItem))
                {
                    Interlocked.Increment(ref activeWorkers);
                    try
                    {
                        var dirInfo = new DirectoryInfo(dirItem.Path);
                        foreach (var child in dirInfo.EnumerateFileSystemInfos("*", ChildEnumOptions))
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            bool isDir = (child.Attributes & FileAttributes.Directory) != 0;
                            if (!filter.IsIncluded(child.FullName, child.Attributes))
                                continue;

                            int id = Interlocked.Increment(ref nextId);
                            if (isDir)
                            {
                                entries.Add(new IndexedEntry(
                                    id,
                                    dirItem.Id,
                                    child.Name,
                                    child.FullName,
                                    string.Empty,
                                    0,
                                    child.CreationTimeUtc,
                                    child.LastWriteTimeUtc,
                                    child.Attributes,
                                    IsDirectory: true));

                                Interlocked.Increment(ref foldersScanned);
                                queue.Enqueue((child.FullName, id));
                            }
                            else if (child is FileInfo fi)
                            {
                                var ext = Path.GetExtension(fi.Name).TrimStart('.').ToLowerInvariant();
                                entries.Add(new IndexedEntry(
                                    id,
                                    dirItem.Id,
                                    fi.Name,
                                    fi.FullName,
                                    ext,
                                    fi.Length,
                                    fi.CreationTimeUtc,
                                    fi.LastWriteTimeUtc,
                                    fi.Attributes,
                                    IsDirectory: false));

                                Interlocked.Increment(ref filesScanned);
                            }

                            long now = Environment.TickCount64;
                            if (progress is not null && now - Volatile.Read(ref lastReportTick) >= 120)
                            {
                                Volatile.Write(ref lastReportTick, now);
                                progress.Report(new IndexProgress(
                                    Volatile.Read(ref filesScanned),
                                    Volatile.Read(ref foldersScanned),
                                    child.FullName,
                                    sw.Elapsed));
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // Skip transient access/IO errors on individual directories.
                    }
                    finally
                    {
                        Interlocked.Decrement(ref activeWorkers);
                    }
                }
                else
                {
                    if (Volatile.Read(ref activeWorkers) == 0 && queue.IsEmpty)
                        break;

                    await Task.Delay(5, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        var workers = Enumerable.Range(0, workerCount).Select(_ => WorkerAsync()).ToArray();
        await Task.WhenAll(workers).ConfigureAwait(false);

        sw.Stop();
        progress?.Report(new IndexProgress(filesScanned, foldersScanned, string.Empty, sw.Elapsed));

        return (entries.OrderBy(e => e.Id).ToList(), sw.Elapsed);
    }
}
