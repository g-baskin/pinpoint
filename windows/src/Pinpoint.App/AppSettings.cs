using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Pinpoint.Core;

namespace Pinpoint.App;

/// <summary>User preferences (settings.json) and API keys (DPAPI secret store).</summary>
internal sealed class AppSettings : INotifyPropertyChanged
{
    public static AppSettings Shared { get; } = new(KeyValueStore.Default, SecretStore.Default);

    private readonly KeyValueStore _d;
    private readonly ISecretStore _secrets;
    private readonly Dictionary<ProviderKind, ProviderSettings> _providers = [];

    public event PropertyChangedEventHandler? PropertyChanged;

    public AppSettings(KeyValueStore store, ISecretStore secrets)
    {
        _d = store;
        _secrets = secrets;
        if (_d.Get("providers")?.ArrayValue is { } list)
        {
            foreach (var j in list)
            {
                try
                {
                    if (JsonSerializer.Deserialize<ProviderSettings>(j.ToJsonString(), StoreJson.Compact) is { } p) _providers[p.Kind] = p;
                }
                catch (JsonException) { }
            }
        }
        foreach (var k in RawEnum<ProviderKind>.All) if (!_providers.ContainsKey(k)) _providers[k] = new ProviderSettings(k);
    }

    private bool Bool(string key, bool fallback) => _d.GetBool(key) ?? fallback;

    private void Set(string key, JsonValue value, [CallerMemberName] string? name = null)
    {
        _d.Set(key, value);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public ProviderKind Provider
    {
        get => RawEnum<ProviderKind>.Parse(_d.GetString("provider")) ?? ProviderKind.Chatgpt;
        set => Set("provider", value.Raw());
    }

    public bool AutoNameWithAI { get => Bool("autoNameWithAI", true); set => Set("autoNameWithAI", value); }
    public bool CopyAfterCapture { get => Bool("copyAfterCapture", true); set => Set("copyAfterCapture", value); }
    public bool OpenEditorAfterCapture { get => Bool("openEditorAfterCapture", true); set => Set("openEditorAfterCapture", value); }
    public bool AutoRedactOnCapture { get => Bool("autoRedactOnCapture", false); set => Set("autoRedactOnCapture", value); }
    /// <summary>After drawing an arrow or shape, pop up "Add more context?".</summary>
    public bool AskForContext { get => Bool("askForContext", true); set => Set("askForContext", value); }
    /// <summary>Start listening as soon as that prompt opens.</summary>
    public bool ListenOnPrompt { get => Bool("listenOnPrompt", true); set => Set("listenOnPrompt", value); }
    /// <summary>"auto" = use a running dictation app if there is one, else built-in; "builtin" = always Windows speech recognition.</summary>
    public string DictationSource { get => _d.GetString("dictationSource") ?? "auto"; set => Set("dictationSource", value); }
    /// <summary>Seconds to count down before a screenshot or recording (0, 3, 5 or 10).</summary>
    public int CaptureDelay
    {
        get => Pinpoint.Core.CaptureDelay.Normalized((int)(_d.GetDouble("captureDelay") ?? 0));
        set => Set("captureDelay", JsonValue.Of(Pinpoint.Core.CaptureDelay.Normalized(value)));
    }
    public bool ShowPointerInScreenshots { get => Bool("showPointerInScreenshots", false); set => Set("showPointerInScreenshots", value); }
    public bool ShowPointerInRecordings { get => Bool("showPointerInRecordings", true); set => Set("showPointerInRecordings", value); }
    public bool RecordSystemAudio { get => Bool("recordSystemAudio", true); set => Set("recordSystemAudio", value); }
    public bool RecordMicrophone { get => Bool("recordMicrophone", true); set => Set("recordMicrophone", value); }
    /// <summary>The user said no to downloading the transcript model; don't ask after every recording.</summary>
    public bool DeclinedTranscriptModel { get => Bool("declinedTranscriptModel", false); set => Set("declinedTranscriptModel", value); }
    /// <summary>Comma- or line-separated words that auto-redact always covers.</summary>
    public string CustomRedactTerms { get => _d.GetString("customRedactTerms") ?? ""; set => Set("customRedactTerms", value); }

    /// <summary>Keep a Pinpoint entry in the Start menu (follows the folder if it moves).</summary>
    public bool StartMenuShortcut { get => Bool("startMenuShortcut", true); set => Set("startMenuShortcut", value); }
    /// <summary>Ask GitHub once a day whether a newer release exists. Never downloads or installs it.</summary>
    public bool CheckForUpdates { get => Bool("checkForUpdates", true); set => Set("checkForUpdates", value); }
    public DateTimeOffset? LastUpdateCheck
    {
        get => DateTimeOffset.TryParse(_d.GetString("lastUpdateCheck"), System.Globalization.CultureInfo.InvariantCulture,
                                       System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t : null;
        // Bookkeeping, not a preference: saved without PropertyChanged so open windows don't rebuild.
        set => _d.Set("lastUpdateCheck", value is { } t ? JsonValue.Of(t.ToString("O", System.Globalization.CultureInfo.InvariantCulture)) : null);
    }
    /// <summary>The version the balloon already announced, so each release pops up once.</summary>
    public string NotifiedUpdateVersion { get => _d.GetString("notifiedUpdateVersion") ?? ""; set => _d.Set("notifiedUpdateVersion", value); }

    public List<string> RedactTerms =>
        CustomRedactTerms.Split([',', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(t => t.Length >= 2).ToList();

    public ProviderSettings Settings(ProviderKind k) => _providers[k];

    public void SetProvider(ProviderSettings p)
    {
        _providers[p.Kind] = p;
        _d.Set("providers", JsonValue.Arr(_providers.Values.Select(v => JsonValue.Parse(JsonSerializer.Serialize(v, StoreJson.Compact)))));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Current)));
    }

    public ProviderSettings Current => Settings(Provider);

    public string ApiKey(ProviderKind k) => _secrets.Get(k.Raw());

    public bool SetApiKey(string value, ProviderKind k)
    {
        var ok = _secrets.Set(value.Trim(), k.Raw());
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsAIConfigured)));
        return ok;
    }

    public bool IsAIConfigured => Current.Kind switch
    {
        ProviderKind.Chatgpt => ChatGPTAccount.Shared.IsSignedIn,
        ProviderKind.Codex => CodexClient.Locate(Current.BaseUrl) is not null,
        _ => !Current.Kind.NeedsKey() || ApiKey(Current.Kind).Length > 0,
    };

    public void Touch() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    /// <summary><paramref name="fast"/>: quick background jobs (naming, tagging). With ChatGPT on Auto that picks the newest "mini" model.</summary>
    public ILLMClient MakeClient(bool fast = false)
    {
        if (fast && Current.Kind == ProviderKind.Chatgpt && ModelPicker.IsAuto(Current.Model))
        {
            if (!ChatGPTAccount.Shared.IsSignedIn) throw new LLMException("Sign in with ChatGPT in Settings first.");
            return new ChatGPTPlanClient(ModelPicker.AutoFast);
        }
        return Current.MakeClient(ApiKey(Current.Kind));
    }
}
