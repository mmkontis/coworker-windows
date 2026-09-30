using NAudio.Wave;

namespace Coworker.Services;

public class AudioService : IDisposable
{
    public static AudioService Shared { get; } = new();

    private WaveInEvent? _waveIn;
    private MemoryStream? _audioBuffer;
    private WaveFileWriter? _writer;
    public bool IsRecording { get; private set; }

    public float CurrentAudioLevel { get; private set; }

    public event Action<float>? AudioLevelChanged;

    public static bool IsMicrophoneAvailable => WaveInEvent.DeviceCount > 0;

    private static readonly WaveFormat Format = new(16000, 16, 1);

    // After the first dictation, the capture device is left running and the
    // most recent ~600ms of audio is held in a ring buffer. The next dictation
    // prepends that buffer so words spoken in the instant BEFORE the hotkey is
    // pressed are recovered instead of cropped to capture start-up.
    //
    // The first dictation in a session has no pre-roll and uses the original
    // open-on-press path verbatim — same WaveInEvent creation, same error
    // path, so the bar opens (or fails) exactly as it did before.
    private const int PreRollMs = 600;
    private readonly Queue<byte[]> _preRoll = new();
    private int _preRollBytes;
    private int _preRollMaxBytes;
    private readonly object _stateLock = new();

    public static string GetMicrophoneDiagnostics()
    {
        int count = WaveInEvent.DeviceCount;
        if (count == 0)
            return "No microphone found. Please check:\n" +
                   "• A microphone or headset is plugged in\n" +
                   "• Microphone is enabled in Windows Sound settings\n" +
                   "• Microphone access is allowed in Windows Privacy settings\n" +
                   "  (Settings → Privacy & Security → Microphone)\n" +
                   "• Audio drivers are installed and up to date";

        var info = $"Found {count} recording device(s):\n";
        for (int i = 0; i < count; i++)
        {
            var caps = WaveInEvent.GetCapabilities(i);
            info += $"  [{i}] {caps.ProductName} ({caps.Channels}ch)\n";
        }
        return info;
    }

    /// <returns>null on success, or an error message on failure.</returns>
    public string? StartRecording()
    {
        if (IsRecording) return null;

        if (!IsMicrophoneAvailable)
        {
            System.Diagnostics.Debug.WriteLine("[AudioService] No microphone device detected");
            return "No microphone detected. Make sure your microphone is connected and enabled in Windows Sound settings.";
        }

        lock (_stateLock)
        {
            // First press in this session: open the device exactly like the
            // original implementation. No pre-roll exists yet, so the failure
            // mode here is identical to the prior behavior — the bar will
            // either open or surface the same mic-not-found dialog.
            if (_waveIn == null)
            {
                try
                {
                    _preRollMaxBytes = Format.AverageBytesPerSecond * PreRollMs / 1000;
                    _preRoll.Clear();
                    _preRollBytes = 0;

                    _waveIn = new WaveInEvent
                    {
                        WaveFormat = Format,
                        BufferMilliseconds = 100
                    };
                    _waveIn.DataAvailable += OnDataAvailable;
                    _waveIn.StartRecording();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[AudioService] StartRecording failed: {ex.Message}");
                    _waveIn?.Dispose();
                    _waveIn = null;
                    return $"Failed to start recording: {ex.Message}";
                }
            }

            try
            {
                _audioBuffer = new MemoryStream();
                _writer = new WaveFileWriter(_audioBuffer, Format);

                // Prepend whatever the device captured between dictations
                // (empty queue on the very first press in this session).
                foreach (var chunk in _preRoll)
                    _writer.Write(chunk, 0, chunk.Length);

                IsRecording = true;
                System.Diagnostics.Debug.WriteLine($"[AudioService] Recording started (pre-roll {_preRollBytes} bytes)");
                return null;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AudioService] StartRecording failed: {ex.Message}");
                _writer?.Dispose();
                _audioBuffer?.Dispose();
                _writer = null;
                _audioBuffer = null;
                IsRecording = false;
                return $"Failed to start recording: {ex.Message}";
            }
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        try
        {
            lock (_stateLock)
            {
                if (IsRecording)
                {
                    _writer?.Write(e.Buffer, 0, e.BytesRecorded);
                }
                else
                {
                    // Maintain the rolling pre-roll buffer between dictations.
                    var chunk = new byte[e.BytesRecorded];
                    Array.Copy(e.Buffer, chunk, e.BytesRecorded);
                    _preRoll.Enqueue(chunk);
                    _preRollBytes += chunk.Length;
                    while (_preRollBytes > _preRollMaxBytes && _preRoll.Count > 0)
                        _preRollBytes -= _preRoll.Dequeue().Length;
                }
            }

            // Calculate RMS audio level from 16-bit PCM samples
            float sum = 0;
            int sampleCount = e.BytesRecorded / 2;
            if (sampleCount == 0) return;

            for (int i = 0; i < e.BytesRecorded - 1; i += 2)
            {
                short sample = (short)(e.Buffer[i] | (e.Buffer[i + 1] << 8));
                float normalized = sample / 32768f;
                sum += normalized * normalized;
            }

            float rms = MathF.Sqrt(sum / sampleCount);
            CurrentAudioLevel = Math.Clamp(rms * 4f, 0f, 1f);
            AudioLevelChanged?.Invoke(CurrentAudioLevel);
        }
        catch { }
    }

    public byte[] StopRecording()
    {
        if (!IsRecording) return Array.Empty<byte>();

        lock (_stateLock)
        {
            try
            {
                IsRecording = false;
                _writer?.Flush();

                var data = _audioBuffer?.ToArray() ?? Array.Empty<byte>();
                System.Diagnostics.Debug.WriteLine($"[AudioService] Recording stopped, {data.Length} bytes captured");

                _writer?.Dispose();
                _audioBuffer?.Dispose();
                _writer = null;
                _audioBuffer = null;
                // Leave _waveIn running so the next dictation's pre-roll fills.
                return data;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AudioService] StopRecording error: {ex.Message}");
                _writer?.Dispose();
                _audioBuffer?.Dispose();
                _writer = null;
                _audioBuffer = null;
                IsRecording = false;
                return Array.Empty<byte>();
            }
        }
    }

    public void Dispose()
    {
        WaveInEvent? dev;
        lock (_stateLock)
        {
            dev = _waveIn;
            _waveIn = null;
            _writer?.Dispose();
            _audioBuffer?.Dispose();
            _writer = null;
            _audioBuffer = null;
            _preRoll.Clear();
            _preRollBytes = 0;
            IsRecording = false;
            CurrentAudioLevel = 0;
        }
        // Stop/dispose the device WITHOUT holding the lock: the capture
        // callback thread may be waiting on the same lock, and StopRecording
        // blocks for the callback to drain — that would deadlock.
        if (dev != null)
        {
            dev.DataAvailable -= OnDataAvailable;
            try { dev.StopRecording(); } catch { }
            try { dev.Dispose(); } catch { }
        }
        GC.SuppressFinalize(this);
    }
}
