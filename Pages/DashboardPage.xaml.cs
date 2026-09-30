using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Coworker.Models;
using Coworker.Services;

namespace Coworker.Pages;

public sealed partial class DashboardPage : Page
{
    private bool _isRefreshing;

    public DashboardPage()
    {
        InitializeComponent();
        LoadActions();
        Loaded += (_, _) => FetchMetrics();
    }

    private async void FetchMetrics()
    {
        if (_isRefreshing) return;
        _isRefreshing = true;

        var settings = AppSettings.Instance;
        if (string.IsNullOrEmpty(settings.AccessToken))
        {
            LoadMetrics(null, 0, "Sign in to see your stats");
            _isRefreshing = false;
            return;
        }

        LoadMetrics(null, 0, "Loading...");

        try
        {
            var statsTask = ApiService.Shared.GetDashboardStats();
            var playbooksTask = ApiService.Shared.GetPlaybooks();
            await Task.WhenAll(statsTask, playbooksTask);

            var stats = statsTask.Result;
            var playbookCount = playbooksTask.Result.Count;
            DispatcherQueue.TryEnqueue(() => LoadMetrics(stats, playbookCount));
        }
        catch (Exception ex)
        {
            LoadMetrics(null, 0, $"Error: {ex.Message}");
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private void LoadMetrics(ApiService.DashboardStats? stats, int playbookCount, string? debugNote = null)
    {
        // Match the macOS app and the web dashboard: show lifetime totals. The server
        // only exposes all-time + monthly (no weekly), so "this week" was always 0.
        var totalWords = stats?.TotalWords ?? 0;
        var totalTimeSaved = stats?.TotalTimeSaved ?? 0;
        var monthlyWords = stats?.MonthlyWords ?? 0;
        var dictionaryCount = stats?.DictionaryCount ?? 0;

        var wordsHelper = debugNote ?? $"This month: {monthlyWords:N0}";
        var timeHelper = "Lifetime saved";

        var metrics = new[]
        {
            new MetricViewModel("\uE8F2", "TOTAL WORDS", totalWords.ToString("N0"), wordsHelper, "Analytics"),
            new MetricViewModel("\uE823", "TIME SAVED", FormatTime(totalTimeSaved), timeHelper, "Analytics"),
            new MetricViewModel("\uE82D", "DICTIONARY", dictionaryCount.ToString(), "Custom entries", "Dictionary"),
            new MetricViewModel("\uE8A5", "PLAYBOOKS", playbookCount.ToString(), "Prompt templates", "Playbooks"),
        };
        MetricsRepeater.ItemsSource = metrics;
    }

    private void LoadActions()
    {
        var actions = new[]
        {
            new ActionViewModel("\uE710", "Add Entry", "New dictionary item", "Dictionary"),
            new ActionViewModel("\uE77B", "Contacts", "Manage people", "Contacts"),
            new ActionViewModel("\uE72C", "Sync Contacts", "Refresh system contacts", "SyncContacts"),
            new ActionViewModel("\uE713", "Settings", "App configuration", "Settings"),
        };
        ActionsRepeater.ItemsSource = actions;
    }

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        FetchMetrics();
    }

    private void OnMetricClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            var mainWindow = App.MainWindow as MainWindow;
            if (Enum.TryParse<AppTab>(tag, out var tab))
            {
                mainWindow?.NavigateTo(tab);
            }
        }
    }

    private void OnActionClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            var mainWindow = App.MainWindow as MainWindow;
            if (Enum.TryParse<AppTab>(tag, out var tab))
            {
                mainWindow?.NavigateTo(tab);
            }
        }
    }

    private static string FormatTime(double seconds)
    {
        var hours = (int)seconds / 3600;
        var minutes = (int)seconds / 60 % 60;
        var secs = (int)seconds % 60;

        if (hours > 0) return $"{hours}h {minutes}m";
        if (minutes > 0) return $"{minutes}m {secs}s";
        return $"{secs}s";
    }
}

public record MetricViewModel(string Icon, string Label, string Value, string Helper, string? Tag = null);
public record ActionViewModel(string Icon, string Title, string Description, string Tag);
