using System.Reflection;

namespace Coworker.Services.Updates;

/// <summary>
/// The Ed25519 public keys that every update installer must verify against (Mac: Info.plist SUPublicEDKey).
/// The main one is set at build time from the <c>UpdatePublicKey</c> property in Coworker.csproj, or on the command
/// line: <c>dotnet publish -p:UpdatePublicKey=&lt;base64&gt;</c>. Generate the key pair with
/// <c>installer\tools\UpdateSigner keygen</c> (see installer\README.md); the private key never goes in the repo.
/// While the property is empty the app has no way to trust an update, so updating is switched off.
/// </summary>
public static class UpdateKeys
{
    public const string BuildPropertyName = "UpdatePublicKey";

    /// A second key that is trusted as well (UpdatePublicKeySecondary in Coworker.csproj): the Mac's Sparkle key
    /// signs releases made from the Mac, the Windows release PC's own key signs releases made there.
    public const string SecondaryBuildPropertyName = "UpdatePublicKeySecondary";

    /// Every key an installer may be signed with, the main one first. Empty = updating is switched off.
    public static IReadOnlyList<string> Ed25519PublicKeys { get; } = Resolve();

    /// The main key (the Mac's SUPublicEDKey), or "" when the build has none.
    public static string Ed25519PublicKey => Ed25519PublicKeys.Count > 0 ? Ed25519PublicKeys[0] : "";

    public static bool IsConfigured => Ed25519PublicKeys.Count > 0;

    private static IReadOnlyList<string> Resolve()
    {
#if DEBUG
        // Dev/test only: exercise the updater against a mock feed signed with a throwaway key.
        var overrideKey = Environment.GetEnvironmentVariable("COWORKER_UPDATE_PUBLIC_KEY")?.Trim();
        if (!string.IsNullOrEmpty(overrideKey)) return new[] { overrideKey };
#endif
        var metadata = typeof(UpdateKeys).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToList();
        return new[] { BuildPropertyName, SecondaryBuildPropertyName }
            .Select(name => metadata.FirstOrDefault(a => a.Key == name)?.Value?.Trim() ?? "")
            .Where(key => key.Length > 0)
            .Distinct()
            .ToArray();
    }
}
