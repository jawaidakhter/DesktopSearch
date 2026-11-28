using System.Diagnostics;
using System.Windows;
using DesktopSearch.Core.Indexing;
using DesktopSearch.Core.Models;
using DesktopSearch.Views;

namespace DesktopSearch.Services;

/// <summary>
/// Coordinates application lifecycle, background indexing, file watching, settings, and windows.
/// </summary>
public sealed class AppCoordinator : IDisposable
{
    private readonly FileSystemScanner _scanner = new();
    private readonly SemaphoreSlim _rebuildLock = new(1, 1);
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    private CancellationTokenSource? _rebuildCts;
    private CancellationTokenSource? _saveDebounceCts;
    private MainWindow? _mainWindow;
    private SearchWidgetWindow? _widgetWindow;

    public IndexSettings Settings { get; private set; }
    public IndexEngine Engine { get; } = new();
    public FileChangeMonitor Monitor { get; }
    public IconCacheService IconCache { get; } = new();
    public GlobalHotkeyService HotkeyService { get; } = new();
    public TrayIconService TrayService { get; } = new();

    public bool IsIndexing { get; private set; }
    public bool IsExiting { get; private set; }
    public string CurrentStatus { get; private set; } = "Starting...";

    public event EventHandler<IndexProgress>? IndexingProgressChanged;
    public event EventHandler<string>? StatusChanged;
    public event EventHandler? IndexUpdated;

    public AppCoordinator()
    {
        Settings = IndexSettings.Load();
        Monitor = new FileChangeMonitor(Engine, Settings);
        Monitor.IndexUpdated += (_, _) =>
        {
            if (!IsIndexing)
            {
                var stats = Engine.GetStatistics();
                SetStatus($"Ready — {stats.TotalEntries:N0} items indexed");
                TrayService.UpdateTooltip($"Desktop Search ({stats.TotalEntries:N0} items)");
            }
            IndexUpdated?.Invoke(this, EventArgs.Empty);
            ScheduleDebouncedSave();
        };
        Monitor.WatcherOverflow += (_, _) => _ = RebuildIndexAsync();

        HotkeyService.HotkeyPressed += (_, _) =>
            System.Windows.Application.Current.Dispatcher.Invoke(ToggleOrFocusWidget);

        TrayService.OpenMainRequested += (_, _) => ShowMainWindow();
        TrayService.ToggleWidgetRequested += (_, _) => ToggleWidgetVisibility();
        TrayService.RebuildIndexRequested += (_, _) => _ = RebuildIndexAsync();
        TrayService.SettingsRequested += (_, _) => ShowSettingsWindow();
        TrayService.ExitRequested += (_, _) => Shutdown();
    }

    public async Task InitializeAsync()
    {
        _mainWindow = new MainWindow(this);

        if (Settings.ShowDesktopWidgetOnStartup)
            EnsureWidgetWindow().Show();

        HotkeyService.Register(Settings.GlobalHotkey);

        SetStatus("Loading search index...");
        uint hash = Settings.ComputeIndexingHash();
        bool hashMatches = await Engine.LoadAsync(IndexSettings.DefaultIndexPath, hash);

        var stats = Engine.GetStatistics(IndexSettings.DefaultIndexPath);
        if (stats.TotalEntries == 0 || !hashMatches)
        {
            await RebuildIndexAsync();
        }
        else
        {
            SetStatus($"Ready — {stats.TotalEntries:N0} items indexed");
            TrayService.UpdateTooltip($"Desktop Search ({stats.TotalEntries:N0} items)");
            IndexUpdated?.Invoke(this, EventArgs.Empty);
        }

        Monitor.Start(Settings);
    }

    private void SetStatus(string status)
    {
        CurrentStatus = status;
        StatusChanged?.Invoke(this, status);
    }

    public async Task RebuildIndexAsync()
    {
        if (!await _rebuildLock.WaitAsync(0))
            return;

        _rebuildCts?.Cancel();
        _rebuildCts = new CancellationTokenSource();
        var ct = _rebuildCts.Token;

        IsIndexing = true;
        SetStatus("Indexing files...");

        try
        {
            var progress = new Progress<IndexProgress>(p =>
            {
                IndexingProgressChanged?.Invoke(this, p);
                SetStatus($"Indexing: {p.FilesScanned:N0} files, {p.FoldersScanned:N0} folders...");
            });

            var (entries, duration) = await _scanner.ScanAsync(Settings, progress, ct);
            uint hash = Settings.ComputeIndexingHash();
            Engine.ReplaceAll(entries, DateTime.UtcNow, duration, hash);

            SetStatus("Saving search index...");
            await Engine.SaveAsync(IndexSettings.DefaultIndexPath, hash, ct);

            var stats = Engine.GetStatistics(IndexSettings.DefaultIndexPath);
            IsIndexing = false;
            SetStatus($"Ready — {stats.TotalEntries:N0} items indexed in {duration.TotalSeconds:F1}s");
            TrayService.UpdateTooltip($"Desktop Search ({stats.TotalEntries:N0} items)");
            IndexUpdated?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            IsIndexing = false;
            SetStatus("Indexing cancelled");
        }
        catch (Exception ex)
        {
            IsIndexing = false;
            SetStatus($"Indexing error: {ex.Message}");
        }
        finally
        {
            IsIndexing = false;
            _rebuildLock.Release();
        }
    }

    public void CancelRebuild() => _rebuildCts?.Cancel();

    public void ApplySettings(IndexSettings updated, bool rebuildRequired)
    {
        Settings = updated;
        Settings.Save();

        HotkeyService.Register(Settings.GlobalHotkey);
        Monitor.Start(Settings);

        if (_widgetWindow is not null)
            _widgetWindow.Topmost = Settings.WidgetAlwaysOnTop;

        if (rebuildRequired)
            _ = RebuildIndexAsync();
    }

    public void ShowMainWindow(string? initialQuery = null)
    {
        _mainWindow ??= new MainWindow(this);
        if (!_mainWindow.IsVisible)
            _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();

        if (!string.IsNullOrWhiteSpace(initialQuery))
            _mainWindow.SetSearchQuery(initialQuery);
    }

    public void ToggleOrFocusWidget()
    {
        var widget = EnsureWidgetWindow();
        if (!widget.IsVisible)
            widget.Show();
        widget.Activate();
        widget.FocusSearchBox();
    }

    public void ToggleWidgetVisibility()
    {
        var widget = EnsureWidgetWindow();
        if (widget.IsVisible)
            widget.Hide();
        else
        {
            widget.Show();
            widget.Activate();
            widget.FocusSearchBox();
        }
    }

    public void ShowSettingsWindow()
    {
        var dlg = new SettingsWindow(this);
        if (_mainWindow is { IsVisible: true })
            dlg.Owner = _mainWindow;
        dlg.ShowDialog();
    }

    public static void OpenFile(string fullPath)
    {
        try
        {
            Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Could not open:\n{fullPath}\n\n{ex.Message}", "Desktop Search",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public static void OpenContainingFolder(string fullPath)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{fullPath}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Could not open folder:\n{ex.Message}", "Desktop Search",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private SearchWidgetWindow EnsureWidgetWindow()
    {
        _widgetWindow ??= new SearchWidgetWindow(this);
        return _widgetWindow;
    }

    private void ScheduleDebouncedSave()
    {
        _saveDebounceCts?.Cancel();
        var cts = new CancellationTokenSource();
        _saveDebounceCts = cts;
        var ct = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(2500, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (ct.IsCancellationRequested || IsExiting)
                return;

            await _saveLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!IsExiting)
                {
                    await Engine.SaveAsync(IndexSettings.DefaultIndexPath, Settings.ComputeIndexingHash())
                        .ConfigureAwait(false);
                }
            }
            catch
            {
                // Ignore transient save errors during background flush.
            }
            finally
            {
                _saveLock.Release();
            }
        });
    }

    public void Shutdown()
    {
        IsExiting = true;
        try
        {
            Engine.SaveAsync(IndexSettings.DefaultIndexPath, Settings.ComputeIndexingHash()).GetAwaiter().GetResult();
        }
        catch
        {
            // Best-effort save on exit.
        }
        Dispose();
        System.Windows.Application.Current.Shutdown();
    }

    public void Dispose()
    {
        _rebuildCts?.Cancel();
        _saveDebounceCts?.Cancel();
        Monitor.Dispose();
        HotkeyService.Dispose();
        TrayService.Dispose();
        Engine.Dispose();
        _rebuildLock.Dispose();
        _saveLock.Dispose();
    }
}
