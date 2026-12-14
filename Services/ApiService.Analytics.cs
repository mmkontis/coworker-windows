using System.Text.Json.Serialization;
using Coworker.Models;

namespace Coworker.Services;

public partial class ApiService
{
    public async Task<DashboardStats> GetDashboardStats()
    {
        try
        {
            var result = await _api.GetAsync<DashboardStatsResponse>(CoworkerApiV1.StatsDashboard);
            return new DashboardStats(
                result.TotalWords ?? 0, result.MonthlyWords ?? 0,
                result.TotalTimeSaved ?? 0, result.MonthlyTimeSaved ?? 0,
                result.DictionaryCount ?? 0, result.TestedTypingWpm);
        }
        catch (ApiException ex) when (ex.Kind is ApiErrorKind.Unauthorized or ApiErrorKind.Forbidden)
        {
            throw;
        }
        catch (ApiException)
        {
            // Fall back to building the stats from history, like the server does.
        }

        int totalWords = 0, monthlyWords = 0, weeklyWords = 0, dictCount = 0;

        try
        {
            var history = await GetTranscriptionHistory(5000);
            var now = DateTime.Now;
            var startOfMonth = new DateTime(now.Year, now.Month, 1);
            var startOfWeek = now.Date.AddDays(-(int)now.DayOfWeek);

            foreach (var item in history)
            {
                totalWords += item.WordCount;
                if (item.Timestamp >= startOfMonth) monthlyWords += item.WordCount;
                if (item.Timestamp >= startOfWeek) weeklyWords += item.WordCount;
            }
        }
        catch (ApiException) { }

        try
        {
            dictCount = (await GetDictionaryEntries()).Count;
        }
        catch (ApiException) { }

        const double wpm = 40.0;
        return new DashboardStats(totalWords, monthlyWords, totalWords / (wpm / 60.0), monthlyWords / (wpm / 60.0),
            dictCount, null, weeklyWords, weeklyWords / (wpm / 60.0));
    }

    // As on Mac, count all of today's takes, independent of the four rows shown on Home.
    public async Task<int?> FetchTodayDictations()
    {
        try
        {
            var day = await _api.GetAsync<DailyProductivityResponse>(ActivityPeriod.Path(1, TimeZoneInfo.Local.Id));
            return day.Apps?.Sum(app => app.Takes);
        }
        catch (ApiException) { return null; }
    }

    public async Task<List<DailyProductivityPoint>> FetchDailyProductivity(int days = 30)
        => (await FetchActivity(days)).Points;

    public record AppActivity(string? Name, int Words, int Takes);
    public record ActivityReport(List<DailyProductivityPoint> Points, List<AppActivity> Apps, int Wpm);

    public async Task<int?> FetchLifetimeWords()
    {
        try { return (await _api.GetAsync<DashboardStatsResponse>(CoworkerApiV1.StatsDashboard)).TotalWords; }
        catch (ApiException) { return null; }
    }

    public async Task<ActivityReport> FetchActivity(int days)
    {
        var result = await _api.GetAsync<DailyProductivityResponse>(ActivityPeriod.Path(days, TimeZoneInfo.Local.Id));
        int? local = AppSettings.Instance.TestedTypingWpm;
        int speed = local is > 0 ? local.Value : result.TestedTypingWpm is > 0 ? result.TestedTypingWpm.Value : 40;
        var points = new List<DailyProductivityPoint>();
        foreach (var day in result.Points ?? new())
        {
            if (!ActivityPeriod.TryDate(day.Date, out var date)) continue;
            int words = Math.Max(0, day.Words ?? 0);
            double saved = ActivityPeriod.Seconds(words, day.TimeSaved, local, speed);
            points.Add(new DailyProductivityPoint(date, words, saved));
        }
        var apps = (result.Apps ?? new()).Where(a => a.Words > 0).OrderByDescending(a => a.Words)
            .Select(a => new AppActivity(string.IsNullOrWhiteSpace(a.App) ? null : a.App.Trim(), a.Words, a.Takes)).ToList();
        return new ActivityReport(points.OrderBy(p => p.Date).ToList(), apps, speed);
    }

    private record DashboardStatsResponse(
        [property: JsonPropertyName("total_words")] int? TotalWords,
        [property: JsonPropertyName("monthly_words")] int? MonthlyWords,
        [property: JsonPropertyName("total_time_saved")] double? TotalTimeSaved,
        [property: JsonPropertyName("monthly_time_saved")] double? MonthlyTimeSaved,
        [property: JsonPropertyName("dictionary_count")] int? DictionaryCount,
        [property: JsonPropertyName("tested_typing_wpm")] int? TestedTypingWpm);

    private record DailyProductivityResponse(
        [property: JsonPropertyName("points")] List<DailyProductivityDto>? Points,
        [property: JsonPropertyName("apps")] List<DailyAppDto>? Apps,
        [property: JsonPropertyName("tested_typing_wpm")] int? TestedTypingWpm);

    private record DailyAppDto([property: JsonPropertyName("takes")] int Takes,
        [property: JsonPropertyName("app")] string? App, [property: JsonPropertyName("words")] int Words);

    private record DailyProductivityDto(
        [property: JsonPropertyName("date")] string? Date,
        [property: JsonPropertyName("words")] int? Words,
        [property: JsonPropertyName("time_saved")] double? TimeSaved);

    public record DashboardStats(int TotalWords, int MonthlyWords, double TotalTimeSaved,
        double MonthlyTimeSaved, int DictionaryCount, int? TestedTypingWpm,
        int WeeklyWords = 0, double WeeklyTimeSaved = 0);

    public record DailyProductivityPoint(DateTime Date, int Words, double TimeSaved);
}
