using CommunityToolkit.Mvvm.Messaging;
using Coworker.Helpers;
using Coworker.Models;
using Coworker.Services;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace Coworker.Controls;

/// See SidebarHotkeyCard.xaml. Recording accepts a key with modifiers, or modifiers alone once they
/// are all released (Mac: committed after a 0.3 s debounce); Escape cancels. The global hotkeys are
/// suspended meanwhile through <see cref="HotkeyCaptureMessage"/>.
public sealed partial class SidebarHotkeyCard : UserControl
{
    private static readonly TimeSpan ReleaseDebounce = TimeSpan.FromMilliseconds(300);

    private readonly HashSet<string> _pending = new();
    private DispatcherQueueTimer? _releaseTimer;
    private bool _recording;

    public SidebarHotkeyCard()
    {
        InitializeComponent();
        // The card is a faint tint, and a SwiftUI shadow follows the view's alpha; a full-strength shadow would show through it.
        ElementShadow.Attach(CardShadow, 8, Color.FromArgb(0x10, 0, 0, 0), 2, 2);
        AppSettings.Changed += () => UiThread.Post(ShowCaps);
        Unloaded += (_, _) => StopRecording();
        ShowCaps();
    }

    private void ShowCaps()
    {
        Caps.Children.Clear();
        foreach (var token in AppSettings.Instance.DictationShortcut.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            var cap = new Border
            {
                MinWidth = 28,
                Height = 28,
                Padding = new Thickness(7, 0, 7, 0),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SidebarNeutralFill"],
                BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SidebarDivider"],
                Child = new TextBlock
                {
                    Text = token,
                    FontSize = 11,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Opacity = 0.9,
                    Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SidebarPrimaryText"],
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            Caps.Children.Add(cap);
        }
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(CardButton,
            $"Current shortcut {AppSettings.Instance.DictationShortcut}. Activate to record a new one.");
    }

    private void OnClick(object sender, RoutedEventArgs e)
    {
        if (_recording)
        {
            StopRecording();
            return;
        }

        _recording = true;
        _pending.Clear();
        IdleContent.Visibility = Visibility.Collapsed;
        RecordingContent.Visibility = Visibility.Visible;
        WeakReferenceMessenger.Default.Send(new HotkeyCaptureMessage(true));
        CardButton.Focus(FocusState.Programmatic);
    }

    private void OnLostFocus(object sender, RoutedEventArgs e) => StopRecording();

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_recording) return;
        e.Handled = true;

        if (e.Key == VirtualKey.Escape)
        {
            StopRecording();
            return;
        }

        _releaseTimer?.Stop();
        if (ModifierName(e.Key) is { } modifier)
        {
            _pending.Add(modifier);
            return;
        }

        foreach (var held in HeldModifiers()) _pending.Add(held);
        if (_pending.Count == 0) return;   // a bare key is not a shortcut

        Commit(string.Join('+', Ordered(_pending).Append(KeyName(e.Key))));
    }

    private void OnKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (!_recording || ModifierName(e.Key) == null) return;
        e.Handled = true;
        if (HeldModifiers().Any() || _pending.Count == 0) return;

        var captured = string.Join('+', Ordered(_pending));
        _releaseTimer?.Stop();
        _releaseTimer = UiThread.Queue.CreateTimer();
        _releaseTimer.Interval = ReleaseDebounce;
        _releaseTimer.IsRepeating = false;
        _releaseTimer.Tick += (_, _) => Commit(captured);
        _releaseTimer.Start();
    }

    private void Commit(string shortcut)
    {
        var settings = AppSettings.Instance;
        settings.DictationShortcut = shortcut;
        settings.Save();
        StopRecording();
        GlobalHotkeyService.Instance?.RegisterAllHotkeys();
    }

    private void StopRecording()
    {
        _releaseTimer?.Stop();
        _pending.Clear();
        if (!_recording) return;

        _recording = false;
        IdleContent.Visibility = Visibility.Visible;
        RecordingContent.Visibility = Visibility.Collapsed;
        WeakReferenceMessenger.Default.Send(new HotkeyCaptureMessage(false));
    }

    private static string? ModifierName(VirtualKey key) => key switch
    {
        VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl => "Ctrl",
        VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift => "Shift",
        VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu => "Alt",
        VirtualKey.LeftWindows or VirtualKey.RightWindows => "Win",
        _ => null,
    };

    private static IEnumerable<string> HeldModifiers()
    {
        if (IsDown(VirtualKey.Control)) yield return "Ctrl";
        if (IsDown(VirtualKey.Shift)) yield return "Shift";
        if (IsDown(VirtualKey.Menu)) yield return "Alt";
        if (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows)) yield return "Win";
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private static IEnumerable<string> Ordered(IEnumerable<string> modifiers) =>
        new[] { "Ctrl", "Shift", "Alt", "Win" }.Where(modifiers.Contains);

    private static string KeyName(VirtualKey key) => key switch
    {
        >= VirtualKey.Number0 and <= VirtualKey.Number9 => ((int)key - (int)VirtualKey.Number0).ToString(),
        VirtualKey.Space => "Space",
        VirtualKey.Enter => "Enter",
        VirtualKey.Tab => "Tab",
        VirtualKey.Back => "Backspace",
        VirtualKey.Delete => "Del",
        VirtualKey.Insert => "Ins",
        VirtualKey.PageUp => "PgUp",
        VirtualKey.PageDown => "PgDn",
        _ => key.ToString(),
    };
}
