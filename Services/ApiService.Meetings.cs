using Coworker.Helpers;
using Coworker.Models;
using NAudio.Utils;

namespace Coworker.Services;

public partial class ApiService
{
    private record MeetingList(Meeting[] Meetings);
    private record MeetingResult(Meeting Meeting);
    private record MeetingUpload(UploadFiles Upload);
    private record UploadFiles(UploadTarget Audio);
    private record UploadTarget(string Url, string Method, Dictionary<string,string> Headers);

    internal async Task<Meeting[]> GetMeetings(CancellationToken ct) =>
        (await _api.GetAsync<MeetingList>(CoworkerApiV1.MeetingsList + "?limit=50", ct: ct)).Meetings
        ?? throw ApiException.InvalidResponse();

    internal async Task<Meeting> GetMeeting(string id, CancellationToken ct) =>
        (await _api.GetAsync<MeetingResult>(CoworkerApiV1.MeetingsGet(id), ct: ct)).Meeting
        ?? throw ApiException.InvalidResponse();

    private async Task<Meeting> PostMeeting(string path, object payload, CancellationToken ct) =>
        (await _api.SendJsonAsync<MeetingResult>(HttpMethod.Post, path, payload, ct: ct)).Meeting
        ?? throw ApiException.InvalidResponse();

    internal Task<Meeting> SendNotetaker(string url, CancellationToken ct) =>
        PostMeeting(CoworkerApiV1.MeetingsCreate, new { meeting_url = url, model = AppSettings.DefaultTranscriptionModel }, ct);

    internal Task<Meeting> StopNotetaker(string id, CancellationToken ct) =>
        PostMeeting(CoworkerApiV1.MeetingsStop(id), new { }, ct);

    // A presigned PUT uses its own client. Never forward the Coworker session or follow redirects.
    private static readonly HttpClient RecordingStorage = new(new HttpClientHandler
        { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromMinutes(30) };

    internal async Task<Meeting> SaveRecording(string id, string owner, string title, DateTimeOffset start,
        DateTimeOffset end, Stream wav, double seconds, bool stereo, CancellationToken ct)
    {
        void CheckOwner()
        {
            ct.ThrowIfCancellationRequested();
            if (owner != SessionService.Shared.UserId) throw ApiException.NotSignedIn();
        }
        CheckOwner();
        // Keep the original UUID on retry, including when the final response was lost.
        var existing = await PostMeeting(CoworkerApiV1.MeetingsRecordingsCreate, new
        {
            id, title, started_at = start, platform = "other", app_name = stereo ? "Windows microphone and system audio" : "Windows microphone",
            model = AppSettings.DefaultTranscriptionModel
        }, ct);
        if (existing.Id != id) throw ApiException.InvalidResponse();
        if (existing.Status is "processing" or "done") return existing;

        CheckOwner();
        var audio = new { content_type = "audio/wav", bytes = wav.Length };
        var result = await _api.SendJsonAsync<MeetingUpload>(HttpMethod.Post, CoworkerApiV1.MeetingsUpload(id),
            new { audio }, ct: ct);
        var target = result.Upload?.Audio;
        if (target?.Method != "PUT" || !Uri.TryCreate(target.Url, UriKind.Absolute, out var address) ||
            !(address.Scheme == "https" || (address.IsLoopback && address.Scheme == "http" &&
               address.GetLeftPart(UriPartial.Authority) == ApiConstants.ApiBaseUrl.TrimEnd('/'))) ||
            !target.Headers.Any(h => h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)
                && h.Value == audio.content_type))
            throw ApiException.InvalidResponse();

        CheckOwner();
        wav.Position = 0;
        using var content = new StreamContent(new IgnoreDisposeStream(wav) { IgnoreDispose = true });
        content.Headers.ContentType = new(audio.content_type);
        using var response = await RecordingStorage.PutAsync(address, content, ct);
        response.EnsureSuccessStatusCode();

        CheckOwner();
        return await PostMeeting(CoworkerApiV1.MeetingsUploaded(id), new
        {
            audio, channels = stereo ? "me_others" : null, ended_at = end, end_reason = "stopped", duration_seconds = seconds
        }, ct);
    }
}
