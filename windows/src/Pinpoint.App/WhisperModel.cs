using System.IO;
using System.Windows;
using System.Windows.Controls;
using Pinpoint.Core;

namespace Pinpoint.App;

/// <summary>The transcript model on this PC: asks before downloading it, downloads with progress and a checksum, and removes it.</summary>
internal static class WhisperModel
{
    public enum Availability { Installed, Declined, Failed }

    public static TranscriptModelInfo Info => TranscriptModelInfo.Base;
    public static string ModelPath => Path.Combine(AppPaths.DataDir, "Models", Info.FileName);
    public static bool IsInstalled => ModelDownload.IsInstalled(ModelPath, Info);
    public static bool IsDownloading => _download is not null;
    public static event Action? Changed;
    private static Task<Availability>? _download;
    private static bool _verified;

    /// <summary>Checks the model's SHA-256 once per run before native code first loads it (a same-size file could have been swapped).</summary>
    public static bool VerifyOnce()
    {
        if (_verified) return true;
        _verified = ModelDownload.Verify(ModelPath, Info);
        return _verified;
    }

    /// <summary>
    /// The model, downloading it first if the user agrees. Without <paramref name="userAsked"/> (after a recording) a past "no"
    /// is remembered and nothing is shown. UI thread only.
    /// </summary>
    public static async Task<Availability> EnsureAsync(Window? owner, bool userAsked)
    {
        if (IsInstalled) return Availability.Installed;
        if (_download is { } running) return await running;
        if (!userAsked && AppSettings.Shared.DeclinedTranscriptModel) return Availability.Declined;
        const string title = "Add transcripts to recordings?";
        var text = "Pinpoint can write down what you say in a recording, so the handoff for your coding agent includes it. "
                 + $"It's transcribed on this PC with a speech model that needs a one-time {Info.SizeLabel} download from Hugging Face (huggingface.co).\n\n"
                 + "Your recordings and voice never leave this PC.\n\nDownload the model now? You can also do this later in Settings → Recording.";
        var answer = owner is null
            ? MessageBox.Show(text, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : MessageBox.Show(owner, text, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            AppSettings.Shared.DeclinedTranscriptModel = true;
            return Availability.Declined;
        }
        AppSettings.Shared.DeclinedTranscriptModel = false;
        _download = Download(owner);
        try { return await _download; }
        finally
        {
            _download = null;
            Changed?.Invoke();
        }
    }

    private static async Task<Availability> Download(Window? owner)
    {
        using var cts = new CancellationTokenSource();
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 16, Width = 360 };
        var label = Ui.Label($"Downloading the transcript model ({Info.SizeLabel})…");
        var cancel = Ui.Button("Cancel", () => cts.Cancel());
        cancel.HorizontalAlignment = HorizontalAlignment.Right;
        cancel.Margin = new Thickness(0, 12, 0, 0);
        var window = new Window
        {
            Title = "Pinpoint", SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner, Owner = owner,
            Content = new StackPanel { Margin = new Thickness(18), Children = { label, new Border { Height = 10 }, bar, cancel } },
        };
        System.Windows.Automation.AutomationProperties.SetName(bar, "Download progress");
        window.Closing += (_, _) => cts.Cancel();
        window.Show();
        var progress = new Progress<double>(v => bar.Value = v);
        try
        {
            await ModelDownload.DownloadAsync(ModelDownload.Client, Info, ModelPath, progress, cts.Token);
            PinpointLog.App.Info("transcript model downloaded");
            return Availability.Installed;
        }
        catch (OperationCanceledException)
        {
            return Availability.Failed;
        }
        catch (Exception e) when (e is ModelDownloadException or UnauthorizedAccessException or IOException)
        {
            PinpointLog.App.Error($"transcript model download failed: {e.Message}");
            AppController.ShowError("Couldn't download the transcript model", e.Message);
            return Availability.Failed;
        }
        finally { window.Close(); }
    }

    public static void Remove()
    {
        _verified = false;
        try { if (File.Exists(ModelPath)) File.Delete(ModelPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppController.ShowError("Couldn't remove the transcript model", e.Message);
        }
        Changed?.Invoke();
    }
}
