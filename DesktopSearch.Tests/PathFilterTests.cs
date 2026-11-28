using DesktopSearch.Core.Indexing;
using DesktopSearch.Core.Models;
using Xunit;

namespace DesktopSearch.Tests;

public sealed class PathFilterTests
{
    [Fact]
    public void IsIncluded_RespectsIncludeExcludeFoldersAndPatterns()
    {
        var settings = new IndexSettings
        {
            IncludedFolders = [@"C:\Projects"],
            ExcludedFolders = [@"C:\Projects\Secret"],
            ExcludedPatterns = [@"*\node_modules\*", @"*.tmp"],
            IncludeHiddenFiles = false,
            IncludeSystemFiles = false
        };

        var filter = new PathFilter(settings);

        Assert.True(filter.IsIncluded(@"C:\Projects\App\Program.cs", FileAttributes.Normal));
        Assert.False(filter.IsIncluded(@"C:\Other\Program.cs", FileAttributes.Normal));
        Assert.False(filter.IsIncluded(@"C:\Projects\Secret\keys.txt", FileAttributes.Normal));
        Assert.False(filter.IsIncluded(@"C:\Projects\App\node_modules\pkg\index.js", FileAttributes.Normal));
        Assert.False(filter.IsIncluded(@"C:\Projects\App\build.tmp", FileAttributes.Normal));
        Assert.False(filter.IsIncluded(@"C:\Projects\App\.env", FileAttributes.Hidden));
    }

    [Fact]
    public void IsIncluded_ExcludesProgramDataAppDataNodeModulesAndProfileDotFolders()
    {
        var userProfile = @"C:\Users\jawaid";
        var settings = new IndexSettings
        {
            IncludedFolders = [@"C:\"],
            ExcludedFolders = [@"C:\Windows", @"C:\ProgramData", @"C:\Users\jawaid\AppData"],
            ExcludedPatterns = [@"*\node_modules", @"*\node_modules\*"],
            ExcludeUserProfileDotFolders = true
        };

        var filter = new PathFilter(settings, userProfileOverride: userProfile);

        Assert.False(filter.IsIncluded(@"C:\ProgramData", FileAttributes.Directory));
        Assert.False(filter.IsIncluded(@"C:\ProgramData\SomeApp\data.db", FileAttributes.Normal));
        Assert.False(filter.IsIncluded(@"C:\Users\jawaid\AppData", FileAttributes.Directory));
        Assert.False(filter.IsIncluded(@"C:\Users\jawaid\AppData\Local\Temp\x.log", FileAttributes.Normal));
        Assert.False(filter.IsIncluded(@"C:\Users\jawaid\Projects\web\node_modules", FileAttributes.Directory));
        Assert.False(filter.IsIncluded(@"C:\Users\jawaid\Projects\web\node_modules\react\index.js", FileAttributes.Normal));
        Assert.False(filter.IsIncluded(@"C:\Users\jawaid\.claude", FileAttributes.Directory));
        Assert.False(filter.IsIncluded(@"C:\Users\jawaid\.conda\envs\py\python.exe", FileAttributes.Normal));
        Assert.False(filter.IsIncluded(@"C:\Users\jawaid\.copilot\config.json", FileAttributes.Normal));

        Assert.True(filter.IsIncluded(@"C:\Users\jawaid\Documents\report.pdf", FileAttributes.Normal));
    }
}
