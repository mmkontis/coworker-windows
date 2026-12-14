using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Coworker.Services;

namespace Coworker.E2E;

/// <summary>
/// A stand-in for api.humanlike.co with what dictation needs, on the app's own Coworker API v1 paths
/// (CoworkerApiV1): who the user is, the model list, the dictionary, telemetry, and the live dictation socket
/// (`start`, the audio as binary frames, `stop`) plus the HTTP upload fallback. It keeps everything the app sends
/// for each take, so the test can check the recording, and answers with the transcript the test chose. The Chat
/// page's streamed answer answers like the real one (Humanlike-node/plugins/coworker/routes.ts handleChatStream):
/// 400 "Missing device_id or message" without them, else `data: {"delta"}` events and `{"done": true}`. Anything
/// else gets a 404 and is logged.
/// </summary>
internal sealed partial class FakeServer : IDisposable
{
    public const string Email = "e2e@humanlike.co";
    public const string UserId = "e2e-user";
    public const string DeviceId = "coworker_E2E";

    private readonly HttpListener _listener = new();
    private readonly string _modelsJson;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Take> _takes = new();
    private readonly List<string> _log = new();
    private readonly List<JsonObject> _chatRequests = new();
    private readonly TaskCompletionSource _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public FakeServer(int port, string modelsJson)
    {
        BaseUrl = $"http://localhost:{port}";
        _listener.Prefixes.Add(BaseUrl + "/");
        _modelsJson = modelsJson;
    }

    public string BaseUrl { get; }

    /// The transcript the next `stop` (or upload) answers with.
    public string NextTranscript { get; set; } = "";

    /// The answer the Chat page's next streamed request gets.
    public string NextChatAnswer { get; set; } = "Hello from the end-to-end fake server.";

    /// Every body the app posted to the chat stream, in order.
    public IReadOnlyList<JsonObject> ChatRequests { get { lock (_chatRequests) return _chatRequests.ToList(); } }

    /// Completes when the app opens its live dictation socket with a bearer token: it is signed in and ready.
    public Task Connected => _connected.Task;
    private readonly TaskCompletionSource _workflowPaint = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task WorkflowPaint => _workflowPaint.Task;

    public IReadOnlyList<Take> Takes { get { lock (_takes) return _takes.ToList(); } }

    public IReadOnlyList<string> Log { get { lock (_log) return _log.ToList(); } }

    public sealed class Take
    {
        public required string Transport { get; init; }
        public JsonObject? Start { get; init; }
        public JsonObject? Stop { get; set; }
        public MemoryStream Audio { get; } = new();
        public bool Stopped { get; set; }
        public string? Answer { get; set; }
    }

    public void Start()
    {
        _listener.Start();
        _ = Task.Run(AcceptLoop);
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _listener.Stop(); } catch (ObjectDisposedException) { }
        _listener.Close();
    }

    private void Write(string line)
    {
        var stamped = $"{DateTime.UtcNow:HH:mm:ss.fff} {line}";
        lock (_log) _log.Add(stamped);
        Console.WriteLine($"  [server] {stamped}");
    }

    private async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync(); }
            catch (Exception) when (_stop.IsCancellationRequested) { return; }
            catch (HttpListenerException) { return; }
            _ = Task.Run(() => Handle(context));
        }
    }

    private async Task Handle(HttpListenerContext context)
    {
        var request = context.Request;
        var path = request.Url!.AbsolutePath;
        Write($"{request.HttpMethod} {path}{(request.IsWebSocketRequest ? " (websocket)" : "")}");
        try
        {
            if (request.IsWebSocketRequest && path == CoworkerApiV1.TranscribeStream)
            {
                await Socket(context);
                return;
            }
            if (path.StartsWith(CoworkerApiV1.MeetingsList, StringComparison.Ordinal) || path == "/meeting-audio")
            {
                await HandleMeetings(context, path);
                return;
            }
            switch (request.HttpMethod, path)
            {
                case ("POST", CoworkerApiV1.AuthEmailStart):
                    var start = await JsonNode.ParseAsync(request.InputStream);
                    if (start?["email"]?.GetValue<string>() != Email) { await Json(context, 400, new { error = "Unexpected test address" }); break; }
                    await Json(context, 200, new { sent = true });
                    break;
                case ("POST", CoworkerApiV1.AuthEmailVerify):
                    var verify = await JsonNode.ParseAsync(request.InputStream);
                    if (verify?["email"]?.GetValue<string>() != Email || verify["code"]?.GetValue<string>() != Program.SampleCode ||
                        verify["device_id"]?.GetValue<string>() != DeviceId)
                    {
                        await Json(context, 401, new { error = "Invalid test sign-in" });
                        break;
                    }
                    await Json(context, 200, new { user_id = UserId, email = Email, access_token = Program.FakeJwt() });
                    break;
                case ("GET", CoworkerApiV1.StatsDashboard):
                    await Json(context, 200, new { total_words = 174580, monthly_words = 6850, tested_typing_wpm = 40, dictionary_count = 1 });
                    break;
                case ("GET", CoworkerApiV1.AnalyticsDaily):
                    int range = int.TryParse(request.QueryString["days"], out var d) ? Math.Clamp(d, 1, 90) : 7;
                    var week = new[] { 490, 1050, 710, 1280, 360, 860, 1104 };
                    var days = Enumerable.Range(0,range).Select(i => range-i <= 7 ? week[7-range+i] :
                        (i%9 == 0 ? 0 : (i*1913+381)%2400)).ToArray();
                    var total = days.Sum();
                    var apps = new[] {
                        new { app = "Outlook", words = total * 4/10, takes = 10 },
                        new { app = "Notepad", words = total * 3/10, takes = 7 },
                        new { app = "Teams", words = total * 2/10, takes = 5 },
                        new { app = "Word", words = total - total*4/10 - total*3/10 - total*2/10, takes = 2 }
                    };
                    await Json(context, 200, new { apps, tested_typing_wpm = 40, points = days.Select((w,i) => new { date = DateTime.Today.AddDays(i+1-range).ToString("yyyy-MM-dd"), words = w, time_saved = w * 1.5 }) });
                    break;
                case ("GET", CoworkerApiV1.CommandsList):
                    await Json(context, 200, new { commands = new[] { new { id = "c1", trigger_phrase = "my signature", match_mode = "exact", action_type = "insert_text", action_config = new { text = "Best, Alex" }, is_enabled = true } } });
                    break;
                case ("GET", CoworkerApiV1.CommandsActions):
                    await Json(context, 200, new { actions = Array.Empty<object>() });
                    break;
                case ("GET", CoworkerApiV1.Contexts):
                    await Json(context, 200, new { workspaces = Array.Empty<object>(), companies = Array.Empty<object>() });
                    break;
                case ("GET", "/test/workflow-painted"):
                    context.Response.StatusCode = 204;
                    context.Response.Close();
                    _workflowPaint.TrySetResult();
                    break;
                case ("GET", "/coworker/dashboard/workflows"):
                    var content = Encoding.UTF8.GetBytes("<!doctype html><meta name='color-scheme' content='light dark'><title>Workflows</title><p>Local test page for the workflow browser</p>" +
                        "<script>requestAnimationFrame(()=>requestAnimationFrame(()=>fetch('/test/workflow-painted')))</script>");
                    context.Response.ContentType = "text/html";
                    context.Response.ContentLength64 = content.Length;
                    await context.Response.OutputStream.WriteAsync(content);
                    context.Response.Close();
                    break;
                case ("GET", CoworkerApiV1.PlaybooksList):
                    await Json(context, 200, new { playbooks = new[] {
                        new { id="p1", name="Reply to a client", description="Short, warm, one clear next step", example_count=4, updated_at=DateTime.UtcNow.AddDays(-0).ToString("o") },
                        new { id="p2", name="Project update", description="Explain progress and next steps", example_count=2, updated_at=DateTime.UtcNow.AddDays(-3).ToString("o") },
                        new { id="p3", name="Meeting notes", description="Decisions and action items", example_count=1, updated_at=DateTime.UtcNow.AddDays(-6).ToString("o") }
                    } });
                    break;
                case ("GET", var history) when history == CoworkerApiV1.HistoryList(UserId):
                    var appsForHistory = new[] { "Outlook", "Notepad", "Teams", "Word" };
                    var lines = new[] { "Let's meet at the office at noon. I'll bring the first draft.", "The design is ready. Could you send me your feedback by Friday?", "Add the notes from our call to the project plan.", "I sent the revised estimate to the team." };
                    await Json(context, 200, new { transcriptions = lines.Select((text,i) => new { id = "sample-" + i, result = text, active_app = appsForHistory[i], created_at = DateTime.UtcNow.AddMinutes(-8 - 41 * i - (i == 3 ? 1440 : 0)).ToString("o") })
                        .Where(item => string.IsNullOrEmpty(request.QueryString["app"]) || item.active_app == request.QueryString["app"]) });
                    break;
                case ("GET", CoworkerApiV1.MeGet):
                    await Json(context, 200, new { id = UserId, email = Email, device_id = DeviceId, tested_typing_wpm = 40, first_name = "Alex", last_name = "Morgan" });
                    break;
                case ("GET", CoworkerApiV1.ModelsList):
                    await Raw(context, 200, _modelsJson);
                    break;
                case ("GET", CoworkerApiV1.WordsList):
                    await Json(context, 200, new
                    {
                        success = true,
                        words = new[] { new { id = "w1", word = "Univation", definition = "Univation", shortcut = (string?)null } },
                        count = 1,
                    });
                    break;
                case ("POST", CoworkerApiV1.Telemetry):
                    await Drain(request);
                    await Json(context, 200, new { success = true });
                    break;
                case ("POST", CoworkerApiV1.Transcribe):
                    await HttpTranscribe(context);
                    break;
                case ("POST", CoworkerApiV1.ChatStream):
                    await ChatStream(context);
                    break;
                default:
                    await Drain(request);
                    await Raw(context, 404, "{\"success\":false,\"error\":\"Not part of the end-to-end fake server\"}");
                    break;
            }
        }
        catch (Exception ex)
        {
            Write($"handler error on {path}: {ex.GetType().Name}: {ex.Message}");
            try { context.Response.Abort(); } catch (Exception) { }
        }
    }

    private async Task Socket(HttpListenerContext context)
    {
        var hasBearer = (context.Request.Headers["Authorization"] ?? "").StartsWith("Bearer ", StringComparison.Ordinal);
        var socket = (await context.AcceptWebSocketAsync(subProtocol: null)).WebSocket;
        Write($"websocket open, bearer token: {(hasBearer ? "yes" : "NO")}");
        await Send(socket, new { type = "connected", message = "Connected to the end-to-end fake server" });
        if (hasBearer) _connected.TrySetResult();

        Take? take = null;
        var buffer = new byte[64 * 1024];
        var text = new MemoryStream();
        while (socket.State == WebSocketState.Open && !_stop.IsCancellationRequested)
        {
            WebSocketReceiveResult result;
            try { result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), _stop.Token); }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
            {
                Write($"websocket closed: {ex.Message}");
                return;
            }

            if (result.MessageType == WebSocketMessageType.Close)
            {
                Write("websocket closed by the app");
                try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); } catch (Exception) { }
                return;
            }
            if (result.MessageType == WebSocketMessageType.Binary)
            {
                take?.Audio.Write(buffer, 0, result.Count);
                continue;
            }

            text.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage) continue;
            var json = JsonNode.Parse(Encoding.UTF8.GetString(text.ToArray())) as JsonObject;
            text.SetLength(0);
            var type = json?["type"]?.GetValue<string>();
            switch (type)
            {
                case "start":
                    take = new Take { Transport = "websocket", Start = json };
                    lock (_takes) _takes.Add(take);
                    Write($"start: {json!.ToJsonString()}");
                    await Send(socket, new { type = "recording_started", message = "Recording started. Send audio as binary frames." });
                    break;
                case "stop":
                    var requestId = json?["request_id"]?.GetValue<string>();
                    if (take == null)
                    {
                        await Send(socket, new { type = "error", message = "stop without start", request_id = requestId });
                        break;
                    }
                    take.Stopped = true;
                    take.Stop = json;
                    take.Answer = NextTranscript;
                    Write($"stop: {take.Audio.Length} audio bytes, answering \"{take.Answer}\"" +
                          (json?["field"] is { } stopField ? $", field {stopField.ToJsonString()}" : ""));
                    await Task.Delay(250);   // a transcription takes a moment
                    await Send(socket, new
                    {
                        type = "transcription",
                        text = take.Answer,
                        request_id = requestId,
                        data = new { usage_remaining = 1000, is_premium = true, model_used = take.Start?["model"]?.GetValue<string>() },
                    });
                    break;
                case "cancel":
                    Write($"cancel: {json?.ToJsonString()}");
                    await Send(socket, new { type = "recording_canceled", message = "Recording canceled" });
                    break;
                default:
                    Write($"websocket message: {json?.ToJsonString()}");
                    break;
            }
        }
    }

    private async Task HttpTranscribe(HttpListenerContext context)
    {
        var take = new Take { Transport = "http" };
        await context.Request.InputStream.CopyToAsync(take.Audio);
        take.Stopped = true;
        take.Answer = NextTranscript;
        lock (_takes) _takes.Add(take);
        Write($"HTTP upload: {take.Audio.Length} bytes (multipart), answering \"{take.Answer}\"");
        await Json(context, 200, new { text = take.Answer, is_premium = true });
    }

    private async Task ChatStream(HttpListenerContext context)
    {
        using var body = new StreamReader(context.Request.InputStream, Encoding.UTF8);
        JsonObject? json;
        try { json = JsonNode.Parse(await body.ReadToEndAsync()) as JsonObject; }
        catch (JsonException) { json = null; }
        if (json != null) lock (_chatRequests) _chatRequests.Add(json);
        Write($"chat stream: {json?.ToJsonString() ?? "(no JSON body)"}");

        // The real route's first check (routes.ts handleChatStream): sendError(res, ..., 400) is { error }.
        if (string.IsNullOrEmpty(Text(json, "device_id")) || string.IsNullOrEmpty(Text(json, "message")))
        {
            await Json(context, 400, new { error = "Missing device_id or message" });
            return;
        }

        // chat.ts chatCompletionStream: the answer in pieces of about 60 characters, then done.
        var response = context.Response;
        response.StatusCode = 200;
        response.ContentType = "text/event-stream";
        response.Headers["Cache-Control"] = "no-cache";
        response.SendChunked = true;
        var words = System.Text.RegularExpressions.Regex.Split(NextChatAnswer, @"(\s+)");
        var chunk = "";
        foreach (var word in words)
        {
            if (chunk.Length + word.Length > 60 && chunk.Length > 0)
            {
                await Event(response, new { delta = chunk });
                chunk = word;
            }
            else chunk += word;
        }
        if (chunk.Length > 0) await Event(response, new { delta = chunk });
        await Event(response, new { done = true, has_function_calls = false, function_calls = (object?)null });
        response.Close();
    }

    private static string? Text(JsonObject? json, string name) =>
        json?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static async Task Event(HttpListenerResponse response, object data)
    {
        var bytes = Encoding.UTF8.GetBytes($"data: {JsonSerializer.Serialize(data)}\n\n");
        await response.OutputStream.WriteAsync(bytes);
        await response.OutputStream.FlushAsync();
    }

    private static async Task Send(WebSocket socket, object message)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);
    }

    private static Task Json(HttpListenerContext context, int status, object body) =>
        Raw(context, status, JsonSerializer.Serialize(body));

    private static async Task Raw(HttpListenerContext context, int status, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes);
        context.Response.Close();
    }

    private static async Task Drain(HttpListenerRequest request)
    {
        if (request.HasEntityBody) await request.InputStream.CopyToAsync(Stream.Null);
    }
}
