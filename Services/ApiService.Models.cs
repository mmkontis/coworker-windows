using System.Text.Json.Serialization;
using Coworker.Models;

namespace Coworker.Services;

public partial class ApiService
{
    private static readonly ApiRequestOptions Anonymous = new() { Authenticated = false, Timeout = TimeSpan.FromSeconds(10) };

    /// GET /coworker/models (no auth). Falls back to the Mac's built-in catalog when the server is
    /// unreachable so the model picker is never empty.
    public async Task<AllModels> GetAllModels()
    {
        try
        {
            var result = await _api.GetAsync<ModelsResponse>("/coworker/models", Anonymous);
            return new AllModels(ToModels(result.Transcription), ToModels(result.Chat));
        }
        catch (ApiException)
        {
            return new AllModels(FallbackTranscriptionModels(), new List<TranscriptionModel>());
        }
    }

    private static List<TranscriptionModel> ToModels(List<ModelDto>? models) =>
        models?.Select(m => new TranscriptionModel
        {
            Code = m.Code ?? "",
            Name = m.Name ?? "",
            Description = m.Description ?? "",
            Tier = m.Tier,
            Featured = m.Featured ?? false,
            Icon = m.Icon,
        }).ToList() ?? new();

    // Mirrors ModelConstants.availableModels (Constants.swift); keep in sync with the server catalog.
    private static List<TranscriptionModel> FallbackTranscriptionModels() => new()
    {
        new() { Code = "microsoft/mai-transcribe-2", Name = "MAI-Transcribe 2", Description = "Multilingual transcription from Microsoft via OpenRouter" },
        new() { Code = "groq-whisper-v3-turbo", Name = "⚡ Fast", Description = "Fastest transcription — ideal for quick notes and everyday use", Tier = "fast", Icon = "hare", Featured = true },
        new() { Code = "gpt-4o-mini-transcribe", Name = "⚖️ Balanced", Description = "Great accuracy with fast response times", Tier = "balanced", Icon = "scalemass", Featured = true },
        new() { Code = "gpt-transcribe", Name = "\U0001F9E0 Smart", Description = "Highest quality transcription for complex or technical content", Tier = "smart", Icon = "brain.head.profile", Featured = true },
        new() { Code = "nari-qwen3-asr-fast", Name = "Qwen Fast (Nari)", Description = "Live transcription with partial text while you speak" },
        new() { Code = "nari-qwen3-asr", Name = "Qwen Standard (Nari)", Description = "Streaming Qwen transcription via Nari" },
        new() { Code = "gpt-live-transcribe", Name = "⚡️ Live (streaming)", Description = "Lowest latency — text streams in while you speak" },
        new() { Code = "gemini-3.5-transcribe-live", Name = "\U0001F680 Live (Gemini)", Description = "Fastest streaming transcription — text appears as you speak" },
        new() { Code = "gemini-3.5-transcribe", Name = "Gemini 3.5 Transcribe", Description = "High-accuracy transcription for recorded audio" },
        new() { Code = "gpt-4o-transcribe", Name = "GPT-4o Transcribe", Description = "Previous-generation high-quality OpenAI transcription" },
        new() { Code = "deepgram-nova-3-ws", Name = "Deepgram Nova-3 (streaming)", Description = "Ultra-low latency streaming via WebSocket (~270ms tail)" },
        new() { Code = "cartesia-ink", Name = "Cartesia Ink", Description = "Fast, accurate transcription from Cartesia" },
    };

    private record ModelsResponse(
        [property: JsonPropertyName("transcription")] List<ModelDto>? Transcription,
        [property: JsonPropertyName("chat")] List<ModelDto>? Chat);

    private record ModelDto(
        [property: JsonPropertyName("code")] string? Code,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("tier")] string? Tier,
        [property: JsonPropertyName("icon")] string? Icon,
        [property: JsonPropertyName("featured")] bool? Featured);

    public record AllModels(List<TranscriptionModel> Transcription, List<TranscriptionModel> Chat);
}
