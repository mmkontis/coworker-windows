using System.Text.Json.Serialization;
using Coworker.Models;

namespace Coworker.Services;

public partial class ApiService
{
    /// The transcription models of GET /coworker/models plus the code the server marks `default`.
    public sealed record ModelCatalogResult(List<TranscriptionModel> Models, string? DefaultCode);

    /// Same call as <see cref="GetAllModels"/> but strict: throws <see cref="ApiException"/> when the
    /// server is unreachable or lists no usable transcription model, so the caller can retry
    /// instead of silently getting the built-in list (Mac: ContentViewModel.fetchModelsFromServer).
    public async Task<ModelCatalogResult> GetModelCatalogAsync(CancellationToken ct = default)
    {
        var response = await _api.GetAsync<CatalogResponse>("/coworker/models", Anonymous, ct);

        // The Mac skips entries without a code, name or description.
        var entries = (response.Transcription ?? new())
            .Where(m => !string.IsNullOrEmpty(m.Code) && m.Name != null && m.Description != null)
            .ToList();
        if (entries.Count == 0) throw ApiException.InvalidResponse();

        var models = entries.Select(m => new TranscriptionModel
        {
            Code = m.Code!,
            Name = m.Name!,
            Description = m.Description!,
            Tier = m.Tier,
            Featured = m.Featured ?? false,
            Icon = m.Icon,
        }).ToList();
        return new ModelCatalogResult(models, entries.FirstOrDefault(m => m.Default == true)?.Code);
    }

    /// The built-in catalog used while the server cannot be reached (Mac: ModelConstants.availableModels).
    public List<TranscriptionModel> BuiltInModels() => FallbackTranscriptionModels();

    private record CatalogResponse(
        [property: JsonPropertyName("transcription")] List<CatalogModelDto>? Transcription);

    private record CatalogModelDto(
        [property: JsonPropertyName("code")] string? Code,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("tier")] string? Tier,
        [property: JsonPropertyName("icon")] string? Icon,
        [property: JsonPropertyName("featured")] bool? Featured,
        [property: JsonPropertyName("default")] bool? Default);
}
