using Coworker.Models;
using Coworker.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using System.Diagnostics;
using System.Globalization;
using Windows.UI;

namespace Coworker.Pages;

public sealed partial class AnalyticsPage : Page
{
    private int _days = 30;
    private int _request;
    private DateTime? _marked;
    private ApiService.ActivityReport? _report;
    private int? _allTime;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Stopwatch _clock = new();
    private int? _speed;
    private static readonly Brush Clear = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

    public AnalyticsPage()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => MeasureSpeed();
        Loaded += (_, _) => Load();
        Unloaded += (_, _) => { ++_request; _timer.Stop(); _clock.Reset(); };
        ActualThemeChanged += (_, _) => { if (IsLoaded && _report != null) Draw(); };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string key && DateTime.TryParseExact(key, "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) _marked = day;
    }

    private void OnBack(object sender, RoutedEventArgs e) => NavigationService.Shared.Navigate(AppTab.Home);
    private void OnRefresh(object sender, RoutedEventArgs e) => Load();
    private void OnRangeClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out var days) && days != _days)
        {
            _days = days;
            Load();
        }
    }

    private void HighlightRange()
    {
        foreach (var b in new[] { Range7D, Range30D, Range90D })
        {
            bool selected = b.Tag?.ToString() == _days.ToString();
            b.Background = selected ? (Brush)Application.Current.Resources["DeskRangeSelected"] : Clear;
            b.FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            AutomationProperties.SetItemStatus(b, selected ? "Selected" : "");
        }
    }

    private async void Load()
    {
        int request = ++_request;
        EndTest();
        HighlightRange();
        _report = null;
        Status.Visibility = Visibility.Visible;
        Status.Text = "Loading analytics…";
        ReportPanel.Visibility = Visibility.Collapsed;
        try
        {
            var daily = ApiService.Shared.FetchActivity(_days);
            var total = ApiService.Shared.FetchLifetimeWords();
            await Task.WhenAll(daily, total);
            if (request != _request) return;
            _report = await daily;
            _allTime = await total;
            if (!_report.Points.Any(day => day.Words > 0))
            {
                _report = null;
                Status.Text = "No dictations in this period. Choose another range or start dictating.";
                return;
            }
            Status.Visibility = Visibility.Collapsed;
            Draw();
            ReportPanel.Visibility = Visibility.Visible;
        }
        catch (ApiException)
        {
            if (request == _request) Status.Text = "Couldn’t load your activity. Check your connection and refresh.";
        }
    }

    private double Seconds(ApiService.DailyProductivityPoint day) =>
        AppSettings.Instance.TestedTypingWpm is int speed && speed > 0 ? day.Words * 60d / speed : day.TimeSaved;

    private void Draw()
    {
        if (_report is not { } report) return;
        HighlightRange();
        var days = report.Points;
        int total = days.Sum(day => day.Words);
        int speed = AppSettings.Instance.TestedTypingWpm ?? report.Wpm;
        WordPeriod.Text = TimePeriod.Text = $"Last {_days} days";
        WordsValue.Text = total.ToString("N0");
        Average.Text = $"{(double)total / _days:N0} a day";
        TimeValue.Text = FormatTime(days.Sum(Seconds));
        SpeedNote.Text = $"At {speed} wpm";
        LifetimeValue.Text = _allTime is int n ? Math.Max(n,total).ToString("N0") : "Unavailable";
        DrawDays(days);
        DrawApps(report.Apps);
    }

    private void DrawDays(List<ApiService.DailyProductivityPoint> days)
    {
        var best = days.MaxBy(day => day.Words)!;
        var accent = (Brush)Application.Current.Resources["DeskChart"];
        var bars = new List<Border>();
        var buttons = new List<Button>();
        void Read(ApiService.DailyProductivityPoint? hover = null)
        {
            // Navigation can reveal a different bar under a stationary mouse. Keep the
            // chosen day pinned until it is clicked again or a different day is chosen.
            var day = days.FirstOrDefault(d => d.Date == _marked) ?? hover ?? best;
            var value = day.Words == 0 ? "Nothing dictated" : $"{day.Words:N0} words · {FormatTime(Seconds(day))} saved";
            Readout.Text = $"{day.Date:ddd, MMM d}    {value}";
            for (int j = 0; j < bars.Count; ++j)
            {
                bars[j].Opacity = days[j] == day ? 1 : .24;
                AutomationProperties.SetItemStatus(buttons[j], days[j].Date == _marked ? "Selected" : "");
            }
        }
        Bars.Children.Clear();
        Bars.ColumnDefinitions.Clear();
        Bars.ColumnSpacing = _days > 30 ? 2 : 5;
        for (int i = 0; i < days.Count; ++i)
        {
            var day = days[i];
            Bars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var bar = new Border { Background = accent, MaxWidth = 34, CornerRadius = new CornerRadius(_days > 30 ? 2 : 4),
                Height = Math.Max(2, 148d * day.Words / best.Words), VerticalAlignment = VerticalAlignment.Bottom };
            var box = new Grid { Height = 171, HorizontalAlignment = HorizontalAlignment.Stretch };
            box.Children.Add(bar);
            if (day == best && _days <= 30)
                box.Children.Add(new TextBlock { Text = "Best", FontSize = 10, Foreground = accent, HorizontalAlignment = HorizontalAlignment.Center });
            var button = new Button { Content = box, Background = Clear, BorderThickness = new Thickness(0),
                MinWidth = 0, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(button, $"{day.Date:D}, {day.Words:N0} words, {FormatTime(Seconds(day))} saved");
            AutomationProperties.SetAutomationId(button, $"chart-day-{i}");
            ToolTipService.SetToolTip(button, AutomationProperties.GetName(button));
            button.PointerEntered += (_, _) => Read(day);
            button.PointerExited += (_, _) => Read();
            button.GotFocus += (_, _) => Read(day);
            button.LostFocus += (_, _) => Read();
            button.Click += (_, _) => { _marked = day.Date == _marked ? null : day.Date; Read(); };
            Grid.SetColumn(button, i);
            bars.Add(bar);
            buttons.Add(button);
            Bars.Children.Add(button);
        }
        Read();
        Ticks.ColumnDefinitions.Clear();
        Ticks.Children.Clear();
        int tickCount = Math.Min(days.Count, _days == 7 ? 7 : 6);
        for (int i=0; i<tickCount; ++i)
        {
            Ticks.ColumnDefinitions.Add(new ColumnDefinition());
            int index = (int)Math.Round(i * (days.Count - 1d) / Math.Max(1, tickCount-1));
            var text = new TextBlock { Text = days[index].Date.ToString("MMM d"), FontSize = 12, Opacity = .72,
                HorizontalAlignment = _days == 7 ? HorizontalAlignment.Center : i==0 ? HorizontalAlignment.Left : i==tickCount-1 ? HorizontalAlignment.Right : HorizontalAlignment.Center };
            Grid.SetColumn(text, i);
            Ticks.Children.Add(text);
        }
    }

    private void DrawApps(List<ApiService.AppActivity> apps)
    {
        AppRows.Children.Clear();
        ByApp.Visibility = apps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        int total = apps.Sum(app => app.Words);
        var colors = new[] { 0x2F9F81, 0x75849B, 0xECC139, 0x6868DD, 0x488CE2 };
        foreach (var app in apps)
        {
            int index = AppRows.Children.Count;
            int color = colors[index % colors.Length];
            var brush = new SolidColorBrush(Color.FromArgb(255,(byte)(color >> 16),(byte)(color >> 8),(byte)color));
            var row = new Grid { ColumnSpacing = 14, MinHeight = 40 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1,GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(114) });
            var title = app.Name ?? "Unknown app";
            row.Children.Add(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var track = new Grid { Height = 5, VerticalAlignment = VerticalAlignment.Center,
                Background = (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"], CornerRadius = new CornerRadius(3) };
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(app.Words,GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(apps[0].Words-app.Words,GridUnitType.Star) });
            track.Children.Add(new Border { Background = brush, CornerRadius = new CornerRadius(3) });
            Grid.SetColumn(track, 1);
            row.Children.Add(track);
            string value = $"{app.Words:N0} · {100d * app.Words / total:N0}%";
            var note = new TextBlock { Text = value, FontSize = 13, Opacity = .75, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(note,2);
            row.Children.Add(note);
            var button = new Button { Content = row, Background = Clear, Padding = new Thickness(14,0,14,0),
                BorderThickness = new Thickness(0,index==0 ? 0 : 1,0,0), BorderBrush = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"],
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(button,$"usage-{index}");
            AutomationProperties.SetName(button,$"{title} · {value}");
            if (app.Name is string appName)
                button.Click += (_, _) => NavigationService.Shared.Navigate(AppTab.History, context: appName);
            else button.IsEnabled = false;
            AppRows.Children.Add(button);
        }
    }

    private void OnSpeed(object sender, RoutedEventArgs e)
    {
        if (SpeedTestArea.Visibility == Visibility.Visible) { EndTest(); return; }
        SpeedInput.Text = "";
        SpeedTestArea.Visibility = Visibility.Visible;
        MeasureSpeed();
        SpeedInput.Focus(FocusState.Programmatic);
    }

    private void OnCancel(object sender, RoutedEventArgs e) => EndTest();
    private void EndTest()
    {
        _timer.Stop();
        _clock.Reset();
        SpeedTestArea.Visibility = Visibility.Collapsed;
    }

    private void OnSpeedInput(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || SpeedTestArea.Visibility != Visibility.Visible) return;
        if (!_clock.IsRunning && SpeedInput.Text.Trim().Length > 0) { _clock.Start(); _timer.Start(); }
        MeasureSpeed();
    }

    private void MeasureSpeed()
    {
        int words = SpeedInput.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        _speed = _clock.Elapsed.TotalSeconds >= 3 && words > 0 ? (int)Math.Round(words / _clock.Elapsed.TotalMinutes) : null;
        UseSpeed.IsEnabled = _speed is > 0;
        SpeedReadout.Text = $"{_clock.Elapsed.TotalSeconds:0}s · {words} words" + (_speed is int n ? $" · {n} wpm" : "");
    }

    private void OnUseSpeed(object sender, RoutedEventArgs e)
    {
        if (_speed is not > 0) return;
        AppSettings.Instance.TestedTypingWpm = _speed;
        AppSettings.Instance.Save();
        EndTest();
        Draw();
    }

    private static string FormatTime(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m" :
            t.TotalMinutes >= 1 ? $"{t.Minutes}m {t.Seconds}s" : $"{t.Seconds}s";
    }
}
