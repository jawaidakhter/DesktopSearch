using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopSearch.Services;

/// <summary>
/// Extracts and caches Windows shell icons for files and folders without leaking GDI handles.
/// </summary>
public sealed class IconCacheService
{
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_SMALLICON = 0x000000001;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbSizeFileInfo,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly ConcurrentDictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public ImageSource? GetIcon(string fullPath, string extension, bool isDirectory)
    {
        string key = isDirectory
            ? "<DIR>"
            : extension is "exe" or "ico" or "lnk"
                ? fullPath
                : string.IsNullOrEmpty(extension) ? "<FILE>" : "." + extension;

        return _cache.GetOrAdd(key, _ => ExtractIcon(fullPath, key, isDirectory));
    }

    private static ImageSource? ExtractIcon(string fullPath, string key, bool isDirectory)
    {
        var shfi = new SHFILEINFO();
        uint attrs = isDirectory ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL;
        uint flags = SHGFI_ICON | SHGFI_SMALLICON | SHGFI_USEFILEATTRIBUTES;

        string target = isDirectory
            ? "folder"
            : key.StartsWith('.') ? "file" + key : fullPath;

        if (key is "<FILE>")
            target = "file";

        // For .exe/.ico/.lnk, try reading the actual file icon without USEFILEATTRIBUTES if it exists.
        if (!isDirectory && key == fullPath && File.Exists(fullPath))
            flags = SHGFI_ICON | SHGFI_SMALLICON;

        IntPtr res = SHGetFileInfo(target, attrs, ref shfi, (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
        if (res == IntPtr.Zero || shfi.hIcon == IntPtr.Zero)
            return null;

        try
        {
            var img = Imaging.CreateBitmapSourceFromHIcon(
                shfi.hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            img.Freeze();
            return img;
        }
        finally
        {
            DestroyIcon(shfi.hIcon);
        }
    }
}
