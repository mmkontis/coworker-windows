using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI;
using Windows.UI;
using Coworker.Models;
using Coworker.Services;

namespace Coworker.Pages;

public sealed partial class HistoryPage : Page
{
    private List<TranscriptionHistoryItem> _items = new();
    private string _searchText = "";

    public HistoryPage()
    {
        InitializeComponent();
        Loaded += (_, _) => LoadHistory();
    }

    private string? _selectedApp;
    private int _revision;
    private readonly List<string> _apps = new();

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _selectedApp = e.Parameter as string;
    }

    private async void LoadHistory()
    {
        int revision = ++_revision;
        _items.Clear();
        CountLabel.Text = "";
        ShowState("loading");
        DrawFilters();
        try
        {
            var historyTask = ApiService.Shared.GetTranscriptionHistory(app: _selectedApp);
            var totalTask = ApiService.Shared.FetchLifetimeWords();
            await Task.WhenAll(historyTask, totalTask);
            if (revision != _revision || !IsLoaded) return;
            _items = await historyTask;
            if (_selectedApp == null)
            {
                _apps.Clear();
                _apps.AddRange(_items.Select(i => i.App).OfType<string>()
                    .Where(a => !string.IsNullOrWhiteSpace(a)).Distinct(StringComparer.OrdinalIgnoreCase));
            }
            int? lifetime = await totalTask;
            int words = _selectedApp == null && lifetime is int count ? count : _items.Sum(i => i.WordCount);
            CountLabel.Text = $"{_items.Count:N0} {(_items.Count == 1 ? "transcription" : "transcriptions")} · {words:N0} words";
            DrawFilters();
            RenderItems();
        }
        catch (ApiException ex)
        {
            if (revision != _revision) return;
            ErrorText.Text = ApiErrorMessages.For(ex, ApiContext.History);
            ShowState("error");
        }
    }

    private void DrawFilters()
    {
        Filters.Children.Clear();
        if (_selectedApp != null && !_apps.Contains(_selectedApp)) _apps.Insert(0, _selectedApp);
        foreach (var app in new string?[] { null }.Concat(_apps))
        {
            bool selected = _selectedApp == app;
            var chip = new Button { Content = app ?? "All", Padding = new Thickness(11,4,11,4), FontSize = 13,
                BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(14) };
            chip.Background = (Brush)Application.Current.Resources["SidebarSelectedFill"];
            if (selected)
            {
                chip.Background = new SolidColorBrush(Color.FromArgb(34,36,115,242));
                chip.Foreground = (Brush)Application.Current.Resources["DeskAccent"];
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(chip,"Selected");
            }
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(chip, "history-filter-" + Filters.Children.Count);
            chip.Click += (_, _) => { if (_selectedApp != app) { _selectedApp = app; LoadHistory(); } };
            Filters.Children.Add(chip);
        }
    }

    private void RenderItems()
    {
        var filtered = _items.Where(x => x.Text.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
            x.App?.Contains(_searchText, StringComparison.OrdinalIgnoreCase) == true).ToList();
        ContentPanel.Children.Clear();
        if (filtered.Count == 0)
        {
            EmptyTitle.Text = _items.Count > 0 ? "No results found" : "No transcriptions yet";
            EmptySubtitle.Text = _items.Count > 0 ? "Try another search." : "Choose another app or start dictating.";
            ShowState("empty");
            return;
        }
        ShowState("content");
        var stroke = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"];
        foreach (var group in filtered.GroupBy(i => i.Timestamp.ToLocalTime().Date).OrderByDescending(g => g.Key))
        {
            var name = group.Key == DateTime.Today ? "Today" : group.Key == DateTime.Today.AddDays(-1) ? "Yesterday" : group.Key.ToString("D");
            ContentPanel.Children.Add(new TextBlock { Text = name, FontSize = 13, Opacity = .77, Margin = new Thickness(0,8,0,0) });
            var rows = new StackPanel();
            foreach (var item in group)
            {
                var row = new Grid { Padding = new Thickness(12,6,12,6), ColumnSpacing = 10, MinHeight = 44,
                    BorderBrush = stroke, BorderThickness = new Thickness(0,rows.Children.Count == 0 ? 0 : 1,0,0) };
                foreach (var width in new[] { GridLength.Auto, new GridLength(1,GridUnitType.Star), GridLength.Auto, GridLength.Auto })
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width=width });
                var app = item.App?.Trim();
                var badge = new Border { Width=23, Height=23, CornerRadius=new CornerRadius(6), VerticalAlignment=VerticalAlignment.Center,
                    Background = new SolidColorBrush(Color.FromArgb(34,36,115,242)),
                    Child = string.IsNullOrWhiteSpace(app) ? new FontIcon { Glyph="\uE720", FontSize=13 } :
                    new TextBlock { Text=System.Globalization.StringInfo.GetNextTextElement(app), FontSize=12,
                        VerticalAlignment=VerticalAlignment.Center, HorizontalAlignment=HorizontalAlignment.Center } };
                ToolTipService.SetToolTip(badge, app ?? "Dictation");
                row.Children.Add(badge);
                var expanded = new StackPanel { Spacing=4 };
                var text = new TextBlock { Text=item.Text, MaxLines=1, TextWrapping=TextWrapping.Wrap, TextTrimming=TextTrimming.CharacterEllipsis };
                var detail = new TextBlock { Text=$"{item.WordCount:N0} words" + (item.Duration>0 ? $" · {item.FormattedDuration}" : "") +
                    (string.IsNullOrEmpty(app) ? "" : $" · {app}"), FontSize=12, Opacity=.7, Visibility=Visibility.Collapsed };
                expanded.Children.Add(text);
                expanded.Children.Add(detail);
                var show = new Button { Content=expanded, Padding = new Thickness(2), Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness=new Thickness(0), HorizontalAlignment=HorizontalAlignment.Stretch, HorizontalContentAlignment=HorizontalAlignment.Stretch };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(show, item.Text);
                show.Click += (_,_) => { text.MaxLines = text.MaxLines == 1 ? 0 : 1; detail.Visibility = text.MaxLines == 1 ? Visibility.Collapsed : Visibility.Visible; };
                var time = new TextBlock { Text=item.Timestamp.ToLocalTime().ToString("t"), FontSize=12, Opacity=.7, VerticalAlignment=VerticalAlignment.Center };
                var copy = new Button { Content = new FontIcon { Glyph="\uE8C8",FontSize=14 }, Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness=new Thickness(0), CornerRadius=new CornerRadius(6), Padding=new Thickness(6) };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(copy,"Copy transcription");
                ToolTipService.SetToolTip(copy,"Copy");
                copy.Click += (_,_) => copy.Content = Coworker.Paste.ClipboardWriter.SetText(item.Text) ? "Copied" : "Try again";
                Grid.SetColumn(show,1); Grid.SetColumn(time,2); Grid.SetColumn(copy,3);
                row.Children.Add(show); row.Children.Add(time); row.Children.Add(copy);
                rows.Children.Add(row);
            }
            ContentPanel.Children.Add(new Border { BorderBrush=stroke, BorderThickness=new Thickness(1), CornerRadius=new CornerRadius(12), Child=rows });
        }
    }

    private void ShowState(string state)
    {
        ContentPanel.Visibility = state == "content" ? Visibility.Visible : Visibility.Collapsed;
        LoadingState.Visibility = state == "loading" ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = state == "empty" ? Visibility.Visible : Visibility.Collapsed;
        ErrorState.Visibility = state == "error" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => LoadHistory();

    private void ToggleSearch(object sender, RoutedEventArgs e)
    {
        if (SearchBox.Visibility == Visibility.Visible) { SearchBox.Text = ""; SearchBox.Visibility = Visibility.Collapsed; }
        else { SearchBox.Visibility = Visibility.Visible; SearchBox.Focus(FocusState.Programmatic); }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _searchText = SearchBox.Text;
        if (_items.Count > 0) RenderItems();
    }
}
