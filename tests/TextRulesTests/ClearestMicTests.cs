using Coworker.Services;
using Xunit;

namespace Coworker.TextRulesTests;

/// The same made-up sounds and the same numbers as the shared core's tests (ClearestMicKit, ClearestMicTests.swift).
public class ClearestMicTests
{
    // A voice of 120 pulses a second in syllables, through cloth (0 to 1) and over a hiss.
    private static short[] Sound(double cloth, double hiss, double voice, int seconds = 4)
    {
        uint seed = 1;
        var dull = 0.0;
        var sound = new short[seconds * 16000];
        for (var i = 0; i < sound.Length; i++)
        {
            double t = i / 16000.0, syllable = Math.Max(0, Math.Sin(2 * Math.PI * 2.5 * t)), x = 0;
            for (var h = 1; h <= 36; h++) x += Math.Sin(2 * Math.PI * 120 * h * t) / Math.Sqrt(h);
            seed = unchecked(seed * 1664525 + 1013904223);
            dull = cloth * dull + (1 - cloth) * x * syllable * voice * 0.08;
            sound[i] = (short)Math.Round((dull + hiss * ((seed >> 16) / 32768.0 - 1)) * 20000, MidpointRounding.AwayFromZero);
        }
        return sound;
    }

    [Theory]
    [InlineData(0, 0.001, 1, 1.0)]
    [InlineData(0, 0.02, 1, 0.6254)]
    [InlineData(0.9, 0.01, 1, 0.3875)]
    [InlineData(0.98, 0.03, 1, 0.0309)]
    [InlineData(0, 0.05, 0, 0.0)]
    public void ScoresAreTheSameInEveryApp(double cloth, double hiss, double voice, double score) =>
        Assert.InRange(ClearestMic.Score(Sound(cloth, hiss, voice)), score - 0.002, score + 0.002);

    [Fact]
    public void NothingToJudge()
    {
        Assert.Equal(0, ClearestMic.Score([]));
        Assert.Equal(0, ClearestMic.Score(new short[64000]));
    }

    [Theory]
    [InlineData(new[] { 0.5f, 0.79f }, 0, 0)]
    [InlineData(new[] { 0.1f, 0.6f, 0.9f }, 0, 2)]
    [InlineData(new[] { 0.9f, 0.2f }, 0, 0)]
    [InlineData(new[] { 0.9f, 0.2f }, 1, 0)]
    public void AnotherMicrophoneMustBeClearlyBetter(float[] scores, int current, int chosen) =>
        Assert.Equal(chosen, ClearestMic.Choose(scores, current));

    [Fact]
    public void BluetoothPhonesAndVirtualDevicesDontListen() =>
        Assert.Equal(["BuiltIn", "Wired", "Usb", "Other"], Enum.GetValues<ClearestMic.Kind>().Where(ClearestMic.Listens).Select(k => k.ToString()));
}
