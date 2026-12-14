using System.Globalization;

namespace Coworker.Services;

internal static class ActivityPeriod
{
    internal static string Path(int days, string zone)
    {
        var iana = TimeZoneInfo.TryConvertWindowsIdToIanaId(zone, out var mapped) ? mapped : zone;
        return $"{CoworkerApiV1.AnalyticsDaily}?days={Math.Clamp(days, 1, 90)}&tz={Uri.EscapeDataString(iana)}";
    }

    internal static bool TryDate(string? value, out DateTime day) =>
        DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);

    internal static double Seconds(int words, double? reported, int? localWpm, int fallbackWpm) =>
        localWpm is > 0 ? words * 60d / localWpm.Value :
        reported is >= 0 ? reported.Value : words * 60d / Math.Max(1, fallbackWpm);
}
