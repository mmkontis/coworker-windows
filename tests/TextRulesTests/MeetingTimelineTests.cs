using Coworker.Services;
using Xunit;

namespace Coworker.TextRulesTests;

public class MeetingTimelineTests
{
    [Fact]
    public void SeparateVoicesSurviveDifferentArrivalOrderAndLongSilence()
    {
        using var pcm = new MemoryStream();
        var clock = new MeetingTimeline(true, (b,n) => pcm.Write(b,0,n));
        for (int tick=1; tick<=60; tick++)
        {
            if (tick == 6) clock.Append(1, 9600, Enumerable.Repeat((short)-300,1600).ToArray());
            clock.Append(0, tick*1600, Enumerable.Repeat((short)tick,1600).ToArray());
            if (tick == 50) clock.Append(1, 80000, Enumerable.Repeat((short)700,1600).ToArray());
        }
        clock.Finish(96000);
        var audio = pcm.ToArray();
        Assert.Equal(96000 * 4, audio.Length);
        for (int i=0; i<96000; i++)
        {
            Assert.Equal((short)(i/1600+1), BitConverter.ToInt16(audio,4*i));
            Assert.Equal((short)((i/1600) switch { 5 => -300, 49 => 700, _ => 0 }), BitConverter.ToInt16(audio,4*i+2));
        }
    }

    [Fact]
    public void SilentMicDoesNotPreventSystemOnlySpeech()
    {
        using var pcm = new MemoryStream();
        var clock = new MeetingTimeline(true, (b,n) => pcm.Write(b,0,n));
        clock.Append(1,16000, [1467,-2245]);
        clock.Finish(16000);
        Assert.False(clock.HeardMicrophone);
        Assert.True(clock.HeardSystem);
        Assert.Equal(1467,BitConverter.ToInt16(pcm.ToArray(),63994));
        Assert.Equal(-2245,BitConverter.ToInt16(pcm.ToArray(),63998));
    }

    [Fact]
    public void OptOutMeansMonoAndRejectsPlayback()
    {
        using var pcm = new MemoryStream();
        var clock = new MeetingTimeline(false, (b,n) => pcm.Write(b,0,n));
        clock.Append(0,4,[123,456,789,90]);
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.Append(1,4,[111]));
        clock.Finish(3);
        Assert.Equal(6,pcm.Length);
        Assert.Equal(789,BitConverter.ToInt16(pcm.ToArray(),4));
    }

    [Fact]
    public void AStaleBufferCannotOverwriteCommittedAudio()
    {
        using var pcm = new MemoryStream();
        var clock = new MeetingTimeline(true, (b,n) => pcm.Write(b,0,n));
        clock.Append(0,16000,[200]);
        clock.Append(1,4000,[-456]);
        clock.Finish(16000);
        Assert.False(clock.HeardSystem);
        Assert.Equal(200,BitConverter.ToInt16(pcm.ToArray(),63996));
    }

    [Fact]
    public void FourHourCapFitsTheMeetingApi()
    {
        int frames = MeetingTimeline.FrameAt(TimeSpan.FromDays(3));
        Assert.Equal(4 * 3600 * 16000,frames);
        Assert.True(frames * 4L + 128 < 1024L * 1024 * 1024);
    }
}
