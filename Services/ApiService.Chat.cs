using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Coworker.Models;

namespace Coworker.Services;

// The chat-completion voice mode, plus the endpoints behind the Chat page.
public partial class ApiService
{
    private static readonly ApiRequestOptions ChatStream = new()
    {
        Timeout = TimeSpan.FromSeconds(60),
        Completion = HttpCompletionOption.ResponseHeadersRead,
    };

    /// The Chat page's answer, streamed: POST <see cref="CoworkerApiV1.ChatStream"/> with the device id, the new
    /// message and the conversation so far (<see cref="ChatStreamRequest"/>), then only the text of each `delta`
    /// event (<see cref="ChatStreamParser"/>), as the Mac's chatCompletionStream does. A refused request throws
    /// <see cref="ApiException"/>, an error event or a cut-off stream <see cref="ChatStreamException"/>; show
    /// either with <see cref="ChatErrorText"/>.
    public async IAsyncEnumerable<string> ChatCompletionStream(string message, string? model,
        IEnumerable<ChatMessage>? history = null, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var body = ChatStreamRequest.Create(GetDeviceId(), message, model,
            history?.Select(m => new ChatTurn(m.Role, m.Content)));

        using var response = await _api.SendRawAsync(HttpMethod.Post, CoworkerApiV1.ChatStream,
            ApiClient.JsonBody(body), ChatStream, ct);

        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);

        await foreach (var delta in ChatStreamParser.ReadTextAsync(reader, ct))
            yield return delta;
    }

    /// What the Chat page shows when the answer fails: the server's own words for a refused request
    /// (`{ error }`), the quota copy for 429, never raw JSON. Mac: "Something went wrong: ..." (ChatPageView).
    public static string ChatErrorText(Exception ex)
    {
        var reason = ex switch
        {
            ApiException { Kind: ApiErrorKind.Http, ServerMessage: { Length: > 0 } server } => server,
            _ => ex.Message,
        };
        return $"Something went wrong: {reason}";
    }

    private static readonly ApiRequestOptions VoiceChat = new() { Timeout = TimeSpan.FromSeconds(60) };

    /// Chat-completion voice mode (Mac: the chat_mode transcription path): the spoken question in, the
    /// AI's answer out, for pasting. One message with no history, as on the Mac, and no model: the server
    /// uses its default chat model. voice_take: one turn with no tools and no thinking, as on the Mac.
    /// POST <see cref="CoworkerApiV1.Chat"/>.
    public async Task<string> VoiceChatAsync(string question, string instructions, CancellationToken ct = default)
    {
        var body = new
        {
            device_id = GetDeviceId(),
            request_id = Guid.NewGuid().ToString().ToUpperInvariant(),
            message = question,
            context = instructions,
            enable_functions = false,
            voice_take = true,
        };
        var reply = await _api.SendJsonAsync<VoiceChatReply>(HttpMethod.Post, CoworkerApiV1.Chat, body, VoiceChat, ct);
        return reply.Response?.Trim() ?? "";
    }

    private record VoiceChatReply([property: JsonPropertyName("response")] string? Response);

    public async Task<List<(string Code, string Name)>> GetChatModels()
    {
        var all = await GetAllModels();
        return all.Chat.Select(m => (m.Code, m.Name)).ToList();
    }

    /// GET <see cref="CoworkerApiV1.Contexts"/>: workspaces + companies for the Chat page's scope dropdowns.
    public async Task<CoworkerContexts> FetchUserContexts()
    {
        var result = await _api.GetAsync<ContextsResponse>(CoworkerApiV1.Contexts);
        return new CoworkerContexts
        {
            Workspaces = result.Workspaces?.Select(w => new CoworkerWorkspace
            {
                Id = w.Id ?? "",
                Name = w.Name ?? "",
                Kind = w.Kind,
            }).ToList() ?? new(),
            Companies = result.Companies?.Select(c => new CoworkerCompany
            {
                Id = c.Id ?? "",
                Name = c.Name ?? "",
                Slug = c.Slug,
                LogoUrl = c.LogoUrl,
            }).ToList() ?? new(),
            ActiveCompanyId = result.ActiveCompanyId,
        };
    }

    private record ContextsResponse(
        [property: JsonPropertyName("workspaces")] List<WorkspaceDto>? Workspaces,
        [property: JsonPropertyName("companies")] List<CompanyDto>? Companies,
        [property: JsonPropertyName("active_company_id")] string? ActiveCompanyId);

    private record WorkspaceDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("kind")] string? Kind);

    private record CompanyDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("slug")] string? Slug,
        [property: JsonPropertyName("logo_url")] string? LogoUrl);
}
