namespace Coworker.Services;

/// <summary>
/// The clearest microphone, in C#: the same rules and the same numbers as the shared core
/// (Humanlike-apps/coworker/ClearestMicKit, clearest_mic.c). A change goes into the core first, then here;
/// ClearestMicTests holds the core's own results.
/// </summary>
internal static class ClearestMic
{
    public const int SampleRate = 16_000;
    /// Another microphone must be this much clearer; below it the take goes on untouched.
    public const float Margin = 0.3f;
    /// How many more microphones listen beside the one in use.
    public const int Others = 3;

    public enum Kind { BuiltIn, Wired, Usb, Other, Bluetooth, Phone, Virtual }

    /// Listen with it as well? Never Bluetooth (opening it turns music into phone-call sound), a phone lent to
    /// the computer or a virtual device.
    public static bool Listens(Kind kind) => kind is Kind.BuiltIn or Kind.Wired or Kind.Usb or Kind.Other;

    /// The one to write down: `current`, unless another is clearer by the margin.
    public static int Choose(IReadOnlyList<float> scores, int current)
    {
        var best = current;
        for (var i = 0; i < scores.Count; i++)
            if (i != current && scores[i] - scores[current] >= Margin && (best == current || scores[i] > scores[best])) best = i;
        return best;
    }

    private const int N = 512, Hop = 256;

    private static readonly (int From, int To, double Weight)[] Bands =
    {
        (200, 400, .10), (400, 700, .14), (700, 1100, .16), (1100, 1700, .19), (1700, 2500, .18), (2500, 3600, .14), (3600, 5200, .09),
    };

    private static readonly float[] Cos = Table(N / 2, i => Math.Cos(2 * Math.PI * i / N));
    private static readonly float[] Sin = Table(N / 2, i => Math.Sin(2 * Math.PI * i / N));
    private static readonly float[] Window = Table(N, i => .5 - .5 * Math.Cos(2 * Math.PI * i / N));

    private static float[] Table(int count, Func<int, double> value) => Enumerable.Range(0, count).Select(i => (float)value(i)).ToArray();

    /// How clear 16 kHz mono sound is, from 0 (nothing to understand) to 1. How loud it is doesn't count. For each
    /// band of the voice: how far the voice stands above that microphone's own noise; the bands that carry the
    /// words count most. Rubbing cloth has no pitch, so it is no voice.
    public static float Score(ReadOnlySpan<short> pcm)
    {
        const int most = 30 * SampleRate;   // the middle half minute tells enough
        if (pcm.Length > most) pcm = pcm.Slice((pcm.Length - most) >> 1, most);
        var frames = pcm.Length > N ? (pcm.Length - N) / Hop : 0;
        if (frames < 20) return 0;

        var power = new float[Bands.Length][];
        for (var b = 0; b < power.Length; b++) power[b] = new float[frames];
        float[] pitch = new float[frames], low = new float[frames], re = new float[N], im = new float[N], p = new float[N / 2 + 1];
        for (var f = 0; f < frames; f++)
        {
            for (var i = 0; i < N; i++) { re[i] = pcm[f * Hop + i] / 32768f * Window[i]; im[i] = 0; }
            Transform(re, im);
            for (var i = 0; i <= N / 2; i++) p[i] = re[i] * re[i] + im[i] * im[i];
            for (var b = 0; b < Bands.Length; b++)
            {
                var sum = 1e-12;
                int to = Bin(Bands[b].To);
                for (var i = Bin(Bands[b].From); i < to; i++) sum += p[i];
                power[b][f] = (float)sum;
            }
            // Pitch: how well the sound repeats itself 80 to 330 times a second (without the rumble under 100 Hz).
            for (var i = 0; i <= N / 2; i++)
            {
                var q = i is < 4 or > 48 ? 0 : p[i];
                re[i] = q;
                if (i > 0 && i < N / 2) re[N - i] = q;
            }
            Array.Clear(im);
            Transform(re, im);
            double best = 0;
            for (var lag = 48; lag <= 200; lag++) best = Math.Max(best, re[lag] / (re[0] + 1e-12) / (1 - (double)lag / N));
            pitch[f] = (float)best;
            low[f] = power[0][f] + power[1][f] + power[2][f];
        }

        // Where there is a voice: it repeats itself, and it isn't the quietest there is. A tenth of a second around
        // it belongs to it (s, t, f have no pitch).
        var sorted = Sorted(low);
        float quiet = At(sorted, .1), edge = At(sorted, .6);
        bool[] says = new bool[frames], near = new bool[frames];
        int up = 0, voiced = 0;
        for (var f = 0; f < frames; f++)
        {
            if (low[f] >= edge) { up++; if (pitch[f] > .6) voiced++; }
            if (pitch[f] > .6 && low[f] > quiet * 4)
            {
                says[f] = true;
                for (var i = Math.Max(0, f - 6); i <= f + 6 && i < frames; i++) near[i] = true;
            }
        }
        var voice = up > 0 ? (double)voiced / up : 0;

        double heard = 0;
        for (var b = 0; b < Bands.Length; b++)
        {
            var said = new List<float>();
            var other = 0;
            double rest = 0;
            for (var f = 0; f < frames; f++)
            {
                if (says[f]) said.Add(power[b][f]);
                else if (!near[f]) { rest += Decibel(power[b][f]); other++; }
            }
            if (said.Count < 10) continue;
            said.Sort();
            var least = Decibel(At(Sorted(power[b]), .1));
            rest = other > frames * .04 ? rest / other : least;
            var above = Decibel(At(said, .8)) - Math.Max(rest, least);
            heard += Bands[b].Weight * Math.Clamp((above - 4) / 28, 0, 1);
        }
        return (float)(heard * Math.Clamp((voice - .1) / .35, 0, 1));
    }

    private static int Bin(int hertz) => (int)Math.Floor((double)hertz * N / SampleRate + .5);
    private static double Decibel(double power) => 10 * Math.Log10(power);
    private static float At(IReadOnlyList<float> sorted, double q) => sorted[Math.Min(sorted.Count - 1, (int)(q * sorted.Count))];

    private static float[] Sorted(float[] values)
    {
        var copy = (float[])values.Clone();
        Array.Sort(copy);
        return copy;
    }

    private static void Transform(float[] re, float[] im)
    {
        for (int i = 1, j = 0; i < N; i++)
        {
            var bit = N >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (var length = 2; length <= N; length <<= 1)
        {
            int half = length >> 1, step = N / length;
            for (var i = 0; i < N; i += length)
                for (var k = 0; k < half; k++)
                {
                    int a = i + k, b = a + half;
                    float c = Cos[k * step], s = -Sin[k * step];
                    float x = re[b] * c - im[b] * s, y = re[b] * s + im[b] * c;
                    re[b] = re[a] - x;
                    im[b] = im[a] - y;
                    re[a] += x;
                    im[a] += y;
                }
        }
    }
}
