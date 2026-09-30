namespace Coworker.Services;

/// <summary>
/// Placeholder. The macOS Sparkle appcast must not be read on Windows (its versions and downloads
/// are macOS builds), so nothing checks or prompts until a Windows feed exists.
/// TODO(updater): implement against a Windows appcast (see the audit's updater plan).
/// </summary>
public sealed class UpdateService
{
    public static UpdateService Shared { get; } = new();

    private UpdateService() { }

    public void StartPeriodicChecks() { }

    public Task<bool> CheckForUpdateAsync() => Task.FromResult(false);
}
