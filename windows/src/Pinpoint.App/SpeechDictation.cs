using System.Diagnostics;
using System.Windows;
using Pinpoint.Core;
using Windows.Media.SpeechRecognition;

namespace Pinpoint.App;

/// <summary>Speech-to-text for notes with Windows speech recognition. UI thread only.</summary>
internal sealed class SpeechDictation : Observable
{
    public static SpeechDictation Shared { get; } = new();

    private SpeechRecognizer? _rec;
    private string _final = "";
    private Action<string, bool>? _onUpdate;
    private bool _listening;
    private string? _lastError;

    // HRESULT when "Online speech recognition" is off in Windows privacy settings.
    private const int SpeechPrivacyDeclined = unchecked((int)0x80045509);

    public bool IsListening { get => _listening; private set => Set(ref _listening, value); }
    public string? LastError { get => _lastError; private set => Set(ref _lastError, value); }

    private int _session;

    /// <summary>Starts listening. <paramref name="onUpdate"/>(text, isFinal) receives this session's running transcript.</summary>
    public async Task StartAsync(TimeSpan? stopAfterSilence, Action<string, bool> onUpdate)
    {
        Stop();
        // Taken before the first await, so a Stop() or another Start() while the recognizer is loading cancels this one.
        int session = ++_session;
        LastError = null;
        _final = "";
        var dispatcher = Application.Current.Dispatcher;
        SpeechRecognizer? rec = null;
        try
        {
            rec = new SpeechRecognizer();
            var compiled = await rec.CompileConstraintsAsync();
            if (session != _session) { rec.Dispose(); return; }
            if (compiled.Status != SpeechRecognitionResultStatus.Success)
            {
                LastError = $"Speech recognition isn't available right now ({compiled.Status}).";
                rec.Dispose();
                return;
            }
            rec.Timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(8);
            rec.ContinuousRecognitionSession.AutoStopSilenceTimeout = stopAfterSilence ?? TimeSpan.FromMinutes(2);
            var r = rec;
            r.HypothesisGenerated += (_, e) => dispatcher.BeginInvoke(() =>
            {
                if (ReferenceEquals(_rec, r)) _onUpdate?.Invoke(Join(_final, e.Hypothesis.Text), false);
            });
            r.ContinuousRecognitionSession.ResultGenerated += (_, e) => dispatcher.BeginInvoke(() =>
            {
                if (!ReferenceEquals(_rec, r) || e.Result.Confidence == SpeechRecognitionConfidence.Rejected) return;
                _final = Join(_final, e.Result.Text);
                _onUpdate?.Invoke(_final, false);
            });
            r.ContinuousRecognitionSession.Completed += (session2, e) => dispatcher.BeginInvoke(() =>
            {
                if (!ReferenceEquals(_rec, r)) return;
                if (e.Status is not (SpeechRecognitionResultStatus.Success or SpeechRecognitionResultStatus.TimeoutExceeded or SpeechRecognitionResultStatus.UserCanceled))
                    LastError = Explain(e.Status);
                _ = StopSession(r);
            });
            _rec = r;
            _onUpdate = onUpdate;
            await r.ContinuousRecognitionSession.StartAsync();
            if (session != _session) return;   // stopped while starting; Stop() already shut it down
            IsListening = true;
        }
        catch (Exception e) when (e.HResult == SpeechPrivacyDeclined)
        {
            LastError = "Windows speech recognition is off. Turn on Online speech recognition in Settings > Privacy & security > Speech, or press Win+H to use Windows voice typing.";
            Cleanup(rec);
        }
        catch (UnauthorizedAccessException)
        {
            LastError = "Microphone access is off for desktop apps. Turn it on in Settings > Privacy & security > Microphone.";
            Cleanup(rec);
        }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            LastError = $"Couldn't start the microphone: {e.Message}";
            Cleanup(rec);
        }
    }

    private static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + " " + b;

    private static string Explain(SpeechRecognitionResultStatus s) => s switch
    {
        SpeechRecognitionResultStatus.MicrophoneUnavailable => "No microphone found.",
        SpeechRecognitionResultStatus.AudioQualityFailure => "The microphone sound was too quiet or noisy. Try again closer to the mic.",
        SpeechRecognitionResultStatus.NetworkFailure => "Windows speech recognition needs the internet for dictation. Check your connection.",
        _ => $"Speech recognition stopped ({s}).",
    };

    public void Stop()
    {
        _session++;
        if (_rec is { } rec) _ = StopSession(rec);
    }

    /// <summary>Stops the recognizer (waiting for it, so the last phrase isn't lost), reports the final text, then frees it.</summary>
    private async Task StopSession(SpeechRecognizer rec)
    {
        if (!ReferenceEquals(_rec, rec)) return;
        var cb = _onUpdate;
        _onUpdate = null;
        _rec = null;
        IsListening = false;
        try { await rec.ContinuousRecognitionSession.StopAsync(); }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
        cb?.Invoke(_final, true);
        rec.Dispose();
    }

    private void Cleanup(SpeechRecognizer? rec)
    {
        if (ReferenceEquals(_rec, rec)) { _rec = null; _onUpdate = null; }
        rec?.Dispose();
        IsListening = false;
    }
}

/// <summary>A dictation app that types into the focused text box (Pinpoint just keeps the note box focused for it).</summary>
internal static class ExternalDictation
{
    private static readonly string[] ProcessNames = ["Wispr Flow", "Aqua Voice", "superwhisper", "Superwhisper"];

    public static bool IsRunning()
    {
        foreach (var name in ProcessNames)
        {
            var found = Process.GetProcessesByName(name);
            bool any = found.Length > 0;
            foreach (var p in found) p.Dispose();
            if (any) return true;
        }
        return false;
    }

    /// <summary>Whether to defer to a dictation app right now, given the Settings choice.</summary>
    public static bool Active => AppSettings.Shared.DictationSource != "builtin" && IsRunning();
}
