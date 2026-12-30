using System.Runtime.InteropServices;
using Coworker.Dictation;
using Coworker.Helpers;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Coworker.Services;

/// <summary>
/// Listens with the other microphones of this PC while AudioService records with the one in use, and says at the
/// end whether another one understood the voice clearly better (Mac: MicrophoneComparison in ClearestMicKit).
/// With one microphone connected it does nothing.
/// </summary>
internal sealed class OtherMicrophones
{
    private const int MostBytes = 10 * 60 * ClearestMic.SampleRate * 2;

    private sealed class Listener(WasapiCapture capture, string name)
    {
        private readonly Pcm16kMonoConverter _converter = new(capture.WaveFormat);
        private readonly MemoryStream _pcm = new();

        public WasapiCapture Capture { get; } = capture;
        public string Name { get; } = name;

        public void OnData(object? sender, WaveInEventArgs e)
        {
            lock (_pcm)
            {
                if (_pcm.Length < MostBytes)
                    _converter.Push(e.Buffer, e.BytesRecorded, samples => _pcm.Write(MemoryMarshal.AsBytes(samples)));
            }
        }

        public byte[] Heard()
        {
            lock (_pcm) return _pcm.ToArray();
        }
    }

    private readonly object _gate = new();
    private List<Listener> _listeners = new();
    private int _round;   // which take they listen to; one that opens after its take is over is closed at once

    /// Opens them in the background: setting a stream up takes up to half a second, and the take must not wait.
    public void Start(string? currentId, Func<MMDevice, ClearestMic.Kind> kind)
    {
        int round;
        lock (_gate) { round = ++_round; _listeners = new(); }
        if (currentId == null) return;
        _ = Task.Run(() =>
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                var others = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
                    .Where(device => device.ID != currentId && ClearestMic.Listens(kind(device))).Take(ClearestMic.Others);
                foreach (var device in others) Open(device, round);
            }
            catch (Exception ex) when (IsDeviceTrouble(ex)) { DebugLog.Write($"Other microphones: {ex.Message}"); }
        });
    }

    private void Open(MMDevice device, int round)
    {
        lock (_gate) { if (_round != round) return; }
        WasapiCapture? capture = null;
        try
        {
            capture = new WasapiCapture(device);
            var listener = new Listener(capture, device.FriendlyName);
            capture.DataAvailable += listener.OnData;
            capture.StartRecording();
            lock (_gate)
            {
                if (_round == round) { _listeners.Add(listener); return; }
            }
            capture.Dispose();
        }
        catch (Exception ex) when (IsDeviceTrouble(ex))
        {
            capture?.Dispose();
            DebugLog.Write($"Another microphone could not listen: {ex.Message}");
        }
    }

    /// The take is over: every other microphone is switched off. Returns the sound of the one that understood the
    /// voice clearly better than <paramref name="own"/>, or null.
    public CapturedAudio? Finish(CapturedAudio? own)
    {
        List<Listener> listeners;
        lock (_gate) { _round++; listeners = _listeners; _listeners = new(); }
        if (listeners.Count == 0) return null;

        var heard = listeners.Select(listener => own == null ? Array.Empty<byte>() : listener.Heard()).ToList();
        _ = Task.Run(() =>
        {
            foreach (var listener in listeners)
            {
                try { listener.Capture.Dispose(); }
                catch (Exception ex) when (IsDeviceTrouble(ex)) { }
            }
        });
        if (own == null) return null;

        var scores = new List<float> { ClearestMic.Score(MemoryMarshal.Cast<byte, short>(own.Pcm)) };
        scores.AddRange(heard.Select(pcm => ClearestMic.Score(MemoryMarshal.Cast<byte, short>(pcm))));
        var best = ClearestMic.Choose(scores, 0);
        if (best == 0) return null;

        var name = listeners[best - 1].Name;
        DebugLog.Write($"'{name}' heard you better ({scores[best]:0.00}, the one in use {scores[0]:0.00})");
        return CapturedAudio.FromPcm(heard[best - 1]) with { ClearerMicrophone = name };
    }

    private static bool IsDeviceTrouble(Exception ex) => ex is COMException or ArgumentException or InvalidOperationException or NotSupportedException;
}
