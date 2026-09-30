using Coworker.Models;
using Coworker.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace Coworker.Views;

/// The "Customize Shortcuts" flyout: click a shortcut box, then press the new combination.
public static class ShortcutsFlyout
{
    /// <param name="onChanged">Called after any shortcut changed (to refresh labels).</param>
    public static void Show(FrameworkElement anchor, Action onChanged)
    {
        var settings = AppSettings.Instance;

        void Apply(Action change)
        {
            change();
            settings.Save();
            onChanged();
            GlobalHotkeyService.Instance?.RegisterAllHotkeys();
        }

        var panel = new StackPanel { Spacing = 16, MinWidth = 300, Padding = new Thickness(4) };
        panel.Children.Add(new TextBlock
        {
            Text = "Customize Shortcuts",
            FontSize = 16,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Click a shortcut box, then press your desired key combination.",
            FontSize = 12,
            Foreground = (SolidColorBrush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            TextWrapping = TextWrapping.Wrap,
        });

        var dictation = CreateRow("Dictation", "Starts transcription", settings.DictationShortcut,
            key => Apply(() => settings.DictationShortcut = key));
        var chat = CreateRow("Chat", "Opens AI chat mode", settings.ChatShortcut,
            key => Apply(() => settings.ChatShortcut = key));
        var clipboard = CreateRow("Clipboard", "Opens clipboard history", settings.ClipboardShortcut,
            key => Apply(() => settings.ClipboardShortcut = key));
        panel.Children.Add(dictation);
        panel.Children.Add(chat);
        panel.Children.Add(clipboard);

        var reset = new Button
        {
            Content = "Reset to Defaults",
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 0),
        };
        reset.Click += (_, _) =>
        {
            Apply(() =>
            {
                settings.DictationShortcut = AppSettings.DefaultDictationShortcut;
                settings.ChatShortcut = AppSettings.DefaultChatShortcut;
                settings.ClipboardShortcut = AppSettings.DefaultClipboardShortcut;
            });

            if (dictation.Tag is TextBlock d) d.Text = settings.DictationShortcut;
            if (chat.Tag is TextBlock c) c.Text = settings.ChatShortcut;
            if (clipboard.Tag is TextBlock v) v.Text = settings.ClipboardShortcut;
        };
        panel.Children.Add(reset);

        new Flyout { Content = panel }.ShowAt(anchor);
    }

    /// One shortcut row. The returned grid's Tag is the TextBlock showing the current combination.
    private static Grid CreateRow(string title, string subtitle, string current, Action<string> onChanged)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var labels = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.Medium,
        });
        labels.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 12,
            Foreground = (SolidColorBrush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        });
        Grid.SetColumn(labels, 0);
        row.Children.Add(labels);

        var keyLabel = new TextBlock
        {
            Text = current,
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontFamily = new FontFamily("Consolas"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        var recorder = new Button
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 8, 14, 8),
            MinWidth = 140,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Content = keyLabel,
        };

        var isRecording = false;
        var saved = current;

        void StopRecording(string? newCombo = null)
        {
            keyLabel.Text = newCombo ?? saved;
            keyLabel.Foreground = null;
            recorder.BorderBrush = null;
            recorder.BorderThickness = new Thickness(0);
            isRecording = false;
            if (newCombo != null)
            {
                saved = newCombo;
                onChanged(newCombo);
            }
        }

        recorder.Click += (_, _) =>
        {
            if (isRecording)
            {
                StopRecording();
                return;
            }

            isRecording = true;
            keyLabel.Text = "Press keys...";
            keyLabel.Foreground = (SolidColorBrush)Application.Current.Resources["CwAccentBrush"];
            recorder.BorderBrush = (SolidColorBrush)Application.Current.Resources["CwAccentBrush"];
            recorder.BorderThickness = new Thickness(1.5);

            void Finish(string? combo)
            {
                recorder.KeyDown -= OnKeyDown;
                recorder.KeyUp -= OnKeyUp;
                StopRecording(combo);
            }

            // A real key with modifiers held: "Ctrl+Shift+D".
            void OnKeyDown(object s, KeyRoutedEventArgs args)
            {
                args.Handled = true;
                var key = args.Key;

                if (key == VirtualKey.Escape)
                {
                    Finish(null);
                    return;
                }
                if (IsModifier(key)) return;

                var parts = new List<string>();
                if (IsDown(VirtualKey.Control)) parts.Add("Ctrl");
                if (IsDown(VirtualKey.Shift)) parts.Add("Shift");
                if (IsDown(VirtualKey.Menu)) parts.Add("Alt");
                if (IsDown(VirtualKey.LeftWindows)) parts.Add("Win");
                parts.Add(KeyToString(key));
                Finish(string.Join("+", parts));
            }

            // Releasing modifiers without a real key: a modifier-only hold like "Ctrl+Shift".
            void OnKeyUp(object s, KeyRoutedEventArgs args)
            {
                if (!isRecording) return;
                var key = args.Key;
                if (!IsControl(key) && !IsShift(key) && !IsAlt(key)) return;

                var parts = new List<string>();
                if (IsControl(key)) parts.Add("Ctrl");
                if (IsShift(key)) parts.Add("Shift");
                if (IsAlt(key)) parts.Add("Alt");

                if (IsDown(VirtualKey.Control) && !parts.Contains("Ctrl")) parts.Insert(0, "Ctrl");
                if (IsDown(VirtualKey.Shift) && !parts.Contains("Shift")) parts.Insert(parts.Count > 0 ? 1 : 0, "Shift");

                if (parts.Count == 0) return;
                args.Handled = true;
                Finish(string.Join("+", parts));
            }

            recorder.KeyDown += OnKeyDown;
            recorder.KeyUp += OnKeyUp;
            recorder.Focus(FocusState.Programmatic);
        };

        Grid.SetColumn(recorder, 1);
        row.Children.Add(recorder);
        row.Tag = keyLabel;
        return row;
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private static bool IsControl(VirtualKey key) => key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl;
    private static bool IsShift(VirtualKey key) => key is VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift;
    private static bool IsAlt(VirtualKey key) => key is VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu;

    private static bool IsModifier(VirtualKey key) =>
        IsControl(key) || IsShift(key) || IsAlt(key) || key is VirtualKey.LeftWindows or VirtualKey.RightWindows;

    private static string KeyToString(VirtualKey key) => key switch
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
        VirtualKey.Escape => "Esc",
        _ => key.ToString(),
    };
}
