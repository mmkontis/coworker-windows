namespace Coworker.Settings;

public sealed record LanguageItem(string Code, string Name);

/// The language lists of the Mac app (LanguageConstants in Constants.swift).
public static class LanguageLists
{
    /// The transcription language menu. The Mac prefixes each entry with a flag emoji; Windows
    /// renders regional-indicator pairs as two letters, so only the names are kept.
    public static IReadOnlyList<LanguageItem> Display { get; } = new LanguageItem[]
    {
        new("auto", "Auto Detect"),
        new("en", "English"),
        new("el", "Greek (Ελληνικά)"),
        new("es", "Spanish (Español)"),
        new("fr", "French (Français)"),
        new("de", "German (Deutsch)"),
        new("it", "Italian (Italiano)"),
        new("pt", "Portuguese (Português)"),
        new("ru", "Russian (Русский)"),
        new("ja", "Japanese (日本語)"),
        new("ko", "Korean (한국어)"),
        new("zh", "Chinese (中文)"),
        new("ar", "Arabic (العربية)"),
        new("hi", "Hindi (हिन्दी)"),
    };

    /// Target languages of Translation.
    public static IReadOnlyList<LanguageItem> Translation { get; } = new LanguageItem[]
    {
        new("en", "English"),
        new("es", "Spanish"),
        new("fr", "French"),
        new("de", "German"),
        new("it", "Italian"),
        new("pt", "Portuguese"),
        new("ru", "Russian"),
        new("ja", "Japanese"),
        new("ko", "Korean"),
        new("zh", "Chinese"),
        new("ar", "Arabic"),
        new("hi", "Hindi"),
        new("nl", "Dutch"),
        new("sv", "Swedish"),
        new("da", "Danish"),
        new("no", "Norwegian"),
        new("fi", "Finnish"),
        new("pl", "Polish"),
        new("tr", "Turkish"),
        new("cs", "Czech"),
        new("hu", "Hungarian"),
        new("ro", "Romanian"),
        new("bg", "Bulgarian"),
        new("hr", "Croatian"),
        new("sk", "Slovak"),
        new("sl", "Slovenian"),
        new("et", "Estonian"),
        new("lv", "Latvian"),
        new("lt", "Lithuanian"),
        new("uk", "Ukrainian"),
        new("el", "Greek"),
        new("he", "Hebrew"),
        new("th", "Thai"),
        new("vi", "Vietnamese"),
        new("id", "Indonesian"),
        new("ms", "Malay"),
        new("tl", "Filipino"),
        new("fa", "Persian"),
        new("bn", "Bengali"),
        new("ur", "Urdu"),
        new("ta", "Tamil"),
        new("te", "Telugu"),
        new("ml", "Malayalam"),
        new("kn", "Kannada"),
        new("gu", "Gujarati"),
        new("pa", "Punjabi"),
        new("mr", "Marathi"),
        new("ne", "Nepali"),
        new("si", "Sinhala"),
        new("my", "Myanmar"),
        new("km", "Khmer"),
        new("lo", "Lao"),
        new("ka", "Georgian"),
        new("am", "Amharic"),
        new("sw", "Swahili"),
        new("yo", "Yoruba"),
        new("zu", "Zulu"),
        new("af", "Afrikaans"),
        new("sq", "Albanian"),
        new("az", "Azerbaijani"),
        new("be", "Belarusian"),
        new("bs", "Bosnian"),
        new("eu", "Basque"),
        new("gl", "Galician"),
        new("is", "Icelandic"),
        new("ga", "Irish"),
        new("mk", "Macedonian"),
        new("mt", "Maltese"),
        new("cy", "Welsh"),
        new("hy", "Armenian"),
    };

    /// The Translate shortcut's source languages: Auto, then every Translation language.
    public static IReadOnlyList<LanguageItem> TranslateFrom { get; } =
        new[] { new LanguageItem("auto", "Auto") }.Concat(Translation).ToArray();

    /// The Translate shortcut's targets, the only languages its translation model writes.
    public static IReadOnlyList<LanguageItem> TranslateTo { get; } =
        Transcription.TranslationLanguages.Targets.Select(l => new LanguageItem(l.Code, l.Name)).ToArray();
}
