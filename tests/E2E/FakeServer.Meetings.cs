using System.Net;
using System.Text.Json.Nodes;
using Coworker.Services;
using NAudio.Wave;

namespace Coworker.E2E;

internal sealed partial class FakeServer
{
    private string? _recording;
    private int _puts;
    private int _creates;
    public string? SavedMeeting { get; private set; }
    public int RecordingRequests => _creates;
    public bool MeetingAudioReceived { get; private set; }

    private async Task HandleMeetings(HttpListenerContext context, string path)
    {
        var request = context.Request;
        var list = CoworkerApiV1.MeetingsList;
        var rows = new List<object>
        {
            new { id = "daily-sync", title = "Design review", status = "recording", platform_name = "Google Meet",
                source = "manual", created_at = DateTimeOffset.UtcNow.AddMinutes(-14) },
            new { id = "weekly", title = "Weekly team sync", status = "done", platform_name = "Zoom",
                summary = "We agreed to test the dashboard with the support team and share feedback on Friday.",
                duration_seconds = 2160, created_at = DateTimeOffset.UtcNow.AddDays(-1),
                key_points = new[] { "The first test will include five people." },
                next_steps = new[] { new { task = "Send the test plan", owner = "Alex" }, new { task = "Collect feedback", owner = "Sam" } },
                transcript = "Alex: I’ll send the plan today.\nSam: I’ll collect feedback by Friday." },
            new { id = "planning", title = "Project planning", status = "done", platform_name = "Microsoft Teams",
                summary = "The team reviewed the new milestones and picked a date for the first customer demo.",
                duration_seconds = 1740, created_at = DateTimeOffset.UtcNow.AddDays(-3),
                next_steps = new[] { new { task = "Book the room", owner = "Sam" } } }
        };
        if (SavedMeeting != null)
            rows.Insert(0, new { id = SavedMeeting, title = "Recorded meeting", status = "done", source = "device",
                created_at = DateTimeOffset.UtcNow, summary = "Meet at the office at noon.", transcript = "Office at noon." });
        if (request.HttpMethod == "GET")
        {
            if (path == list) await Json(context, 200, new { meetings = rows });
            else if (path == CoworkerApiV1.MeetingsGet("weekly")) await Json(context, 200, new { meeting = rows[1] });
            else if (SavedMeeting != null && path == CoworkerApiV1.MeetingsGet(SavedMeeting)) await Json(context, 200, new { meeting = rows[0] });
            else await Json(context, 404, new { error = "Unexpected detail" });
            return;
        }

        if (path == "/meeting-audio" && request.HttpMethod == "PUT")
        {
            if (request.Headers["Authorization"] != null || request.ContentType != "audio/wav")
                throw new InvalidOperationException("Storage headers were incorrect");
            using var stream = new MemoryStream();
            await request.InputStream.CopyToAsync(stream);
            stream.Position = 0;
            using var reader = new WaveFileReader(stream);
            var pcm = new byte[(int)reader.Length];
            if (reader.WaveFormat.SampleRate != 16000 || reader.WaveFormat.Channels != 2 || reader.WaveFormat.BitsPerSample != 16 ||
                reader.Read(pcm, 0, pcm.Length) != pcm.Length || pcm.Length < 64000)
                throw new InvalidOperationException("Expected 16 kHz stereo meeting audio");
            // Check the virtual microphone and default output independently.
            var mic = new byte[pcm.Length / 2];
            var system = new byte[pcm.Length / 2];
            for (int i = 0; i < pcm.Length; i += 4)
            {
                Buffer.BlockCopy(pcm, i, mic, i / 2, 2);
                Buffer.BlockCopy(pcm, i + 2, system, i / 2, 2);
            }
            double left = Speaker.Rms(mic), right = Speaker.Rms(system);
            Write($"Meeting mic RMS {left:F5}, system RMS {right:F5}, {reader.TotalTime.TotalSeconds:F2} seconds");
            if (left < 0.001 || right < 0.001 || mic.SequenceEqual(system))
                throw new InvalidOperationException("One meeting channel is silent or duplicated");
            if (Environment.GetEnvironmentVariable("E2E_OUT") is { Length: > 0 } output)
            {
                Speaker.SavePcm16k(mic, Path.Combine(output, "meeting-mic.wav"));
                Speaker.SavePcm16k(system, Path.Combine(output, "meeting-playback.wav"));
            }
            // Check the 750 Hz marker in 100 ms windows, tolerating output latency.
            double marker = 0;
            for (int begin = 0; begin + 3200 <= system.Length; begin += 3200)
            {
                double x = 0, y = 0;
                for (int j = 0; j < 1600; j++)
                {
                    double sample = BitConverter.ToInt16(system, begin + 2 * j) / 32768.0;
                    double angle = 2 * Math.PI * 750 * j / 16000;
                    x += sample * Math.Cos(angle);
                    y += sample * Math.Sin(angle);
                }
                marker = Math.Max(marker, Math.Sqrt(x * x + y * y) / 800);
            }
            Write($"Default playback marker {marker:F5}");
            if (marker < 0.002) throw new InvalidOperationException("Missing default playback marker");
            // Require one retry. The same still-readable WAV and meeting id must reach storage again.
            MeetingAudioReceived = ++_puts == 2;
            await Json(context, MeetingAudioReceived ? 200 : 503, new { });
            return;
        }

        var body = await JsonNode.ParseAsync(request.InputStream);
        if (path == CoworkerApiV1.MeetingsRecordingsCreate)
        {
            ++_creates;
            string? id = body?["id"]?.GetValue<string>();
            if (!Guid.TryParse(id, out _) || (_recording != null && _recording != id) ||
                body?["model"]?.GetValue<string>() != "microsoft/mai-transcribe-2")
                throw new InvalidOperationException("Unexpected recording identity or model");
            _recording = id;
            await Json(context, 201, new { meeting = new { id, status = "recording" } });
        }
        else if (_recording != null && path == CoworkerApiV1.MeetingsUpload(_recording) &&
                 body?["audio"]?["content_type"]?.GetValue<string>() == "audio/wav")
        {
            await Json(context, 200, new { upload = new { audio = new { method = "PUT", url = BaseUrl + "/meeting-audio",
                headers = new Dictionary<string,string> { ["Content-Type"] = "audio/wav" } } } });
        }
        else if (_recording != null && path == CoworkerApiV1.MeetingsUploaded(_recording) &&
                 MeetingAudioReceived && body?["duration_seconds"]?.GetValue<double>() > 1 && body?["channels"]?.GetValue<string>() == "me_others")
        {
            SavedMeeting = _recording;
            await Json(context, 200, new { meeting = new { id = SavedMeeting, status = "processing" } });
        }
        else await Json(context, 400, new { error = "Unexpected meeting request" });
    }
}
