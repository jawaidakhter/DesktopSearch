using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DesktopSearch.Core.Models;

/// <summary>
/// Persisted user configuration for indexing, exclusions, and the desktop widget.
/// </summary>
public sealed class IndexSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private const int CurrentDefaultsVersion = 3;

    public int DefaultsVersion { get; set; } = CurrentDefaultsVersion;

    public List<string> IncludedFolders { get; set; } = GetDefaultIncludedFolders();

    public List<string> ExcludedFolders { get; set; } = GetDefaultExcludedFolders();

    public List<string> ExcludedPatterns { get; set; } = GetDefaultExcludedPatterns();

    public static List<string> GetDefaultExcludedFolders()
    {
        var list = new List<string> { @"C:\Windows" };

        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (!string.IsNullOrWhiteSpace(programData))
            list.Add(programData);
        else
            list.Add(@"C:\ProgramData");

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
            list.Add(Path.Combine(userProfile, "AppData"));

        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<string> GetDefaultExcludedPatterns()
    {
        var list = new List<string>
        {
            @"*\$Recycle.Bin",
            @"*\$Recycle.Bin\*",
            @"*\System Volume Information",
            @"*\System Volume Information\*",
            @"*\ProgramData",
            @"*\ProgramData\*",
            @"*\AppData",
            @"*\AppData\*",
            @"*\node_modules",
            @"*\node_modules\*",
            @"*\.git",
            @"*\.git\*",
            @"*\bin\Debug\*",
            @"*\bin\Release\*",
            @"*\obj\*",
            @"*.tmp"
        };

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            list.Add(Path.Combine(userProfile, ".*") + @"\*");
        }

        return list;
    }

    public bool IncludeHiddenFiles { get; set; } = false;
    public bool IncludeSystemFiles { get; set; } = false;

    public bool ShowDesktopWidgetOnStartup { get; set; } = false;
    public bool WidgetAlwaysOnTop { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public string GlobalHotkey { get; set; } = "Ctrl+Space";

    public double WidgetLeft { get; set; } = -1;
    public double WidgetTop { get; set; } = 60;

    public static string DefaultDataDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DesktopSearch");

    public static string DefaultSettingsPath =>
        Path.Combine(DefaultDataDirectory, "settings.json");

    public static string DefaultIndexPath =>
        Path.Combine(DefaultDataDirectory, "index.bin");

    public static List<string> GetDefaultIncludedFolders()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile) && Directory.Exists(userProfile))
        {
            return [userProfile];
        }

        return DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => d.RootDirectory.FullName)
            .ToList();
    }

    /// <summary>
    /// Computes a deterministic hash of indexing-relevant settings so stale index files are detected.
    /// </summary>
    public uint ComputeIndexingHash()
    {
        var sb = new StringBuilder();
        foreach (var f in IncludedFolders.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            sb.Append("INC:").Append(f.ToUpperInvariant()).Append('|');
        foreach (var f in ExcludedFolders.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            sb.Append("EXF:").Append(f.ToUpperInvariant()).Append('|');
        foreach (var p in ExcludedPatterns.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            sb.Append("EXP:").Append(p.ToUpperInvariant()).Append('|');
        sb.Append("HID:").Append(IncludeHiddenFiles).Append('|');
        sb.Append("SYS:").Append(IncludeSystemFiles).Append('|');
        sb.Append("EXD:").Append(ExcludeUserProfileDotFolders);

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return BitConverter.ToUInt32(bytes, 0);
    }

    public bool ExcludeUserProfileDotFolders { get; set; } = true;

    public static IndexSettings Load(string? path = null)
    {
        var filePath = path ?? DefaultSettingsPath;
        try
        {
            if (File.Exists(filePath))
            {
                var json = File.ReadAllText(filePath);
                var loaded = JsonSerializer.Deserialize<IndexSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    if (loaded.DefaultsVersion < CurrentDefaultsVersion)
                    {
                        foreach (var f in GetDefaultExcludedFolders())
                        {
                            if (!loaded.ExcludedFolders.Contains(f, StringComparer.OrdinalIgnoreCase))
                                loaded.ExcludedFolders.Add(f);
                        }
                        foreach (var p in GetDefaultExcludedPatterns())
                        {
                            if (!loaded.ExcludedPatterns.Contains(p, StringComparer.OrdinalIgnoreCase))
                                loaded.ExcludedPatterns.Add(p);
                        }
                        loaded.ExcludeUserProfileDotFolders = true;
                        if (loaded.DefaultsVersion < 3)
                            loaded.ShowDesktopWidgetOnStartup = false;
                        loaded.DefaultsVersion = CurrentDefaultsVersion;
                        loaded.Save(filePath);
                    }
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults if settings file is corrupted.
        }

        var defaults = new IndexSettings();
        defaults.Save(filePath);
        return defaults;
    }

    public void Save(string? path = null)
    {
        var filePath = path ?? DefaultSettingsPath;
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(this, JsonOptions);
        var tmp = filePath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, filePath, overwrite: true);
    }
}
