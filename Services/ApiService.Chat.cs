using System.Text.Json.Serialization;
using Coworker.Models;

namespace Coworker.Services;

// Legacy endpoints used by the existing Chat page. Chat is outside the port scope: nothing new
// belongs here.
public partial class ApiService
{
    private static readonly ApiRequestOptions ChatStream = new()
    {
        Timeout = TimeSpan.FromSeconds(60),
        Completion = HttpCompletionOption.ResponseHeadersRead,
    };

    public async IAsyncEnumerable<string> ChatCompletionStream(string message, string model, List<ChatMessage>? context = null)
    {
        object messagesPayload = context is { Count: > 0 }
            ? context.Select(m => new { role = m.Role, content = m.Content }).ToList()
            : new List<object> { new { role = "user", content = message } };

        using var response = await _api.SendRawAsync(HttpMethod.Post, "/coworker/chat/stream",
            ApiClient.JsonBody(new { messages = messagesPayload, model, stream = true }), ChatStream);

        using var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);

        while (!reader.EndOfStream)
        {
            var line = await reader.ReadLineAsync();
            if (string.IsNullOrEmpty(line) || !line.StartsWith("data: ")) continue;

            var data = line[6..];
            if (data == "[DONE]") break;

            yield return data;
        }
    }

    public async Task<List<(string Code, string Name)>> GetChatModels()
    {
        var all = await GetAllModels();
        return all.Chat.Select(m => (m.Code, m.Name)).ToList();
    }

    /// GET /coworker/contexts: workspaces + companies for the Chat page's scope dropdowns.
    public async Task<CoworkerContexts> FetchUserContexts()
    {
        var result = await _api.GetAsync<ContextsResponse>("/coworker/contexts", ApiRequestOptions.ViaWebProxy);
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
