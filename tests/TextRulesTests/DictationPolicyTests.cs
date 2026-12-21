using Coworker.Paste;
using Xunit;

namespace Coworker.TextRulesTests;

public class DictationPolicyTests
{
    [Fact]
    public void EquivalentLineEndingsNeedACaretReceipt()
    {
        var proof = PasteReceipt.Predict("a\r\nb", 0, 4, "a\nb")!;
        Assert.False(proof.Proves("a\r\nb", null));
        Assert.True(proof.Proves("a\nb", 3));
    }

    [Theory]
    [InlineData(true, true, false, "Send me", true)]
    [InlineData(false, true, false, "Send me", false)]
    [InlineData(true, false, false, "Send me", false)]
    [InlineData(true, true, true, "Send me", false)]
    [InlineData(true, true, false, "Draft Send me", false)]
    [InlineData(true, true, false, null, false)]
    [InlineData(true, true, false, "Send me\n", true)]
    public void OnlyNewMessage(bool start, bool paste, bool draft, string? field, bool expected) =>
        Assert.Equal(expected, DictationPolicy.MaySend(start, paste, draft, "Send me", field, new()));

    [Theory]
    [InlineData("max", 2, true)]
    [InlineData("min", 2, true)]
    [InlineData("max", 1, false)]
    [InlineData("min", 3, false)]
    [InlineData("unknown", 2, false)]
    [InlineData("all", 1, true)]
    public void WordLimits(string mode, int count, bool expected) =>
        Assert.Equal(expected, new SendLimit(mode, count).Allows("  μια\n λέξη "));

    [Theory]
    [InlineData("off", null)]
    [InlineData("auto", "auto")]
    [InlineData("enhanced", "enhanced")]
    [InlineData("clean", "clean")]
    [InlineData("invalid", null)]
    public void ProofreadFields(string mode, string? expected) => Assert.Equal(expected, DictationPolicy.Proofread(mode));

    [Theory]
    [InlineData("Meet me at the", "office", "", " office")]
    [InlineData("one", "two", "three", " two ")]
    [InlineData("", "First", "place", "First ")]
    [InlineData("one\n", "Two", "\nThree", "Two")]
    [InlineData("one ", "two", ", three", "two")]
    public void FitBothSides(string before, string text, string after, string expected) =>
        Assert.Equal(expected, DictationTextRules.Fitted(text, before, "", after, Array.Empty<string>(), true));
}
