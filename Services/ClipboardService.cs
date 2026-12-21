using System.Collections.ObjectModel;
using Coworker.Helpers;
using Coworker.Models;
using Windows.ApplicationModel.DataTransfer;

namespace Coworker.Services;

/// Watches the clipboard while "Enable Clipboard History" is on. Off (the default) it does not look at the
/// clipboard, and <see cref="ClipboardHistoryStore"/> keeps nothing on disk.
public class ClipboardService
{
    public static ClipboardService Shared { get; } = new();
    public ObservableCollection<ClipboardItem> Items => _history.Items;

    private readonly ClipboardHistoryStore _history = new(AppPaths.GetPath("clipboard_history.json"));
    private readonly System.Timers.Timer _timer = new(500);
    private string _lastContent = "";

    // What is on the clipboard when the watch starts was copied while it was off: noted, never stored
    // (Mac: ClipboardMonitor.startMonitoring takes the current change count).
    private volatile bool _noteOnly;

    private ClipboardService() => _timer.Elapsed += (_, _) => CheckClipboard();

    /// Follows the switch from launch on. Call once, on the UI thread.
    public void Start()
    {
        AppSettings.Changed += () => UiThread.Post(ApplySetting);
        ApplySetting();
    }

    /// The app is quitting: honours "Clear History on Quit".
    public void Shutdown()
    {
        _timer.Stop();
        if (AppSettings.Instance.ClearHistoryOnQuit) _history.SetEnabled(false);
    }

    private void ApplySetting()
    {
        if (App.IsQuitting) return;

        var enabled = AppSettings.Instance.ClipboardHistoryEnabled;
        if (!enabled)
        {
            _timer.Stop();
            _lastContent = "";
        }
        else if (!_timer.Enabled)
        {
            _noteOnly = true;
            _timer.Start();
        }
        _history.SetEnabled(enabled);
    }

    private void CheckClipboard()
    {
        try
        {
            var package = Clipboard.GetContent();
            if (!package.Contains(StandardDataFormats.Text))
            {
                _noteOnly = false;
                return;
            }

            var textTask = package.GetTextAsync().AsTask();
            textTask.Wait();
            var text = textTask.Result;

            var noteOnly = _noteOnly;
            _noteOnly = false;
            if (string.IsNullOrEmpty(text) || text == _lastContent) return;
            _lastContent = text;
            if (noteOnly) return;

            // The store drops it if the switch went off in the meantime.
            UiThread.Post(() => _history.Add(text, AppSettings.Instance.MaxHistoryItems));
        }
        catch { }
    }

    public void PasteItem(ClipboardItem item)
    {
        _history.MoveToTop(item);

        var package = new DataPackage();
        package.SetText(item.Text);
        Clipboard.SetContent(package);
    }

    public void RemoveItem(ClipboardItem item) => _history.Remove(item);

    public void ClearHistory() => _history.Clear();
}
