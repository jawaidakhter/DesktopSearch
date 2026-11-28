using System.Text.RegularExpressions;
using DesktopSearch.Core.Models;

namespace DesktopSearch.Core.Indexing;

/// <summary>
/// Evaluates include/exclude folder rules, wildcard patterns, and file attributes.
/// </summary>
public sealed class PathFilter
{
    private readonly string[] _includedRoots;
    private readonly string[] _excludedFolders;
    private readonly (Regex Regex, bool MatchFullPath)[] _excludedPatterns;
    private readonly bool _includeHidden;
    private readonly bool _includeSystem;
    private readonly bool _excludeUserProfileDotFolders;
    private readonly string? _userProfilePrefix;

    public PathFilter(IndexSettings settings, string? userProfileOverride = null)
    {
        _includedRoots = settings.IncludedFolders
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(NormalizePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        _excludedFolders = settings.ExcludedFolders
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(NormalizePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        _excludedPatterns = settings.ExcludedPatterns
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(CompilePattern)
            .ToArray();

        _includeHidden = settings.IncludeHiddenFiles;
        _includeSystem = settings.IncludeSystemFiles;
        _excludeUserProfileDotFolders = settings.ExcludeUserProfileDotFolders;

        var profile = userProfileOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
            _userProfilePrefix = NormalizePath(profile) + Path.DirectorySeparatorChar;
    }

    public IReadOnlyList<string> IncludedRoots => _includedRoots;

    public bool IsIncluded(string fullPath, FileAttributes attributes, bool isRoot = false)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return false;

        if (!isRoot)
        {
            if (!_includeHidden && (attributes & FileAttributes.Hidden) != 0)
                return false;
            if (!_includeSystem && (attributes & FileAttributes.System) != 0)
                return false;
        }

        var normalized = NormalizePath(fullPath);

        if (_includedRoots.Length > 0 && !IsUnderAnyRoot(normalized, _includedRoots))
            return false;

        if (IsUnderAnyRoot(normalized, _excludedFolders))
            return false;

        if (_excludeUserProfileDotFolders &&
            _userProfilePrefix is not null &&
            normalized.StartsWith(_userProfilePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var relative = normalized.AsSpan(_userProfilePrefix.Length);
            if (!relative.IsEmpty && relative[0] == '.')
            {
                bool isDir = (attributes & FileAttributes.Directory) != 0;
                if (isDir || relative.IndexOf(Path.DirectorySeparatorChar) >= 0)
                    return false;
            }
        }

        var fileName = Path.GetFileName(normalized);
        foreach (var (regex, matchFullPath) in _excludedPatterns)
        {
            if (matchFullPath)
            {
                if (regex.IsMatch(normalized))
                    return false;
            }
            else if (!string.IsNullOrEmpty(fileName) && regex.IsMatch(fileName))
            {
                return false;
            }
        }

        return true;
    }

    private static (Regex Regex, bool MatchFullPath) CompilePattern(string rawPattern)
    {
        var trimmed = rawPattern.Trim().Replace('/', '\\');
        bool matchFullPath = trimmed.Contains('\\');
        var escaped = Regex.Escape(trimmed)
            .Replace(@"\*", ".*")
            .Replace(@"\?", ".");
        var regex = new Regex($"^{escaped}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        return (regex, matchFullPath);
    }

    public static string NormalizePath(string path)
    {
        var full = Path.GetFullPath(path.Trim());
        var root = Path.GetPathRoot(full);
        if (!string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return full;
    }

    private static bool IsUnderAnyRoot(string normalizedPath, string[] roots)
    {
        foreach (var root in roots)
        {
            if (normalizedPath.Equals(root, StringComparison.OrdinalIgnoreCase))
                return true;

            if (root.EndsWith(Path.DirectorySeparatorChar))
            {
                if (normalizedPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            else if (normalizedPath.Length > root.Length &&
                     normalizedPath[root.Length] == Path.DirectorySeparatorChar &&
                     normalizedPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
