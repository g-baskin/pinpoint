using Microsoft.Win32;
using Pinpoint.App;

namespace Pinpoint.App.Tests;

public class WindowsIntegrationTests
{
    [Theory]
    [InlineData("\"C:\\Apps\\Pinpoint\\Pinpoint.exe\"", "C:\\Apps\\Pinpoint\\Pinpoint.exe")]
    [InlineData("\"C:\\My Apps\\Pinpoint.exe\" --tray", "C:\\My Apps\\Pinpoint.exe")]
    [InlineData("C:\\Apps\\Pinpoint.exe --tray", "C:\\Apps\\Pinpoint.exe")]
    [InlineData("C:\\Apps\\Pinpoint", "C:\\Apps\\Pinpoint")]
    public void ReadsTheProgramFromARunCommand(string command, string exe) => Assert.Equal(exe, WindowsIntegration.ExeOf(command));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\"")]
    public void IgnoresEmptyRunCommands(string? command) => Assert.Null(WindowsIntegration.ExeOf(command));

    [Fact]
    public void QuotesTheExeSoSpacesInTheFolderWork()
    {
        var cmd = WindowsIntegration.RunCommand(@"C:\Users\Jo Smith\Pinpoint\Pinpoint.exe");
        Assert.Equal("\"C:\\Users\\Jo Smith\\Pinpoint\\Pinpoint.exe\"", cmd);
        Assert.True(WindowsIntegration.PointsTo(cmd, @"c:\users\jo smith\pinpoint\PINPOINT.EXE"));
        Assert.False(WindowsIntegration.PointsTo(cmd, @"D:\Pinpoint\Pinpoint.exe"));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(new byte[] { 2, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 6, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 3, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 7, 0, 0, 0 }, true)]
    public void ReadsTaskManagersDisabledMark(byte[]? data, bool disabled) => Assert.Equal(disabled, WindowsIntegration.IsDisabledByUser(data));

    [Theory]
    [InlineData(true, false, null, nameof(WindowsIntegration.LinkAction.Create))]
    [InlineData(true, true, @"C:\Pinpoint\Pinpoint.exe", nameof(WindowsIntegration.LinkAction.None))]
    [InlineData(true, true, @"C:\Old\Pinpoint.exe", nameof(WindowsIntegration.LinkAction.Update))]
    [InlineData(true, true, null, nameof(WindowsIntegration.LinkAction.Update))]
    [InlineData(false, true, @"C:\Pinpoint\Pinpoint.exe", nameof(WindowsIntegration.LinkAction.Delete))]
    [InlineData(false, true, @"C:\Other\Pinpoint.exe", nameof(WindowsIntegration.LinkAction.None))]
    [InlineData(false, false, null, nameof(WindowsIntegration.LinkAction.None))]
    public void DecidesWhatToDoWithTheShortcut(bool wanted, bool exists, string? target, string expected) =>
        Assert.Equal(expected, WindowsIntegration.Decide(wanted, exists, target, @"C:\Pinpoint\Pinpoint.exe").ToString());

    [Fact]
    public void ShortcutFollowsTheSettingAndAMovedFolder()
    {
        using var dir = new TempDir();
        string Exe(string folder)
        {
            var path = Path.Combine(dir.Path, folder, "Pinpoint.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, []);
            return path;
        }
        var first = Exe("First");
        var moved = Exe("Moved Here");
        var lnk = Path.Combine(dir.Path, "Start Menu", "Pinpoint.lnk");

        Assert.Equal(WindowsIntegration.LinkAction.Create, WindowsIntegration.SyncShortcut(lnk, true, first));
        Assert.True(WindowsIntegration.SamePath(first, WindowsIntegration.ShortcutTarget(lnk)));
        Assert.Equal(WindowsIntegration.LinkAction.None, WindowsIntegration.SyncShortcut(lnk, true, first));
        Assert.Equal(WindowsIntegration.LinkAction.Update, WindowsIntegration.SyncShortcut(lnk, true, moved));
        Assert.True(WindowsIntegration.SamePath(moved, WindowsIntegration.ShortcutTarget(lnk)));
        // Turned off from another copy: someone else's shortcut stays.
        Assert.Equal(WindowsIntegration.LinkAction.None, WindowsIntegration.SyncShortcut(lnk, false, first));
        Assert.True(File.Exists(lnk));
        Assert.Equal(WindowsIntegration.LinkAction.Delete, WindowsIntegration.SyncShortcut(lnk, false, moved));
        Assert.False(File.Exists(lnk));
    }

    [Fact]
    public void RunValueFollowsAMovedFolder()
    {
        const string parent = @"Software\Pinpoint.Tests";
        var key = $@"{parent}\{Guid.NewGuid():N}";
        try
        {
            Assert.False(WindowsIntegration.RefreshRunValue(key, @"C:\New\Pinpoint.exe"));
            Assert.Null(WindowsIntegration.GetRunValue(key));

            WindowsIntegration.SetRunValue(key, WindowsIntegration.RunCommand(@"C:\Old\Pinpoint.exe"));
            Assert.True(WindowsIntegration.RefreshRunValue(key, @"C:\New\Pinpoint.exe"));
            Assert.Equal("\"C:\\New\\Pinpoint.exe\"", WindowsIntegration.GetRunValue(key));
            Assert.False(WindowsIntegration.RefreshRunValue(key, @"C:\New\Pinpoint.exe"));

            WindowsIntegration.SetRunValue(key, null);
            Assert.Null(WindowsIntegration.GetRunValue(key));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
            using var p = Registry.CurrentUser.OpenSubKey(parent);
            if (p is { SubKeyCount: 0, ValueCount: 0 }) Registry.CurrentUser.DeleteSubKey(parent, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void TheTestRunnerIsNeverRegistered()
    {
        Assert.Null(WindowsIntegration.ExePath);
        Assert.False(WindowsIntegration.SetStartWithWindows(true));
        Assert.False(WindowsIntegration.StartWithWindows);
    }
}
