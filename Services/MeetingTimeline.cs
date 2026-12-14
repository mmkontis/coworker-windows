namespace Coworker.Services;

/// Interleave mic (left) and PC playback (right) on the same monotonic clock.
/// Loopback can stop producing buffers entirely during silence. Keep half a second
/// for late arrivals, then commit silence in empty slots rather than shifting speech.
internal sealed class MeetingTimeline(bool stereo, Action<byte[], int> write)
{
    internal const int Rate = 16000;
    internal const int MaxFrames = 4 * 60 * 60 * Rate; // stereo PCM stays below the 1 GiB upload limit
    private const int Capacity = Rate * 2;
    private const int Lag = Rate / 2;
    private const int Jitter = Rate / 24;
    private readonly int _channels = stereo ? 2 : 1;
    private readonly short[] _ring = new short[Capacity * (stereo ? 2 : 1)];
    private readonly int[] _end = [-1, -1];
    private readonly byte[] _scratch = new byte[16384];
    internal int Frames { get; private set; }
    internal bool HeardMicrophone { get; private set; }
    internal bool HeardSystem { get; private set; }

    internal static int FrameAt(TimeSpan elapsed) =>
        (int)Math.Clamp(elapsed.TotalSeconds * Rate, 0, MaxFrames);

    // One callback may contain several blocks from the resampler. Timestamp the batch once.
    internal void Append(int channel, int now, ReadOnlySpan<short> samples)
    {
        if ((uint)channel >= _channels) throw new ArgumentOutOfRangeException(nameof(channel));
        if (samples.IsEmpty) return;
        Drain(now - Lag);
        int start = now - samples.Length;
        int previous = _end[channel];
        if (previous >= 0 && Math.Abs(start - previous) <= Jitter) start = previous;
        int skip = Math.Max(0, Math.Max(Frames, previous) - start);
        if (skip >= samples.Length) return;
        start += skip;
        var count = Math.Min(samples.Length - skip, Math.Min(MaxFrames, Frames + Capacity) - start);
        if (count <= 0) return;
        bool audible = false;
        for (int i = 0; i < count; ++i)
        {
            short sample = samples[skip+i];
            _ring[((start+i) % Capacity) * _channels + channel] = sample;
            audible |= sample > 20 || sample < -20;
        }
        _end[channel] = start + count;
        if (channel == 0) HeardMicrophone |= audible;
        else HeardSystem |= audible;
    }

    internal void Finish(int end) => Drain(Math.Min(end, MaxFrames));

    private void Drain(int due)
    {
        while (Frames < due)
        {
            int offset = Frames % Capacity;
            int frames = Math.Min(Math.Min(Capacity - offset, due - Frames), _scratch.Length / (2 * _channels));
            int bytes = frames * _channels * 2;
            Buffer.BlockCopy(_ring, offset * _channels * 2, _scratch, 0, bytes);
            write(_scratch, bytes);
            Array.Clear(_ring, offset * _channels, frames * _channels);
            Frames += frames;
        }
    }
}
