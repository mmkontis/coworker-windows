using Coworker.Services;
using Xunit;

namespace Coworker.TextRulesTests;

/// "Enable Clipboard History" off means no copied text in memory or on disk (Services/ClipboardHistoryStore.cs).
public sealed class ClipboardHistoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("coworker-clipboard").FullName;
    private string FilePath => Path.Combine(_dir, "clipboard_history.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void KeepsNothingWhileOff()
    {
        var store = new ClipboardHistoryStore(FilePath);
        store.Add("before the setting is read", 100);
        store.SetEnabled(false);
        store.Add("a password", 100);
        store.Clear();

        Assert.Empty(store.Items);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void ALaunchWithTheSwitchOffDeletesWhatAnOlderVersionSaved()
    {
        File.WriteAllText(FilePath, "[{\"Text\":\"a password\"}]");

        var store = new ClipboardHistoryStore(FilePath);
        store.SetEnabled(false);

        Assert.Empty(store.Items);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void TurningItOffForgetsEverythingForGood()
    {
        var store = new ClipboardHistoryStore(FilePath);
        store.SetEnabled(true);
        store.Add("one", 100);
        Assert.Contains("one", File.ReadAllText(FilePath));

        store.SetEnabled(false);
        Assert.Empty(store.Items);
        Assert.False(File.Exists(FilePath));

        store.SetEnabled(true);
        Assert.Empty(store.Items);
    }

    [Fact]
    public void TheHistoryComesBackAtTheNextLaunchWhileOn()
    {
        var store = new ClipboardHistoryStore(FilePath);
        store.SetEnabled(true);
        foreach (var text in new[] { "one", "two", "three", "two" }) store.Add(text, 2);
        store.SetEnabled(true);   // another setting was saved: nothing is loaded twice

        Assert.Equal(["two", "three"], store.Items.Select(i => i.Text));

        var next = new ClipboardHistoryStore(FilePath);
        next.SetEnabled(true);
        Assert.Equal(["two", "three"], next.Items.Select(i => i.Text));
    }
}
