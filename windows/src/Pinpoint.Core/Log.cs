using System.Diagnostics;
using System.Globalization;

namespace Pinpoint.Core;

/// <summary>Pinpoint's log, tagged with the app id and a category so it's easy to filter and attach to bug reports.</summary>
public static class PinpointLog
{
    public const string Subsystem = "app.pinpoint.Pinpoint";

    /// <summary>When true, lines are also appended to Logs\pinpoint.log. The app turns this on at startup.</summary>
    public static bool WriteToFile { get; set; }

    public static readonly Logger App = new("app");
    public static readonly Logger Capture = new("capture");
    public static readonly Logger Ai = new("ai");
    public static readonly Logger Storage = new("storage");
    public static readonly Logger Account = new("account");

    public static string LogFile => Path.Combine(AppPaths.LogsDir, "pinpoint.log");

    private static readonly object FileLock = new();
    private const long MaxBytes = 2_000_000;

    internal static void Write(string category, string level, string message)
    {
        var line = string.Create(CultureInfo.InvariantCulture,
            $"{DateTime.UtcNow:yyyy-MM-dd'T'HH:mm:ss.fff'Z'} [{Subsystem}:{category}] {level}: {message}");
        Debug.WriteLine(line);
        if (!WriteToFile) return;
        lock (FileLock)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.LogsDir);
                var info = new FileInfo(LogFile);
                if (info.Exists && info.Length > MaxBytes) File.Move(LogFile, LogFile + ".1", overwrite: true);
                File.AppendAllText(LogFile, line + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

public sealed class Logger(string category)
{
    public string Category { get; } = category;
    public void Info(string message) => PinpointLog.Write(Category, "info", message);
    public void Error(string message) => PinpointLog.Write(Category, "error", message);
    public void Debug(string message) => PinpointLog.Write(Category, "debug", message);
}
