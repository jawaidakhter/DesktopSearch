using System.Threading.Channels;
using DesktopSearch.Core.Models;

namespace DesktopSearch.Core.Indexing;

/// <summary>
/// Watches included directories with FileSystemWatcher, debounces bursts via a Channel,
/// and applies incremental updates to the IndexEngine automatically.
/// </summary>
public sealed class FileChangeMonitor : IDisposable
{
    private enum ChangeKind
    {
        Upsert,
        Delete,
        Rename
    }

    private readonly record struct FileChangeEvent(ChangeKind Kind, string FullPath, string? OldFullPath = null);

    private readonly IndexEngine _engine;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Channel<FileChangeEvent> _channel = Channel.CreateUnbounded<FileChangeEvent>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    private PathFilter _filter;
    private CancellationTokenSource? _cts;
    private Task? _consumerTask;
    private bool _disposed;

    public event EventHandler? IndexUpdated;
    public event EventHandler<string>? WatcherOverflow;

    public FileChangeMonitor(IndexEngine engine, IndexSettings settings)
    {
        _engine = engine;
        _filter = new PathFilter(settings);
    }

    public void Start(IndexSettings settings)
    {
        StopWatchers();
        _filter = new PathFilter(settings);

        foreach (var root in _filter.IncludedRoots)
        {
            if (!Directory.Exists(root))
                continue;

            try
            {
                var watcher = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true,
                    InternalBufferSize = 65536,
                    NotifyFilter = NotifyFilters.FileName
                                 | NotifyFilters.DirectoryName
                                 | NotifyFilters.Size
                                 | NotifyFilters.LastWrite
                                 | NotifyFilters.Attributes
                };

                watcher.Created += (_, e) => _channel.Writer.TryWrite(new FileChangeEvent(ChangeKind.Upsert, e.FullPath));
                watcher.Changed += (_, e) => _channel.Writer.TryWrite(new FileChangeEvent(ChangeKind.Upsert, e.FullPath));
                watcher.Deleted += (_, e) => _channel.Writer.TryWrite(new FileChangeEvent(ChangeKind.Delete, e.FullPath));
                watcher.Renamed += (_, e) => _channel.Writer.TryWrite(new FileChangeEvent(ChangeKind.Rename, e.FullPath, e.OldFullPath));
                watcher.Error += (_, _) => WatcherOverflow?.Invoke(this, root);

                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
            catch
            {
                // Ignore roots that cannot be watched.
            }
        }

        if (_consumerTask is null)
        {
            _cts = new CancellationTokenSource();
            _consumerTask = Task.Run(() => ProcessEventsAsync(_cts.Token));
        }
    }

    private async Task ProcessEventsAsync(CancellationToken ct)
    {
        var batch = new List<FileChangeEvent>(64);

        try
        {
            while (await _channel.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                batch.Clear();
                while (_channel.Reader.TryRead(out var item))
                    batch.Add(item);

                // Debounce bursts (e.g. builds, git checkouts, downloads).
                await Task.Delay(200, ct).ConfigureAwait(false);
                while (_channel.Reader.TryRead(out var more))
                    batch.Add(more);

                ApplyBatch(batch);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    private void ApplyBatch(List<FileChangeEvent> batch)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool anyChange = false;

        // Process in reverse for upserts/deletes deduplication, but preserve renames in order.
        foreach (var ev in batch)
        {
            if (ev.Kind == ChangeKind.Rename && ev.OldFullPath is not null)
            {
                if (_engine.RenamePath(ev.OldFullPath, ev.FullPath, _filter))
                    anyChange = true;
                continue;
            }

            if (!seen.Add($"{ev.Kind}:{ev.FullPath}"))
                continue;

            switch (ev.Kind)
            {
                case ChangeKind.Delete:
                    if (_engine.RemovePathRecursive(ev.FullPath))
                        anyChange = true;
                    break;
                case ChangeKind.Upsert:
                    if (_engine.UpsertPath(ev.FullPath, _filter))
                        anyChange = true;
                    break;
            }
        }

        if (anyChange)
            IndexUpdated?.Invoke(this, EventArgs.Empty);
    }

    private void StopWatchers()
    {
        foreach (var w in _watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
        _watchers.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        StopWatchers();
        _cts?.Cancel();
        _channel.Writer.TryComplete();
        try
        {
            _consumerTask?.Wait(TimeSpan.FromSeconds(1));
        }
        catch
        {
            // Ignore shutdown timeout.
        }
        _cts?.Dispose();
    }
}
