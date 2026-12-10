using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Coworker.Services;

// The wire format of the Chat page's streamed answer, POST CoworkerApiV1.ChatStream
// (Humanlike-node/plugins/coworker/routes.ts handleChatStream, chat.ts chatCompletionStream). Nothing here needs
// WinUI, so tests/TextRulesTests compiles this file and checks it on any OS.

/// One turn of the conversation, as the server takes it in `messages`.
public sealed record ChatTurn(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] string Content);

/// <summary>
/// The request body. The server answers 400 "Missing device_id or message" without <c>device_id</c> and
/// <c>message</c>. When <c>messages</c> is sent the server answers from it (its last 10 user and assistant turns)
/// rather than from <c>message</c>, so the history always ends with the new user message.
/// No tools (<c>enable_functions: false</c>), as on the Mac's plain chat (ChatPageView.runPlainChat).
/// </summary>
public sealed record ChatStreamRequest(
    [property: JsonPropertyName("device_id")] string DeviceId,
    [property: JsonPropertyName("request_id")] string RequestId,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("messages")] IReadOnlyList<ChatTurn> Messages,
    [property: JsonPropertyName("model")] string? Model,
    [property: JsonPropertyName("enable_functions")] bool EnableFunctions = false,
    [property: JsonPropertyName("stream")] bool Stream = true)
{
    /// The server only reads the last 10 turns.
    public const int MaxHistory = 10;

    /// <paramref name="history"/> is the conversation so far, with or without the new message at its end; empty
    /// turns (the assistant bubble waiting for this answer) and other roles are left out.
    public static ChatStreamRequest Create(string deviceId, string message, string? model,
        IEnumerable<ChatTurn>? history = null, string? requestId = null)
    {
        message = message.Trim();
        var turns = (history ?? Enumerable.Empty<ChatTurn>())
            .Where(t => (t.Role is "user" or "assistant") && !string.IsNullOrWhiteSpace(t.Content))
            .Select(t => t with { Content = t.Content.Trim() })
            .ToList();
        if (turns.Count == 0 || turns[^1].Role != "user" || turns[^1].Content != message)
            turns.Add(new ChatTurn("user", message));

        return new ChatStreamRequest(
            DeviceId: deviceId,
            RequestId: requestId ?? Guid.NewGuid().ToString().ToUpperInvariant(),
            Message: message,
            Messages: turns.TakeLast(MaxHistory).ToList(),
            Model: string.IsNullOrWhiteSpace(model) ? null : model);
    }
}

/// One `data:` event of the stream: `{ delta }`, `{ done: true, ... }` or `{ error }`.
public readonly record struct ChatStreamEvent(string? Delta, bool Done, string? Error);

/// An `{ error }` event, or a stream that stopped before its `done` event. The message is fit to show the user.
public sealed class ChatStreamException(string message) : Exception(message);

public static class ChatStreamParser
{
    public const string CutOffMessage = "The answer stopped before it was finished. Please try again.";

    /// The event on one line of the stream, or null for a line that carries none (blank lines, comments, other
    /// fields, JSON that is not one of the events). `data: [DONE]` counts as done.
    public static ChatStreamEvent? ParseLine(string? line)
    {
        if (line is null || !line.StartsWith("data:", StringComparison.Ordinal)) return null;
        var data = line.Length > 5 && line[5] == ' ' ? line[6..] : line[5..];
        if (data.Trim() == "[DONE]") return new ChatStreamEvent(null, true, null);

        try
        {
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            var delta = root.TryGetProperty("delta", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            var done = root.TryGetProperty("done", out var f) && f.ValueKind == JsonValueKind.True;
            var error = ErrorText(root);
            if (delta is null && !done && error is null) return null;
            return new ChatStreamEvent(delta, done, error);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // `{ error: "..." }` from chat.ts, or `{ error: { message } }` / `{ type: "error", message }` just in case.
    private static string? ErrorText(JsonElement root)
    {
        if (root.TryGetProperty("error", out var e))
        {
            if (e.ValueKind == JsonValueKind.String) return NonEmpty(e.GetString()) ?? "Something went wrong.";
            if (e.ValueKind == JsonValueKind.Object)
                return e.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                    ? NonEmpty(m.GetString()) ?? "Something went wrong."
                    : "Something went wrong.";
        }
        if (root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "error")
            return root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                ? NonEmpty(m.GetString()) ?? "Something went wrong."
                : "Something went wrong.";
        return null;
    }

    private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    /// <summary>
    /// The answer's text, piece by piece, as the server streams it. Ends at the done event; throws
    /// <see cref="ChatStreamException"/> on an error event or when the stream ends without one.
    /// </summary>
    public static async IAsyncEnumerable<string> ReadTextAsync(TextReader reader,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            if (ParseLine(line) is not { } ev) continue;
            if (ev.Error is { } error) throw new ChatStreamException(error);
            if (!string.IsNullOrEmpty(ev.Delta)) yield return ev.Delta;
            if (ev.Done) yield break;
        }
        throw new ChatStreamException(CutOffMessage);
    }
}
