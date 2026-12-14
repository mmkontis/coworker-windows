using Coworker.Models;

namespace Coworker.Services;

/// One local meeting across page changes. Only Save uploads. The temporary file
/// stays open until saved, explicitly discarded, or the account becomes invalid.
internal sealed class MeetingRecording
{
    internal static MeetingRecording Shared { get; } = new();
    internal enum Phase { Idle, Recording, Stopping, Ready, Saving, Failed }
    internal Phase State { get; private set; }
    internal string Message { get; private set; } = "";
    internal event Action? Changed;
    internal event Action<Meeting>? Saved;
    private Take? _current;
    private readonly Microsoft.UI.Xaml.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    private MeetingRecording()
    {
        _timer.Tick += (_, _) =>
        {
            if (_current is not { Capture: { } audio } || State != Phase.Recording) return;
            if (audio.Elapsed >= TimeSpan.FromHours(4)) { Stop("Four-hour recording limit reached."); return; }
            try
            {
                if (!audio.DevicesUnchanged()) { Stop("Audio device changed. Start a new recording to use it."); return; }
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or NAudio.MmException)
            {
                Stop("Audio device unavailable.");
                return;
            }
            ShowTimer(audio);
        };
        SessionService.Shared.SessionChanged += change =>
        {
            if (_current != null && (change is SessionChange.Invalidated or SessionChange.SignedOut ||
                _current.Owner != SessionService.Shared.UserId)) Clear();
        };
    }

    private sealed class Take(string owner, string title) : IDisposable
    {
        internal readonly string Owner = owner;
        internal readonly string Title = title;
        internal readonly string Id = Guid.NewGuid().ToString();
        internal readonly DateTimeOffset Started = DateTimeOffset.UtcNow;
        internal readonly CancellationTokenSource Lifetime = new();
        internal readonly FileStream Wav = new(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
        internal MeetingCapture? Capture;
        public void Dispose()
        {
            Lifetime.Cancel();
            Lifetime.Dispose();
            try { Capture?.Dispose(); }
            finally { Wav.Dispose(); }
        }
    }

    internal bool ProtectOpenMeeting()
    {
        if (State == Phase.Idle) return false;
        WindowService.Shared.Show();
        string message = State switch
        {
            Phase.Recording => "Stop the meeting and save or discard it first.",
            Phase.Saving or Phase.Stopping => "Wait for the meeting to finish saving or stopping.",
            _ => "Save or discard your meeting first."
        };
        ToastService.Show(ToastKind.Warning, "Meeting in progress", message);
        return true;
    }

    private void Show(Phase phase, string text)
    {
        State = phase;
        Message = text;
        Changed?.Invoke();
    }

    private void ShowTimer(MeetingCapture audio)
    {
        var label = audio.Stereo ? "Recording mic and system audio" : "Recording microphone";
        Show(Phase.Recording, $"{label}   {audio.Elapsed:hh\\:mm\\:ss}");
    }

    internal string? Start(string title, bool includeSystem)
    {
        if (_current != null) return "Finish the open recording first.";
        if (SessionService.Shared.UserId is not { Length: > 0 } owner) return "Sign in before recording.";
        try
        {
            var take = _current = new Take(owner, title.Length > 0 ? title : includeSystem ? "Recorded meeting" : "In-person meeting");
            take.Capture = new MeetingCapture(includeSystem, reason => { if (_current == take) Stop(reason); });
            take.Capture.Start(take.Wav);
            ShowTimer(take.Capture);
            _timer.Start();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NAudio.MmException or
            InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException or NotSupportedException)
        {
            Clear();
            return includeSystem
                ? "Couldn’t start recording. Check microphone access, the default speakers and free space, or turn off system audio."
                : "Couldn’t start recording. Check microphone access and free space.";
        }
    }

    internal void Stop(string? interruption = null)
    {
        if (_current?.Capture is not { } audio || State != Phase.Recording) return;
        _timer.Stop();
        Show(Phase.Stopping, "Stopping recording…");
        try { audio.Finish(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Show(Phase.Failed, "Couldn’t finish recording. Check audio devices and free space.");
            return;
        }
        if (audio.Frames == 0 || (!audio.HeardMicrophone && !audio.HeardSystem))
        {
            Show(Phase.Failed, "No sound captured. Check the microphone and speakers.");
            return;
        }
        var warning = interruption ?? (audio.Stereo && !audio.HeardSystem ? "No system sound detected." :
            !audio.HeardMicrophone ? "No microphone sound detected." : "Recording stopped");
        Show(Phase.Ready, $"{warning}   {TimeSpan.FromSeconds(audio.Frames / (double)MeetingTimeline.Rate):hh\\:mm\\:ss}");
    }

    internal async Task SaveAsync()
    {
        if (_current is not { Capture: { } audio } take || State != Phase.Ready) return;
        Show(Phase.Saving, "Saving meeting…");
        Meeting saved;
        try
        {
            double seconds = audio.Frames / (double)MeetingTimeline.Rate;
            saved = await ApiService.Shared.SaveRecording(take.Id, take.Owner, take.Title, take.Started,
                take.Started.AddSeconds(seconds), take.Wav, seconds, audio.Stereo, take.Lifetime.Token);
        }
        catch (Exception ex)
        {
            if (_current != take) return;
            var reason = ex is ApiException api ? api.Message : "Couldn’t save. Check your connection.";
            Show(Phase.Ready, $"{reason} Try saving again before quitting.");
            return;
        }
        if (_current != take) return;
        Clear();
        Saved?.Invoke(saved);
    }

    internal void Discard()
    {
        if (State is Phase.Ready or Phase.Failed) Clear();
    }

    private void Clear()
    {
        _timer.Stop();
        var take = _current;
        _current = null;
        take?.Dispose();
        Show(Phase.Idle, "");
    }
}
