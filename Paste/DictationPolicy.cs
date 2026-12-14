namespace Coworker.Paste;

/// Per-destination opt-in. No word limit until the user selects one.
public sealed record SendLimit(string Mode = "all", int Words = 15)
{
    public bool Allows(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        int n = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return Mode switch
        {
            "all" => true,
            "max" => Words > 0 && n <= Words,
            "min" => Words > 0 && n >= Words,
            _ => false,
        };
    }
}

public static class DictationPolicy
{
    public static string? Proofread(string? mode) => mode is "auto" or "clean" or "enhanced" ? mode : null;

    // A partial receipt is enough to avoid pasting twice. Only a complete, fresh draft can be sent.
    public static bool MaySend(bool emptyAtStart, bool emptyAtPaste, bool draft, string text, string? field, SendLimit limit)
        => emptyAtStart && emptyAtPaste && !draft && field != null && limit.Allows(text) &&
           PasteReceipt.Normalized(field).Trim() == PasteReceipt.Normalized(text).Trim();
}
