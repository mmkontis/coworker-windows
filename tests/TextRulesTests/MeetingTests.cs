using System.Text.Json;
using Coworker.Models;
using Xunit;

namespace Coworker.TextRulesTests;

public class MeetingTests
{
    private static Meeting Sample => JsonSerializer.Deserialize<Meeting>("""
        {"id":"example","title":"Weekly design sync","platform_name":"Teams","source":"bot","created_at":"2026-12-14T12:00:00Z",
         "status":"done","duration_seconds":2160,"summary":"Customer feedback","key_points":["Ship in January"],
         "next_steps":[{"task":"Prepare prototype","owner":"Sam"}]}
        """, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    [Theory]
    [InlineData("WEEKLY",true)]
    [InlineData("Prototype",true)]
    [InlineData("feedback",true)]
    [InlineData("teams",true)]
    [InlineData("January",true)]
    [InlineData("no such title",false)]
    public void SearchesMeetingFields(string text, bool matches) => Assert.Equal(matches, Sample.Matches(text));

    [Fact]
    public void RowsUseMeetingMetadata()
    {
        Assert.Equal("1 next step", Sample.Actions);
        Assert.Equal("36 min", Sample.Badge);
        Assert.False(Sample.Active);
        Assert.Equal("Teams meeting", (Sample with { Title = null }).Name);
        Assert.Equal("", (Sample with { Steps = null }).Actions);
    }

    [Fact]
    public void ADeviceRecordingDoesNotOfferToStopABot()
    {
        var call = Sample with { Status = "recording" };
        Assert.True(call.CanStop);
        Assert.False((call with { Source = "device" }).CanStop);
        Assert.False((call with { Status = "processing" }).CanStop);
        Assert.True((call with { Status = "processing" }).Active);
    }
}
