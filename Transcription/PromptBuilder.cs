namespace Coworker.Transcription;

/// The prompt sent with a take (Mac: ContentViewModel.buildEffectivePrompt).
public static class PromptBuilder
{
    private const string CursorHint =
        "The user is dictating inside Cursor IDE. When they mention filenames (e.g. MyComponent.tsx, utils.ts, page.tsx), " +
        "preserve the exact filename with extension as a single token. Do not split or rephrase filenames.";

    /// Translation replaces the custom prompt; a Cursor window adds the filename hint.
    public static string Build(bool translationEnabled, string translationLanguage, string customPrompt, string activeApp)
    {
        var parts = new List<string>();

        if (translationEnabled)
            parts.Add($"MUST translate to {TranslationLanguages.NameOf(translationLanguage)}");
        else if (!string.IsNullOrEmpty(customPrompt))
            parts.Add(customPrompt);

        if (activeApp.Contains("cursor", StringComparison.OrdinalIgnoreCase))
            parts.Add(CursorHint);

        return string.Join(". ", parts);
    }
}
