using Coworker.Helpers;
using Coworker.Models;
using NAudio.Utils;
using NAudio.Wave;

namespace Coworker.Services;

/// One local microphone recording across page changes. Only Save uploads. Audio stays
/// in a delete-on-close temporary file while the meeting is open, including on retry.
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
            if (_current is not { } take || State != Phase.Recording) return;
            if (DateTimeOffset.UtcNow - take.Started >= TimeSpan.FromHours(4)) Stop();
            else Show(Phase.Recording, $"Recording microphone   {DateTimeOffset.UtcNow - take.Started:hh\\:mm\\:ss}");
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
        internal DateTimeOffset Ended;
        internal readonly CancellationTokenSource Lifetime = new();
        internal readonly WaveInEvent Mic = new() { DeviceNumber = -1, WaveFormat = new WaveFormat(16000, 16, 1) };
        internal readonly FileStream Wav = new(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
        internal WaveFileWriter? Writer;
        internal long Samples;
        internal bool Interrupted;
        internal bool Finalized;

        public void Dispose()
        {
            Lifetime.Cancel();
            Lifetime.Dispose();
            Mic.Dispose();
            try { Writer?.Dispose(); } catch (IOException) { /* discarded */ }
            Wav.Dispose();
        }
    }

    private void Show(Phase phase, string text)
    {
        State = phase;
        Message = text;
        Changed?.Invoke();
    }

    internal string? Start(string title)
    {
        if (_current != null) return "Finish the open recording first.";
        if (SessionService.Shared.UserId is not { Length: > 0 } owner) return "Sign in before recording.";
        try
        {
            var take = _current = new Take(owner, title.Length > 0 ? title : "In-person meeting");
            take.Writer = new WaveFileWriter(new IgnoreDisposeStream(take.Wav) { IgnoreDispose = true }, take.Mic.WaveFormat);
            take.Mic.DataAvailable += (_, e) =>
            {
                if (take.Lifetime.IsCancellationRequested) return;
                try
                {
                    take.Writer.Write(e.Buffer, 0, e.BytesRecorded);
                    take.Samples += e.BytesRecorded / 2;
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException)
                {
                    take.Interrupted = true;
                    UiThread.Post(() => { if (_current == take) Stop(); });
                }
            };
            take.Mic.RecordingStopped += (_, e) => UiThread.Post(() => Finish(take, e.Exception != null));
            take.Mic.StartRecording();
            Show(Phase.Recording, "Recording microphone   00:00:00");
            _timer.Start();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NAudio.MmException or InvalidOperationException or ArgumentException)
        {
            Clear();
            return "Couldn’t start recording. Check microphone access and free space.";
        }
    }

    internal void Stop()
    {
        if (_current is not { } take || State != Phase.Recording) return;
        _timer.Stop();
        Show(Phase.Stopping, "Stopping recording…");
        take.Mic.StopRecording();
    }

    private void Finish(Take take, bool interrupted)
    {
        if (_current != take) return;
        _timer.Stop();
        take.Ended = DateTimeOffset.UtcNow;
        try
        {
            take.Writer?.Dispose(); // finish the WAV header before uploading
            take.Writer = null;
            take.Finalized = take.Samples > 0;
        }
        catch (IOException) { take.Finalized = false; }
        if (!take.Finalized) Show(Phase.Failed, "Couldn’t capture audio. Check the microphone and free space.");
        else Show(Phase.Ready, interrupted || take.Interrupted ? "Recording interrupted. Save the captured audio?" :
            $"Microphone stopped   {TimeSpan.FromSeconds(take.Samples / 16000d):hh\\:mm\\:ss}");
    }

    internal async Task SaveAsync()
    {
        if (_current is not { Finalized: true } take || State != Phase.Ready) return;
        Show(Phase.Saving, "Saving meeting…");
        try
        {
            var saved = await ApiService.Shared.SaveRecording(take.Id, take.Owner, take.Title, take.Started,
                take.Ended, take.Wav, take.Samples / 16000d, take.Lifetime.Token);
            if (_current != take) return;
            Clear();
            Saved?.Invoke(saved);
        }
        catch (Exception ex)
        {
            if (_current != take) return;
            var reason = ex is ApiException api ? api.Message : "Couldn’t save. Check your connection.";
            Show(Phase.Ready, $"{reason} Try saving again before quitting.");
        }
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
