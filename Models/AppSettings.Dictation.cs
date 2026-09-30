namespace Coworker.Models;

// Dictation: language, model, translation, shortcuts, floating bar, audio.
public partial class AppSettings
{
    public const string DefaultDictationShortcut = "Ctrl+Shift";
    public const string DefaultTranscriptionModel = "microsoft/mai-transcribe-2";

    public string SelectedModel { get; set; } = DefaultTranscriptionModel;
    public bool UserOverrodeSelectedModel { get; set; }
    public string SelectedLanguage { get; set; } = "auto";
    public bool TranslationEnabled { get; set; }
    public string SelectedTranslationLanguage { get; set; } = "en";
    public bool PrivacyModeEnabled { get; set; } = true;
    public bool DictationSoundsEnabled { get; set; } = true;
    public bool DictationPasteToLastInput { get; set; } = true;

    // Modifier-only hold-to-dictate. Handled by the low-level keyboard hook in
    // GlobalHotkeyService (RegisterHotKey can't express a modifier-only combo).
    // TODO(hotkey slice): Mac default is Fn; Ctrl+Shift kept here to preserve current behaviour.
    public string DictationShortcut { get; set; } = DefaultDictationShortcut;

    public string BarPosition { get; set; } = "Bottom";

    public bool NetworkMicEnabled { get; set; } = true;
    public int NetworkMicPort { get; set; } = 9876;

    public string AudioQualityPreset { get; set; } = "compact_16k";
    public bool UserOverrodeAudioQualityPreset { get; set; }

    /// Remote runtime-config bookkeeping (GET /coworker/runtime-config).
    public double? RuntimeConfigLastFetchedAt { get; set; }
    public int? RuntimeConfigLastVersion { get; set; }

    // Local ASR engine: "server" = cloud transcription via the API.
    public string LocalAsrEngine { get; set; } = "server";

    public bool OpenRouterDirectTranscriptionEnabled { get; set; }
    public List<OpenRouterModel> CustomOpenRouterTranscriptionModels { get; set; } = new();

    public record OpenRouterModel(string Id, string Name);
}
