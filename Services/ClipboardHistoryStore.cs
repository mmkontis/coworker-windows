using System.Collections.ObjectModel;
using System.Text.Json;

namespace Coworker.Services;

public class ClipboardItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Text { get; set; } = "";
    public string? SourceApp { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string ContentType { get; set; } = "text";

    public string Preview => Text.Length > 120 ? Text[..120] + "..." : Text;
    public string TimeAgo
    {
        get
        {
            var span = DateTime.Now - Timestamp;
            if (span.TotalSeconds < 60) return "Just now";
            if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m ago";
            if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";
            return Timestamp.ToString("MMM d");
        }
    }
}

/// The copied texts and the file they are kept in. Nothing is held or written while the switch
/// "Enable Clipboard History" is off, and turning it off deletes the file. No Windows dependency, so the unit
/// tests cover it (tests/TextRulesTests). Call it on one thread (the app uses the UI thread).
public sealed class ClipboardHistoryStore(string path)
{
    public ObservableCollection<ClipboardItem> Items { get; } = new();

    public bool Enabled { get; private set; }

    /// On: brings back what an earlier run saved. Off: forgets everything and deletes the file. Versions up to
    /// 1.0.3 wrote that file with the switch off too, so off deletes it on every call, not only on a change.
    public void SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            Enabled = false;
            if (Items.Count > 0) Items.Clear();
            DeleteFile();
        }
        else if (!Enabled)
        {
            Enabled = true;
            Load();
        }
    }

    /// Puts a copied text on top (a repeated one moves up) and keeps at most <paramref name="max"/>.
    public void Add(string text, int max)
    {
        if (!Enabled || string.IsNullOrEmpty(text)) return;

        var existing = Items.FirstOrDefault(i => i.Text == text);
        if (existing != null) Items.Remove(existing);

        Items.Insert(0, new ClipboardItem { Text = text });
        while (Items.Count > max) Items.RemoveAt(Items.Count - 1);

        Save();
    }

    public void MoveToTop(ClipboardItem item)
    {
        var existing = Items.FirstOrDefault(i => i.Id == item.Id);
        if (existing != null)
        {
            Items.Remove(existing);
            Items.Insert(0, existing);
        }
        Save();
    }

    public void Remove(ClipboardItem item)
    {
        Items.Remove(item);
        Save();
    }

    public void Clear()
    {
        Items.Clear();
        Save();
    }

    private void Save()
    {
        if (!Enabled) return;
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (dir != null) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(Items.ToList()));
        }
        catch { }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(path)) return;
            var items = JsonSerializer.Deserialize<List<ClipboardItem>>(File.ReadAllText(path));
            if (items == null) return;
            foreach (var item in items) Items.Add(item);
        }
        catch { }
    }

    private void DeleteFile()
    {
        // A file that cannot be deleted now (open in another program) goes at the next save or launch.
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }
}
