using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Pinpoint.Core;

/// <summary>Where Pinpoint keeps its own files. Changing these orphans users' settings, keys and logs.</summary>
public static class AppPaths
{
    public static string DataDir { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Pinpoint");

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string SecretsDir => Path.Combine(DataDir, "Secrets");
    public static string LogsDir => Path.Combine(DataDir, "Logs");
}

/// <summary>A small persisted key-value store (the Windows stand-in for UserDefaults). Thread-safe.</summary>
public sealed class KeyValueStore
{
    private readonly string _path;
    private readonly object _lock = new();
    private Dictionary<string, JsonValue>? _values;

    public KeyValueStore(string path) { _path = path; }

    public static KeyValueStore Default { get; set; } = new(AppPaths.SettingsFile);

    private Dictionary<string, JsonValue> Values
    {
        get
        {
            if (_values is not null) return _values;
            _values = new Dictionary<string, JsonValue>(StringComparer.Ordinal);
            try
            {
                if (File.Exists(_path) && JsonValue.TryParse(File.ReadAllBytes(_path)) is { ObjectValue: { } o })
                    foreach (var kv in o) _values[kv.Key] = kv.Value;
            }
            catch (IOException e) { PinpointLog.Storage.Error($"couldn't read settings: {e.Message}"); }
            return _values;
        }
    }

    public JsonValue? Get(string key) { lock (_lock) return Values.TryGetValue(key, out var v) ? v : null; }

    public string? GetString(string key) => Get(key)?.StringValue;
    public bool? GetBool(string key) => Get(key)?.BoolValue;
    public double? GetDouble(string key) => Get(key)?.DoubleValue;

    /// <summary>Sets (or with null, removes) a value and saves the file.</summary>
    public void Set(string key, JsonValue? value)
    {
        lock (_lock)
        {
            if (value is null) Values.Remove(key); else Values[key] = value;
            try { AtomicFile.WriteAllBytes(_path, JsonValue.Obj(Values).ToBytes()); }
            catch (IOException e) { PinpointLog.Storage.Error($"couldn't save settings: {e.Message}"); }
            catch (UnauthorizedAccessException e) { PinpointLog.Storage.Error($"couldn't save settings: {e.Message}"); }
        }
    }
}

/// <summary>Stores API keys and sign-in tokens (the Windows stand-in for the macOS Keychain).</summary>
public interface ISecretStore
{
    /// <summary>The stored value, or "" when there is none.</summary>
    string Get(string account);

    /// <summary>Stores a value; an empty value deletes it. Returns false if it couldn't be saved.</summary>
    bool Set(string value, string account);
}

public static class SecretStore
{
    public static ISecretStore Default { get; set; } =
        OperatingSystem.IsWindows() ? new DpapiSecretStore(AppPaths.SecretsDir) : new MemorySecretStore();
}

public sealed class MemorySecretStore : ISecretStore
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly object _lock = new();

    public string Get(string account) { lock (_lock) return _values.TryGetValue(account, out var v) ? v : ""; }

    public bool Set(string value, string account)
    {
        lock (_lock) { if (value.Length == 0) _values.Remove(account); else _values[account] = value; }
        return true;
    }
}

/// <summary>
/// Each secret is a file encrypted with Windows DPAPI for the current user, so only this Windows account can read it.
/// Credential Manager isn't used because sign-in tokens exceed its 2.5 KB limit.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretStore : ISecretStore
{
    private readonly string _dir;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("app.pinpoint.secrets");

    public DpapiSecretStore(string dir) { _dir = dir; }

    private string FileFor(string account)
    {
        var safe = new StringBuilder();
        foreach (var c in account) safe.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_');
        return Path.Combine(_dir, safe + ".bin");
    }

    public string Get(string account)
    {
        try
        {
            var path = FileFor(account);
            if (!File.Exists(path)) return "";
            return Encoding.UTF8.GetString(Dpapi.Unprotect(File.ReadAllBytes(path), Entropy));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            PinpointLog.Account.Error($"couldn't read a saved key: {e.Message}");
            return "";
        }
    }

    public bool Set(string value, string account)
    {
        try
        {
            var path = FileFor(account);
            if (value.Length == 0) { if (File.Exists(path)) File.Delete(path); return true; }
            AtomicFile.WriteAllBytes(path, Dpapi.Protect(Encoding.UTF8.GetBytes(value), Entropy));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            PinpointLog.Account.Error($"couldn't save a key: {e.Message}");
            return false;
        }
    }
}

[SupportedOSPlatform("windows")]
internal static class Dpapi
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int Size; public IntPtr Data; }

    private const int UiForbidden = 0x1;

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob input, string? description, ref DataBlob entropy, IntPtr reserved,
                                                IntPtr prompt, int flags, out DataBlob output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, ref DataBlob entropy, IntPtr reserved,
                                                  IntPtr prompt, int flags, out DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);

    public static byte[] Protect(byte[] data, byte[] entropy) => Run(data, entropy, protect: true);
    public static byte[] Unprotect(byte[] data, byte[] entropy) => Run(data, entropy, protect: false);

    private static byte[] Run(byte[] data, byte[] entropy, bool protect)
    {
        var inH = GCHandle.Alloc(data, GCHandleType.Pinned);
        var enH = GCHandle.Alloc(entropy, GCHandleType.Pinned);
        try
        {
            var input = new DataBlob { Size = data.Length, Data = inH.AddrOfPinnedObject() };
            var ent = new DataBlob { Size = entropy.Length, Data = enH.AddrOfPinnedObject() };
            bool ok = protect
                ? CryptProtectData(ref input, "Pinpoint", ref ent, IntPtr.Zero, IntPtr.Zero, UiForbidden, out var output)
                : CryptUnprotectData(ref input, IntPtr.Zero, ref ent, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally { LocalFree(output.Data); }
        }
        finally { inH.Free(); enH.Free(); }
    }
}

/// <summary>Sends folders to the Recycle Bin on Windows so a deleted capture can be restored.</summary>
public static class RecycleBin
{
    /// <summary>Moves <paramref name="path"/> to the Recycle Bin (or, off Windows, into <paramref name="fallbackDir"/>). Returns the new location if known.</summary>
    public static string? Send(string path, string fallbackDir)
    {
        if (OperatingSystem.IsWindows()) { Shell.Recycle(path); return null; }
        Directory.CreateDirectory(fallbackDir);
        var dest = Path.Combine(fallbackDir, $"{Path.GetFileName(path)}-{DateTime.UtcNow:yyyyMMddHHmmssfff}");
        Directory.Move(path, dest);
        return dest;
    }

    [SupportedOSPlatform("windows")]
    private static class Shell
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShFileOp
        {
            public IntPtr Hwnd;
            public uint Func;
            public string From;
            public string? To;
            public ushort Flags;
            public bool AnyAborted;
            public IntPtr NameMappings;
            public string? ProgressTitle;
        }

        private const uint FoDelete = 3;
        private const ushort FofSilent = 0x4, FofNoConfirmation = 0x10, FofAllowUndo = 0x40, FofNoErrorUi = 0x400;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation(ref ShFileOp op);

        public static void Recycle(string path)
        {
            var op = new ShFileOp
            {
                Func = FoDelete,
                From = Path.GetFullPath(path) + "\0\0",
                Flags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi,
            };
            int rc = SHFileOperation(ref op);
            if (rc != 0 || op.AnyAborted) throw new IOException($"Couldn't move the capture to the Recycle Bin (error {rc}).");
        }
    }
}
