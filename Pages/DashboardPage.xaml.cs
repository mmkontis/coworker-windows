using Coworker.Models;
using Coworker.Services;
using Coworker.Paste;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Globalization;
using Windows.UI;

namespace Coworker.Pages;

public sealed partial class DashboardPage : Page
{
    private readonly AppSettings _settings = AppSettings.Instance;
    private int _request;
    private int _tip = (DateTime.Today.DayOfYear - 1) / 7;
    private static readonly (string Title, string Body, string Action, AppTab Tab)[] Tips =
    {
        ("Give names the right spelling", "Add names and specialist terms to your dictionary so Coworker knows how to write them when you speak.", "Open dictionary", AppTab.Dictionary),
        ("Keep a draft when you need one", "Using the default Ctrl+Shift shortcut? Tap Alt while recording to skip Auto-Enter for that message.", "Review Auto-Enter", AppTab.Settings),
        ("Choose how much to correct", "With Proofread set to Auto, short replies stay as dictated and longer passages get a spelling and grammar check.", "Open settings", AppTab.Settings),
        ("Say less when you repeat yourself", "Create a voice shortcut for a phrase you type often, like directions to your office or a meeting link.", "Open shortcuts", AppTab.VoiceCommands),
    };

    public DashboardPage()
    {
        InitializeComponent();
        DictateKey.ShortcutRecorded += key => SaveKeys(key, _settings.ChatShortcut);
        ChatKey.ShortcutRecorded += key => SaveKeys(_settings.DictationShortcut, key);
        HomeViewport.SizeChanged += (_, e) => FitColumn(e.NewSize.Width);
        Loaded += (_, _) => { FitColumn(HomeViewport.ActualWidth); ShowKeys(); ShowTip(); Refresh(); };
        Unloaded += (_, _) => ++_request;
    }

    // Use the page viewport, excluding the sidebar. A max-width child of a ScrollViewer
    // can otherwise be centered twice when the window opens from the sign-in page.
    private void FitColumn(double viewport)
    {
        if (viewport <= 0) return;
        var width = Math.Clamp(viewport - (viewport >= 840 ? 64 : 32), 0, 1080);
        var inset = Math.Floor((viewport - width) / 2);
        HomeColumn.Width = width;
        HomeColumn.Margin = new Thickness(inset, 0, 0, 0);
    }

    private void ShowKeys()
    {
        Coworker.Settings.ShortcutRecorder.FillKeycaps(HintKeys, _settings.DictationShortcut);
        DictateKey.Shortcut = _settings.DictationShortcut;
        ChatKey.Shortcut = _settings.ChatShortcut;
        ChatKey.IsEnabled = _settings.ChatModeEnabled;
        if (!ChatKey.IsEnabled) ChatHint.Text = "Chat mode is off";
    }

    private void SaveKeys(string dictate, string chat)
    {
        if (!HotkeyShortcut.TryParse(dictate, out var a) || !HotkeyShortcut.TryParse(chat, out var b) ||
            !a.IsValid || !b.IsValid || a == b ||
            (_settings.TranslateShortcutEnabled && HotkeyShortcut.TryParse(_settings.TranslateShortcut, out var t) && (t == a || t == b)) ||
            (_settings.ClipboardHistoryEnabled && HotkeyShortcut.TryParse(_settings.ClipboardShortcut, out var c) && (c == a || c == b)))
        {
            KeyError.Visibility = Visibility.Visible;
            ShowKeys();
            return;
        }
        KeyError.Visibility = Visibility.Collapsed;
        _settings.DictationShortcut = dictate;
        _settings.ChatShortcut = chat;
        _settings.Save();
        GlobalHotkeyService.Instance?.RegisterAllHotkeys();
        ShowKeys();
    }

    private void ShowTip()
    {
        var tip = Tips[_tip % Tips.Length];
        TipTitle.Text = tip.Title;
        TipBody.Text = tip.Body;
        TipAction.Content = tip.Action;
        TipAction.Tag = tip.Tab.ToString();
    }

    private void OnAllTips(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout();
        for (int i = 0; i < Tips.Length; i++)
        {
            int index = i;
            var option = new MenuFlyoutItem { Text = Tips[i].Title };
            option.Click += (_, _) => { _tip = index; ShowTip(); };
            menu.Items.Add(option);
        }
        menu.ShowAt((Button)sender);
    }

    private void OnNextTip(object sender, RoutedEventArgs e) { ++_tip; ShowTip(); }
    private void OnRefresh(object sender, RoutedEventArgs e) => Refresh();
    private void OnNavigate(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<AppTab>(tag, out var tab))
            NavigationService.Shared.Navigate(tab, context: tab == AppTab.Settings
                ? (_tip % Tips.Length == 1 ? "paste" : "general") : null);
    }

    private async void Refresh()
    {
        var id = ++_request;
        var name = _settings.UserFullName?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        Greeting.Text = string.IsNullOrEmpty(name) ? "Welcome back" : $"Hi, {name}";
        var history = LoadRecentAsync(id);
        var count = ApiService.Shared.FetchTodayDictations();
        try
        {
            var points = await ApiService.Shared.FetchDailyProductivity(7);
            if (id != _request) return;
            var week = Enumerable.Range(0, 7).Select(i => DateTime.Today.AddDays(i - 6))
                .Select(day => points.FirstOrDefault(p => p.Date.Date == day) ?? new ApiService.DailyProductivityPoint(day, 0, 0)).ToArray();
            TodayValue.Text = FormatTime(week[^1].TimeSaved);
            var takes = await count;
            if (id != _request) return;
            int words = week[^1].Words;
            TodaySummary.Text = $"{words:N0} {(words == 1 ? "word" : "words")}" +
                (takes is int n ? $" · {n:N0} {(n == 1 ? "dictation" : "dictations")}" : "");
            WeekSummary.Text = $"This week   {FormatTime(week.Sum(day => day.TimeSaved))} saved";
            WeekBars.Children.Clear();
            WeekBars.ColumnDefinitions.Clear();
            var max = Math.Max(1, week.Max(day => day.Words));
            for (int i = 0; i < week.Length; ++i)
            {
                var day = week[i];
                WeekBars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var body = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Bottom };
                body.Children.Add(new Border { Background = (Brush)Application.Current.Resources["DeskChart"],
                    MaxWidth = 30, HorizontalAlignment = HorizontalAlignment.Stretch, Height = Math.Max(4, 56.0 * day.Words / max), Opacity = i == 6 ? 1 : .26, CornerRadius = new CornerRadius(4) });
                body.Children.Add(new TextBlock { Text = day.Date.ToString("ddd", CultureInfo.CurrentCulture), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 11, Opacity = i == 6 ? 1 : .68 });
                var button = new Button { Content = body, Tag = "Analytics", BorderThickness = new Thickness(0),
                    Padding = new Thickness(0), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch };
                var label = $"{day.Date:dddd}, {day.Words:N0} words";
                AutomationProperties.SetName(button, label);
                ToolTipService.SetToolTip(button, label);
                AutomationProperties.SetAutomationId(button, $"home-day-{i}");
                button.Click += (_, _) => NavigationService.Shared.Navigate(AppTab.Analytics,
                    context: day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                Grid.SetColumn(button, i);
                WeekBars.Children.Add(button);
            }
        }
        catch (ApiException)
        {
            if (id == _request) TodaySummary.Text = "Stats unavailable. Refresh to try again.";
        }
        await history;
    }

    private async Task LoadRecentAsync(int id)
    {
        try
        {
            var recent = await ApiService.Shared.GetTranscriptionHistory(4);
            if (id != _request) return;
            RecentRows.Children.Clear();
            foreach (var item in recent.Take(4))
            {
                var row = new Grid { ColumnSpacing = 12, MinHeight = 44, BorderThickness = new Thickness(0, RecentRows.Children.Count == 0 ? 0 : 1, 0, 0),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(25, 128, 128, 128)) };
                foreach (var size in new[] { GridLength.Auto, new GridLength(1,GridUnitType.Star), GridLength.Auto, GridLength.Auto })
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = size });
                row.Children.Add(new FontIcon { Glyph = "\uE720", FontSize = 14, Opacity = .65 });
                var text = new TextBlock { Text = item.Text.ReplaceLineEndings(" "), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, VerticalAlignment = VerticalAlignment.Center };
                var time = new TextBlock { Text = item.Timestamp.ToLocalTime().ToString("t"), FontSize = 12, Opacity = .65, VerticalAlignment = VerticalAlignment.Center };
                var copy = new Button { Content = new FontIcon { Glyph = "\uE8C8", FontSize = 14 }, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(8), Padding = new Thickness(4) };
                AutomationProperties.SetName(copy, "Copy transcription");
                AutomationProperties.SetAutomationId(copy, "home-copy-" + RecentRows.Children.Count);
                ToolTipService.SetToolTip(copy, "Copy");
                copy.Click += (_, _) => copy.Content = ClipboardWriter.SetText(item.Text) ? "Copied" : "Try again";
                Grid.SetColumn(text, 1); Grid.SetColumn(time, 2); Grid.SetColumn(copy, 3);
                row.Children.Add(text); row.Children.Add(time); row.Children.Add(copy);
                RecentRows.Children.Add(row);
            }
            if (recent.Count == 0) RecentMessage("Say your first sentence. Click a text box, hold " + _settings.DictationShortcut + " and talk.");
        }
        catch (ApiException)
        {
            if (id == _request) RecentMessage("Transcriptions are unavailable. Refresh to try again.");
        }
    }

    private void RecentMessage(string message)
    {
        RecentRows.Children.Clear();
        RecentRows.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,14,0,14) });
    }

    private static string FormatTime(double seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return span.TotalHours >= 1 ? $"{(int)span.TotalHours}h {span.Minutes}m" :
            span.TotalMinutes >= 1 ? $"{span.Minutes}m {span.Seconds}s" : $"{span.Seconds}s";
    }
}
