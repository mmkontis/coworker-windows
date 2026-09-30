using Coworker.Helpers;
using Coworker.Models;
using Coworker.Views;

namespace Coworker.Services;

public enum RecordingMode
{
    Transcription,
    Chat,
}

public enum RecordingState
{
    Idle,
    Recording,
    Transcribing,
}

/// <summary>
/// Owns one dictation cycle: hotkey down starts the microphone and shows the recording bar, hotkey
/// up stops, transcribes and pastes. The bar is a view of this state. UI thread only.
/// </summary>
public sealed class RecordingController
{
    public static RecordingController Shared { get; } = new();

    private RecordingBarWindow? _bar;
    private IntPtr _focusedWindow;

    private RecordingController() { }

    public RecordingState State { get; private set; }

    public event Action<RecordingState>? StateChanged;

    /// The microphone could not be opened; carries the message to show the user.
    public event Action<string>? MicrophoneError;

    /// A transcription finished and was pasted (non-empty text).
    public event Action<RecordingMode, string>? Transcribed;

    /// Wires the global hotkeys to the recording cycle.
    public void Attach(GlobalHotkeyService hotkeys)
    {
        hotkeys.DictationKeyDown += () => Start(RecordingMode.Transcription);
        hotkeys.DictationKeyUp += () => _ = StopAsync(RecordingMode.Transcription);
        hotkeys.ChatKeyDown += () => Start(RecordingMode.Chat);
        hotkeys.ChatKeyUp += () => _ = StopAsync(RecordingMode.Chat);
    }

    /// Starts recording. A key-down while the bar is already showing dismisses it instead.
    public void Start(RecordingMode mode)
    {
        if (_bar != null)
        {
            Cancel();
            return;
        }

        _focusedWindow = NativeMethods.GetForegroundWindow();

        AudioService.Shared.AudioLevelChanged += OnAudioLevelChanged;
        var error = AudioService.Shared.StartRecording();
        if (error != null)
        {
            AudioService.Shared.AudioLevelChanged -= OnAudioLevelChanged;
            MicrophoneError?.Invoke(error);
            return;
        }

        _bar = new RecordingBarWindow(_focusedWindow);
        _bar.ShowRecording();
        SetState(RecordingState.Recording);
    }

    /// Stops recording and, when enough audio was captured, transcribes and pastes it.
    public async Task StopAsync(RecordingMode mode)
    {
        AudioService.Shared.AudioLevelChanged -= OnAudioLevelChanged;
        if (_bar != null) _bar.MicLevel = 0;

        byte[] audio;
        try { audio = AudioService.Shared.StopRecording(); }
        catch { audio = Array.Empty<byte>(); }

        if (audio.Length < 1000)
        {
            Cancel();
            return;
        }

        _bar?.ShowTranscribing();
        SetState(RecordingState.Transcribing);

        try
        {
            var settings = AppSettings.Instance;
            var text = await ApiService.Shared.TranscribeAudio(audio, settings.SelectedLanguage, settings.SelectedModel);

            Cancel();
            if (!string.IsNullOrWhiteSpace(text))
            {
                PasteService.Shared.PasteText(text, _focusedWindow);
                Transcribed?.Invoke(mode, text);
            }
        }
        catch
        {
            Cancel();
        }
    }

    /// Dismisses the bar and returns to idle.
    public void Cancel()
    {
        AudioService.Shared.AudioLevelChanged -= OnAudioLevelChanged;
        var bar = _bar;
        _bar = null;
        bar?.Dismiss();
        SetState(RecordingState.Idle);
    }

    private void OnAudioLevelChanged(float level)
    {
        var bar = _bar;
        if (bar != null) bar.MicLevel = level;
    }

    private void SetState(RecordingState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(state);
    }
}
