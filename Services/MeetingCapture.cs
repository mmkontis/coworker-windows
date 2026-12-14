using System.Diagnostics;
using Coworker.Dictation;
using Coworker.Helpers;
using NAudio.CoreAudioApi;
using NAudio.Utils;
using NAudio.Wave;

namespace Coworker.Services;

/// Keep the default microphone fixed. System playback requires the separate recording option.
internal sealed class MeetingCapture(bool includeSystem, Action<string> interrupted) : IDisposable
{
    // Use the endpoint's native mix directly. All supported Windows versions
    // support event-driven WASAPI loopback. Resampling happens after capture.
    private sealed class PlaybackCapture(MMDevice endpoint) : WasapiCapture(endpoint, true, 50)
    {
        protected override AudioClientStreamFlags GetAudioClientStreamFlags() =>
            AudioClientStreamFlags.Loopback;
    }

    private readonly object _gate = new();
    private readonly Stopwatch _clock = new();
    private readonly MMDeviceEnumerator _devices = new();
    private readonly List<(MMDevice? Device, IWaveIn Input, DataFlow Flow)> _inputs = [];
    private WaveFileWriter? _writer;
    private MeetingTimeline? _timeline;
    private bool _closed;
    private int _lastBuffer;
    private int _fault;
    internal bool Stereo => includeSystem;
    internal TimeSpan Elapsed => _clock.Elapsed;
    internal int Frames => _timeline?.Frames ?? 0;
    internal bool HeardSystem => _timeline?.HeardSystem == true;
    internal bool HeardMicrophone => _timeline?.HeardMicrophone == true;

    internal void Start(Stream file)
    {
        _writer = new WaveFileWriter(new IgnoreDisposeStream(file) { IgnoreDispose = true },
            new WaveFormat(MeetingTimeline.Rate, 16, Stereo ? 2 : 1));
        _timeline = new MeetingTimeline(Stereo, (buffer, bytes) => _writer.Write(buffer, 0, bytes));
        Attach(DataFlow.Capture);
        if (Stereo) Attach(DataFlow.Render);
        _clock.Start();
        foreach (var source in _inputs) source.Input.StartRecording();
    }

    private void Attach(DataFlow flow)
    {
        MMDevice? device = null;
        IWaveIn input;
        if (flow == DataFlow.Render && SystemPlayback.Supported) input = new SystemPlayback();
        else
        {
            device = _devices.GetDefaultAudioEndpoint(flow, Role.Multimedia);
            try { input = flow == DataFlow.Render ? new PlaybackCapture(device) : new WasapiCapture(device); }
            catch { device.Dispose(); throw; }
        }
        _inputs.Add((device, input, flow));
        var converter = new Pcm16kMonoConverter(input.WaveFormat);
        DebugLog.Write($"Meeting {flow} format: {input.WaveFormat}");
        bool first = true;
        short[] batch = new short[4096];
        int used = 0;
        void Collect(ReadOnlySpan<short> samples)
        {
            if (used + samples.Length > batch.Length) Array.Resize(ref batch, Math.Max(batch.Length * 2, used + samples.Length));
            samples.CopyTo(batch.AsSpan(used));
            used += samples.Length;
        }
        input.DataAvailable += (_, e) =>
        {
            try
            {
                if (first && e.BytesRecorded > 0)
                {
                    first = false;
                    DebugLog.Write($"Meeting {flow} received first audio buffer.");
                }
                used = 0;
                converter.Push(e.Buffer, e.BytesRecorded, Collect);
                if (used == 0) return;
                lock (_gate)
                {
                    if (_closed) return;
                    var now = MeetingTimeline.FrameAt(_clock.Elapsed);
                    // Do not fill an entire sleep interval with zeroes after the PC wakes.
                    if (now - _lastBuffer > 5 * MeetingTimeline.Rate)
                    {
                        Interrupt("Recording paused for too long.");
                        return;
                    }
                    _lastBuffer = now;
                    _timeline!.Append(flow == DataFlow.Capture ? 0 : 1, now, batch.AsSpan(0, used));
                }
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException)
            {
                Interrupt("Recording interrupted. Check audio devices and disk space.");
            }
        };
        input.RecordingStopped += (_, _) => { lock (_gate) { if (!_closed) Interrupt("Audio device disconnected."); } };
    }

    private void Interrupt(string reason)
    {
        if (Interlocked.Exchange(ref _fault, 1) == 0)
            UiThread.Queue.TryEnqueue(() => interrupted(reason));
    }

    internal bool DevicesUnchanged()
    {
        foreach (var source in _inputs)
        {
            if (source.Device == null) continue;
            using var current = _devices.GetDefaultAudioEndpoint(source.Flow, Role.Multimedia);
            if (current.ID != source.Device.ID) return false;
        }
        return true;
    }

    internal void Finish()
    {
        CloseInputs();
        try
        {
            // WasapiCapture.Dispose joins each capture thread. No callback can still write.
            int end = MeetingTimeline.FrameAt(_clock.Elapsed);
            if (end - _lastBuffer > 5 * MeetingTimeline.Rate) end = _lastBuffer;
            _timeline!.Finish(end);
        }
        finally { CloseWriter(); }
    }

    private void CloseInputs()
    {
        lock (_gate)
        {
            if (_closed) return;
            _closed = true;
            _clock.Stop();
        }
        foreach (var source in _inputs)
        {
            try { source.Input.StopRecording(); }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        }
        foreach (var source in _inputs)
        {
            try { source.Input.Dispose(); }
            catch (System.Runtime.InteropServices.COMException) { }
            source.Device?.Dispose();
        }
        _inputs.Clear();
        _devices.Dispose();
    }

    private void CloseWriter()
    {
        var writer = _writer;
        _writer = null;
        writer?.Dispose();
    }

    public void Dispose()
    {
        CloseInputs();
        try { CloseWriter(); } catch (IOException) { /* discarded take */ }
    }
}
