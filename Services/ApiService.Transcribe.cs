using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Coworker.Helpers;
using Coworker.Models;

namespace Coworker.Services;

public partial class ApiService
{
    private static readonly TimeSpan TranscribeTimeout = TimeSpan.FromSeconds(60);

    /// POST /coworker/transcribe (multipart). Throws <see cref="ApiException"/>: RateLimited on the
    /// daily quota (429, carries usage/limit/upgrade URL), Unauthorized when the session is gone.
    public async Task<string> TranscribeAudio(byte[] wavData, string language = "auto",
        string model = AppSettings.DefaultTranscriptionModel)
    {
        var requestId = Guid.NewGuid().ToString();
        var deviceId = GetDeviceId();
        var options = new ApiRequestOptions
        {
            Timeout = TranscribeTimeout,
            Headers = new Dictionary<string, string> { ["x-coworker-request-id"] = requestId },
        };

        DebugLog.Write($"transcribe POST wav={wavData.Length}B model={model} lang={language}");
        try
        {
            var json = await _api.SendAsync(HttpMethod.Post, "/coworker/transcribe",
                () => BuildTranscribeForm(wavData, deviceId, language, model, requestId), options)
                .ConfigureAwait(false);
            DebugLog.Write($"transcribe OK bodyLen={json.Length}");   // never log the body: it is the dictated text

            var result = JsonSerializer.Deserialize<TranscribeResponse>(json, JsonOpts);
            return result?.Text ?? result?.Result ?? "";
        }
        catch (JsonException ex)
        {
            throw ApiException.InvalidResponse(ex);
        }
        catch (ApiException ex)
        {
            DebugLog.Write($"transcribe failed: {ex.Kind} {ex.StatusCode}");
            throw;
        }
    }

    private static MultipartFormDataContent BuildTranscribeForm(byte[] wavData, string deviceId, string language, string model, string requestId)
    {
        var form = new MultipartFormDataContent();

        // Names are quoted explicitly: some hosts reject the unquoted form .NET emits by default.
        var audio = new ByteArrayContent(wavData);
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        audio.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
        {
            Name = "\"audio_file\"",
            FileName = "\"audio.wav\"",
        };
        form.Add(audio);

        void AddField(string name, string value)
        {
            var field = new StringContent(value);
            field.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = $"\"{name}\"" };
            form.Add(field);
        }
        AddField("device_id", deviceId);
        AddField("language", language);
        AddField("model", model);
        AddField("request_id", requestId);
        return form;
    }

    private record TranscribeResponse(
        [property: JsonPropertyName("text")] string? Text,
        [property: JsonPropertyName("result")] string? Result);
}
