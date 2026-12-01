using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;
using Pinpoint.Core;

namespace Pinpoint.App;

/// <summary>
/// Start with Windows (the per-user Run key) and the Start menu shortcut. Both live in the user's profile only and follow
/// Pinpoint.exe if its folder is moved.
/// </summary>
internal static class WindowsIntegration
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string StartupApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    public const string ValueName = "Pinpoint";

    public static string StartMenuShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs, Environment.SpecialFolderOption.DoNotVerify), "Pinpoint.lnk");

    /// <summary>The running Pinpoint.exe, or null when hosted some other way (dotnet, a test runner), so nothing gets registered.</summary>
    public static string? ExePath =>
        Environment.ProcessPath is { } p && string.Equals(Path.GetFileName(p), "Pinpoint.exe", StringComparison.OrdinalIgnoreCase) ? p : null;

    // MARK: Pure helpers

    public static string RunCommand(string exe) => $"\"{exe}\"";

    /// <summary>The program a Run-key command starts: the quoted part, or everything up to ".exe".</summary>
    public static string? ExeOf(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var c = command.Trim();
        if (c.StartsWith('"'))
        {
            int end = c.IndexOf('"', 1);
            return end > 1 ? c[1..end] : null;
        }
        int exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? c[..(exe + 4)] : c;
    }

    public static bool SamePath(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    public static bool PointsTo(string? command, string exe) => SamePath(ExeOf(command), exe);

    /// <summary>Task Manager's "Disabled" state: StartupApproved data whose first byte is odd.</summary>
    public static bool IsDisabledByUser(byte[]? approved) => approved is { Length: > 0 } && (approved[0] & 1) == 1;

    public enum LinkAction { None, Create, Update, Delete }

    /// <summary>What to do with the shortcut given the setting and where an existing one points. Never deletes another program's shortcut.</summary>
    public static LinkAction Decide(bool wanted, bool exists, string? target, string exe) =>
        wanted ? (!exists ? LinkAction.Create : SamePath(target, exe) ? LinkAction.None : LinkAction.Update)
               : (exists && SamePath(target, exe) ? LinkAction.Delete : LinkAction.None);

    // MARK: Start with Windows

    public static bool StartWithWindows
    {
        get
        {
            if (ExePath is null) return false;
            try
            {
                using var run = Registry.CurrentUser.OpenSubKey(RunKey);
                if (run?.GetValue(ValueName) is not string) return false;
                using var approved = Registry.CurrentUser.OpenSubKey(StartupApprovedKey);
                return !IsDisabledByUser(approved?.GetValue(ValueName) as byte[]);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                PinpointLog.App.Error($"couldn't read the startup setting: {e.Message}");
                return false;
            }
        }
    }

    /// <summary>Turns starting at sign-in on or off. Returns false (and logs) if Windows refused.</summary>
    public static bool SetStartWithWindows(bool on)
    {
        if (ExePath is not { } exe) return false;
        try
        {
            SetRunValue(RunKey, on ? RunCommand(exe) : null);
            // Turning it on here also clears a "Disabled" mark from Task Manager, so the checkbox means what it says.
            using var approved = Registry.CurrentUser.OpenSubKey(StartupApprovedKey, writable: true);
            approved?.DeleteValue(ValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            PinpointLog.App.Error($"couldn't change the startup setting: {e.Message}");
            return false;
        }
    }

    public static string? GetRunValue(string keyPath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        return key?.GetValue(ValueName) as string;
    }

    /// <summary>Writes (or with null, removes) Pinpoint's value under an HKCU key.</summary>
    public static void SetRunValue(string keyPath, string? command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
        if (command is null) key.DeleteValue(ValueName, throwOnMissingValue: false);
        else key.SetValue(ValueName, command, RegistryValueKind.String);
    }

    /// <summary>The folder was moved: point an existing startup entry at this copy. Returns true if it changed.</summary>
    public static bool RefreshRunValue(string keyPath, string exe)
    {
        var current = GetRunValue(keyPath);
        if (current is null || PointsTo(current, exe)) return false;
        SetRunValue(keyPath, RunCommand(exe));
        return true;
    }

    // MARK: Start menu shortcut

    /// <summary>Where a shortcut points, or null if it can't be read.</summary>
    public static string? ShortcutTarget(string lnk)
    {
        if (!File.Exists(lnk)) return null;
        object? obj = null;
        try
        {
            obj = new Native.ShellLink();
            ((IPersistFile)obj).Load(lnk, 0);
            var sb = new StringBuilder(1024);
            ((Native.IShellLinkW)obj).GetPath(sb, sb.Capacity, IntPtr.Zero, Native.SLGP_RAWPATH);
            return sb.Length > 0 ? sb.ToString() : null;
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidCastException)
        {
            PinpointLog.App.Error($"couldn't read the shortcut {lnk}: {e.Message}");
            return null;
        }
        finally { if (obj is not null) Marshal.FinalReleaseComObject(obj); }
    }

    /// <summary>Writes a shortcut to <paramref name="exe"/> with its icon and folder.</summary>
    public static void WriteShortcut(string lnk, string exe)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnk)!);
        object obj = new Native.ShellLink();
        try
        {
            var link = (Native.IShellLinkW)obj;
            link.SetPath(exe);
            link.SetWorkingDirectory(Path.GetDirectoryName(exe) ?? "");
            link.SetIconLocation(exe, 0);
            link.SetDescription("Screenshots and markup for your AI agent");
            ((IPersistFile)obj).Save(lnk, true);
        }
        finally { Marshal.FinalReleaseComObject(obj); }
    }

    /// <summary>Makes the shortcut at <paramref name="lnk"/> match the setting. Returns what it did.</summary>
    public static LinkAction SyncShortcut(string lnk, bool wanted, string exe)
    {
        bool exists = File.Exists(lnk);
        var action = Decide(wanted, exists, exists ? ShortcutTarget(lnk) : null, exe);
        switch (action)
        {
            case LinkAction.Create or LinkAction.Update: WriteShortcut(lnk, exe); break;
            case LinkAction.Delete: File.Delete(lnk); break;
        }
        return action;
    }

    /// <summary>Launch and settings changes: the Start menu entry follows the setting and both entries follow a moved folder.</summary>
    public static void Sync(bool startMenuShortcut)
    {
        if (ExePath is not { } exe) return;
        try { if (RefreshRunValue(RunKey, exe)) PinpointLog.App.Info("startup entry now points to this copy of Pinpoint"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            PinpointLog.App.Error($"couldn't update the startup entry: {e.Message}");
        }
        try
        {
            var action = SyncShortcut(StartMenuShortcutPath, startMenuShortcut, exe);
            if (action != LinkAction.None) PinpointLog.App.Info($"Start menu shortcut: {action}");
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException)
        {
            PinpointLog.App.Error($"couldn't update the Start menu shortcut: {e.Message}");
        }
    }
}
