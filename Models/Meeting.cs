using System.Text.Json.Serialization;

namespace Coworker.Models;

internal sealed record MeetingStep(string Task, string? Owner, bool? Done);

internal sealed record Meeting(
    string Id, string? Title, string Status, string? Source, string? Summary, string? Transcript,
    [property: JsonPropertyName("platform_name")] string? Platform,
    [property: JsonPropertyName("starts_at")] DateTimeOffset? StartsAt,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("duration_seconds")] int? Seconds,
    [property: JsonPropertyName("status_detail")] string? Detail,
    [property: JsonPropertyName("key_points")] string[]? Points,
    [property: JsonPropertyName("next_steps")] MeetingStep[]? Steps)
{
    public string Name => string.IsNullOrWhiteSpace(Title) ? $"{Platform} meeting".TrimStart() : Title;
    public string Caption
    {
        get
        {
            var time = (StartsAt ?? CreatedAt).LocalDateTime;
            var day = (DateTime.Today - time.Date).Days switch
            {
                0 => "Today", 1 => "Yesterday", _ => time.ToString("ddd, MMM d")
            };
            return $"{day} {time:HH:mm}  ·  {(Source == "device" ? "Device recording" : Platform ?? "Meeting")}";
        }
    }
    public bool Active => Status is "recording" or "processing" or "joining" or "scheduled";
    public bool CanStop => Source != "device" && (Status is "recording" or "joining");
    public string Badge => Status switch
    {
        "done" when Seconds >= 60 => $"{Math.Round(Seconds.Value / 60.0)} min",
        "done" when Seconds > 0 => $"{Seconds} sec",
        "done" => "Complete", "failed" => "Failed", "cancelled" => "Cancelled",
        "recording" => "Recording", "processing" => "Processing", "joining" => "Joining",
        "scheduled" => "Scheduled", _ => Status
    };
    public string Preview => !string.IsNullOrWhiteSpace(Summary) ? Summary : Detail ?? Status switch
    {
        "recording" when Source != "device" => "The notetaker is in the call.",
        "processing" => "Coworker is preparing your notes.",
        _ => ""
    };
    public string Actions => Steps?.Length switch
    {
        null or 0 => "", 1 => "1 next step", var n => $"{n} next steps"
    };
    public bool Matches(string query) => query.Length == 0 ||
        new[] { Name, Caption, Preview }.Concat(Points ?? []).Concat(Steps?.Select(s => s.Task) ?? [])
            .Any(s => s.Contains(query, StringComparison.OrdinalIgnoreCase));
}
