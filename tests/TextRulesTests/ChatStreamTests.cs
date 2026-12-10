using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Coworker.Services;
using Xunit;

namespace Coworker.TextRulesTests;

/// The Chat page's streamed answer (Services/ChatStreamProtocol.cs) against what the server takes and sends:
/// Humanlike-node/plugins/coworker/routes.ts handleChatStream (400 "Missing device_id or message") and chat.ts
/// chatCompletionStream (`data: {"delta"}` events, then `{"done": true}`, or `{"error"}`).
public class ChatStreamTests
{
    // The same settings as ApiClient.Json, which sends the body.
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static JsonObject Body(ChatStreamRequest request) =>
        JsonNode.Parse(JsonSerializer.Serialize(request, Json))!.AsObject();

    // MARK: - The request

    [Fact]
    public void TheBodyHasWhatTheServerNeeds()
    {
        var body = Body(ChatStreamRequest.Create("coworker_ABC", "  What is on today?  ", "gpt-6-luna", requestId: "REQ-1"));

        Assert.Equal("coworker_ABC", (string?)body["device_id"]);
        Assert.Equal("What is on today?", (string?)body["message"]);
        Assert.Equal("REQ-1", (string?)body["request_id"]);
        Assert.Equal("gpt-6-luna", (string?)body["model"]);
        Assert.False((bool)body["enable_functions"]!);
        Assert.True((bool)body["stream"]!);

        var messages = body["messages"]!.AsArray();
        var only = Assert.Single(messages);
        Assert.Equal("user", (string?)only!["role"]);
        Assert.Equal("What is on today?", (string?)only["content"]);
    }

    [Fact]
    public void EachRequestGetsItsOwnRequestId()
    {
        var a = ChatStreamRequest.Create("d", "hi", null);
        var b = ChatStreamRequest.Create("d", "hi", null);
        Assert.False(string.IsNullOrWhiteSpace(a.RequestId));
        Assert.NotEqual(a.RequestId, b.RequestId);
    }

    [Fact]
    public void NoModelLeavesTheChoiceToTheServer()
    {
        Assert.False(Body(ChatStreamRequest.Create("d", "hi", null)).ContainsKey("model"));
        Assert.False(Body(ChatStreamRequest.Create("d", "hi", "  ")).ContainsKey("model"));
    }

    [Fact]
    public void TheHistoryEndsWithTheNewMessage()
    {
        // The server answers from `messages` when it is sent, so the new message must be its last user turn.
        var history = new[]
        {
            new ChatTurn("user", "Hello"),
            new ChatTurn("assistant", "Hi, how can I help?"),
        };
        var request = ChatStreamRequest.Create("d", "Plan my day", null, history);

        Assert.Equal(new[] { "user", "assistant", "user" }, request.Messages.Select(t => t.Role));
        Assert.Equal("Plan my day", request.Messages[^1].Content);
    }

    [Fact]
    public void TheNewMessageIsNotSentTwiceWhenTheHistoryHasIt()
    {
        var history = new[]
        {
            new ChatTurn("user", "Hello"),
            new ChatTurn("assistant", "Hi"),
            new ChatTurn("user", "Plan my day"),
        };
        var request = ChatStreamRequest.Create("d", "Plan my day", null, history);

        Assert.Equal(3, request.Messages.Count);
        Assert.Single(request.Messages, t => t.Content == "Plan my day");
    }

    [Fact]
    public void EmptyBubblesAndOtherRolesAreLeftOut()
    {
        var history = new[]
        {
            new ChatTurn("system", "Be brief"),
            new ChatTurn("user", "Hello"),
            new ChatTurn("assistant", ""),
            new ChatTurn("user", "Again"),
            new ChatTurn("assistant", "   "),
        };
        var request = ChatStreamRequest.Create("d", "Again", null, history);

        Assert.Equal(new[] { "Hello", "Again" }, request.Messages.Select(t => t.Content));
    }

    [Fact]
    public void OnlyTheLastTenTurnsAreSent()
    {
        var history = Enumerable.Range(1, 30)
            .Select(i => new ChatTurn(i % 2 == 1 ? "user" : "assistant", $"turn {i}"))
            .ToList();
        var request = ChatStreamRequest.Create("d", "turn 31", null, history);

        Assert.Equal(ChatStreamRequest.MaxHistory, request.Messages.Count);
        Assert.Equal("turn 31", request.Messages[^1].Content);
        Assert.Equal("turn 22", request.Messages[0].Content);
    }

    // MARK: - The answer

    private static async Task<string> ReadAll(string sse)
    {
        var text = "";
        await foreach (var delta in ChatStreamParser.ReadTextAsync(new StringReader(sse)))
            text += delta;
        return text;
    }

    [Fact]
    public async Task OnlyTheTextOfTheDeltasIsShown()
    {
        // What chat.ts writes for a short answer.
        var sse =
            "data: {\"delta\":\"Hello \"}\n\n" +
            "data: {\"delta\":\"there,\\nhow are you?\"}\n\n" +
            "data: {\"done\":true,\"has_function_calls\":false,\"function_calls\":null}\n\n";

        Assert.Equal("Hello there,\nhow are you?", await ReadAll(sse));
    }

    [Fact]
    public async Task TheStreamStopsAtDone()
    {
        var sse =
            "data: {\"delta\":\"Done.\"}\n\n" +
            "data: {\"done\":true}\n\n" +
            "data: {\"delta\":\" Not this.\"}\n\n";

        Assert.Equal("Done.", await ReadAll(sse));
    }

    [Fact]
    public async Task DoneMarkerEndsTheStream()
    {
        Assert.Equal("Hi", await ReadAll("data: {\"delta\":\"Hi\"}\n\ndata: [DONE]\n\n"));
    }

    [Fact]
    public async Task AnErrorEventBecomesAReadableError()
    {
        var sse =
            "data: {\"delta\":\"Part\"}\n\n" +
            "data: {\"error\":\"The model is busy\"}\n\n";

        var ex = await Assert.ThrowsAsync<ChatStreamException>(() => ReadAll(sse));
        Assert.Equal("The model is busy", ex.Message);
    }

    [Fact]
    public async Task AStreamCutOffBeforeDoneIsAnError()
    {
        var ex = await Assert.ThrowsAsync<ChatStreamException>(() => ReadAll("data: {\"delta\":\"Half an ans\"}\n\n"));
        Assert.Equal(ChatStreamParser.CutOffMessage, ex.Message);
    }

    [Fact]
    public async Task OtherLinesAreIgnoredAndRawJsonIsNeverShown()
    {
        var sse =
            ": keep-alive\n" +
            "event: message\n" +
            "data: not json\n\n" +
            "data: {\"has_function_calls\":false}\n\n" +
            "data:{\"delta\":\"ok\"}\n\n" +
            "data: {\"done\":true}\n";

        var text = await ReadAll(sse);
        Assert.Equal("ok", text);
        Assert.DoesNotContain("{", text);
    }

    [Theory]
    [InlineData("data: {\"delta\":\"x\"}", "x", false, null)]
    [InlineData("data: {\"done\":true,\"function_calls\":null}", null, true, null)]
    [InlineData("data: {\"error\":\"Stream failed\"}", null, false, "Stream failed")]
    [InlineData("data: {\"type\":\"error\",\"message\":\"Bad request\"}", null, false, "Bad request")]
    [InlineData("data: [DONE]", null, true, null)]
    public void EachEventIsRead(string line, string? delta, bool done, string? error)
    {
        var ev = ChatStreamParser.ParseLine(line);
        Assert.NotNull(ev);
        Assert.Equal(delta, ev!.Value.Delta);
        Assert.Equal(done, ev.Value.Done);
        Assert.Equal(error, ev.Value.Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(": comment")]
    [InlineData("event: delta")]
    [InlineData("data: {oops")]
    [InlineData("data: \"just a string\"")]
    [InlineData("data: {\"done\":false}")]
    public void LinesWithoutAnEventAreSkipped(string? line)
    {
        Assert.Null(ChatStreamParser.ParseLine(line));
    }
}
