using System.Windows.Media;
using DesktopSearch.Core.Models;
using DesktopSearch.Services;

namespace DesktopSearch.ViewModels;

public sealed class SearchResultItemViewModel
{
    private readonly IconCacheService _iconCache;
    private ImageSource? _icon;
    private bool _iconLoaded;

    public SearchResultItemViewModel(IndexedEntry entry, IconCacheService iconCache)
    {
        Entry = entry;
        _iconCache = iconCache;
    }

    public IndexedEntry Entry { get; }
    public string Name => Entry.Name;
    public string DirectoryPath => Entry.IsDirectory ? Entry.FullPath : Entry.DirectoryPath;
    public string FullPath => Entry.FullPath;
    public string Extension => Entry.IsDirectory ? "Folder" : Entry.Extension.ToUpperInvariant();
    public bool IsDirectory => Entry.IsDirectory;

    public string SizeDisplay => Entry.IsDirectory ? string.Empty : FormatSize(Entry.SizeBytes);

    public string ModifiedDisplay => Entry.ModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    public ImageSource? Icon
    {
        get
        {
            if (!_iconLoaded)
            {
                _iconLoaded = true;
                _icon = _iconCache.GetIcon(Entry.FullPath, Entry.Extension, Entry.IsDirectory);
            }
            return _icon;
        }
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:F1} KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:F1} MB";
        double gb = mb / 1024.0;
        return $"{gb:F2} GB";
    }
}
