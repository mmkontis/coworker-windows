using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace Coworker.Settings;

/// <summary>
/// The shortcut chip of Settings: shows the current combination in monospace; a click starts
/// recording ("Press keys..." in blue), the next modifier + key combination is taken, Esc or
/// focus loss cancels (Mac: VoiceHotkeyRecorderView / HotkeyRecorderView).
/// </summary>
public sealed class ShortcutRecorder : Button
{
    private readonly TextBlock _label = new()
    {
        FontFamily = new FontFamily("Consolas"),
        FontSize = 12,
        FontWeight = Microsoft.UI.Text.FontWeights.Medium,
    };

    private string _shortcut = "";
    private bool _recording;

    public ShortcutRecorder()
    {
        SettingsResources.EnsureLoaded();
        DefaultStyleKey = typeof(Button);
        Content = _label;
        Padding = new Thickness(12, 6, 12, 6);
        MinWidth = 0;
        MinHeight = 0;
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);

        Click += (_, _) => SetRecording(!_recording);
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewKeyUp += (_, e) => e.Handled = _recording;
        LostFocus += (_, _) => SetRecording(false);
        Unloaded += (_, _) => SetRecording(false);
        ActualThemeChanged += (_, _) => UpdateVisual();
        UpdateVisual();
    }

    /// Raised for every recorder when one starts or stops listening, so the hotkey service can
    /// stand down: a global shortcut would otherwise fire instead of being recorded.
    public static event Action<bool>? RecordingChanged;

    /// The user recorded a new combination ("Ctrl+Shift+D").
    public event Action<string>? ShortcutRecorded;

    public string Shortcut
    {
        get => _shortcut;
        set
        {
            _shortcut = value;
            UpdateVisual();
        }
    }

    private void SetRecording(bool recording)
    {
        if (_recording == recording) return;
        _recording = recording;
        UpdateVisual();
        RecordingChanged?.Invoke(recording);
    }

    private void UpdateVisual()
    {
        _label.Text = _recording ? "Press keys..." : _shortcut.Length > 0 ? _shortcut : "Click to set";
        AutomationProperties.SetHelpText(this, _recording ? "Recording" : _shortcut);

        var accent = (Brush)Application.Current.Resources["CwAccentBrush"];
        var fill = _recording ? (Brush)Application.Current.Resources["SettingsAccentFill"] : (Brush)Application.Current.Resources["SettingsRecorderFill"];
        var stroke = _recording ? accent : (Brush)Application.Current.Resources["SettingsRecorderStroke"];

        _label.Foreground = _recording ? accent : (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
        Background = fill;
        BorderBrush = stroke;
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            Resources["ButtonBackground" + state] = fill;
            Resources["ButtonBorderBrush" + state] = stroke;
        }
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_recording) return;
        e.Handled = true;

        if (e.Key == VirtualKey.Escape)
        {
            SetRecording(false);
            return;
        }

        if (KeyName(e.Key) is not { } key) return;

        var parts = new List<string>();
        if (IsDown(VirtualKey.Control)) parts.Add("Ctrl");
        if (IsDown(VirtualKey.Shift)) parts.Add("Shift");
        if (IsDown(VirtualKey.Menu)) parts.Add("Alt");
        if (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows)) parts.Add("Win");

        // A shortcut needs at least one modifier; a bare key is swallowed and recording continues.
        if (parts.Count == 0) return;

        parts.Add(key);
        _shortcut = string.Join("+", parts);
        SetRecording(false);
        ShortcutRecorded?.Invoke(_shortcut);
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    /// The names GlobalHotkeyService.ParseShortcut understands; any other key (punctuation, media
    /// keys) is ignored because it would parse as "no key" and turn the shortcut modifier-only.
    private static string? KeyName(VirtualKey key) => key switch
    {
        >= VirtualKey.A and <= VirtualKey.Z => key.ToString(),
        >= VirtualKey.Number0 and <= VirtualKey.Number9 => ((int)key - (int)VirtualKey.Number0).ToString(),
        >= VirtualKey.F1 and <= VirtualKey.F12 => key.ToString(),
        VirtualKey.Space => "Space",
        VirtualKey.Enter => "Enter",
        VirtualKey.Tab => "Tab",
        VirtualKey.Back => "Backspace",
        VirtualKey.Delete => "Del",
        VirtualKey.Left => "Left",
        VirtualKey.Right => "Right",
        VirtualKey.Up => "Up",
        VirtualKey.Down => "Down",
        VirtualKey.Home => "Home",
        VirtualKey.End => "End",
        VirtualKey.PageUp => "PgUp",
        VirtualKey.PageDown => "PgDn",
        VirtualKey.Insert => "Ins",
        _ => null,
    };
}
