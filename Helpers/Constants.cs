using System.Reflection;
using Coworker.Services;

namespace Coworker.Helpers;

public static class ApiConstants
{
    // Mac reference: APIConstants in Constants.swift (nodeProductionURL / publicWebAppURL).
    public const string ProductionApiBaseUrl = CoworkerApiV1.Origin;
    public const string ProductionWebBaseUrl = "https://humanlike.co";
    public const string CoworkerCallbackScheme = "coworker-auth";
    public const string CoworkerAlternateScheme = "coworker";

    /// Humanlike-node API host. Override with COWORKER_API_BASE (e.g. http://localhost:1001).
    /// Every server call goes to a fixed path of the Coworker API v1 on this host (<see cref="ApiUrl"/>).
    public static string ApiBaseUrl { get; } = ResolveBaseUrl("COWORKER_API_BASE", ProductionApiBaseUrl);

    /// Web app host. Override with COWORKER_WEB_BASE (e.g. http://localhost:1000). Only the pages the app
    /// embeds (the workflow editor) and the update feed are read from it; API calls never go here.
    public static string WebBaseUrl { get; } = ResolveBaseUrl("COWORKER_WEB_BASE", ProductionWebBaseUrl);

    /// A route of the directory (a <see cref="CoworkerApiV1"/> path) on the API host.
    public static string ApiUrl(string path) => CoworkerApiV1.Url(path, ApiBaseUrl);

    /// The live dictation socket (transcribe.stream) on the API host: wss for https, ws for http, as on the Mac.
    public static string WebSocketUrl => CoworkerApiV1.SocketUrl(CoworkerApiV1.TranscribeStream, SocketBase(ApiBaseUrl));

    /// A website page by its fixed name (<see cref="CoworkerApiV1.Links"/>): the API host answers 302 to
    /// where the page lives now, so a page can move without a new app.
    public static string WebLink(string name, IReadOnlyDictionary<string, string>? query = null) =>
        ApiUrl(CoworkerApiV1.Link(name, query));

    public static string CoworkerLoginUrl => WebLink(CoworkerApiV1.Links.Login);
    public static string CoworkerConnectUrl => WebLink(CoworkerApiV1.Links.Connect);
    public static string CoworkerDashboardUrl => WebLink(CoworkerApiV1.Links.Dashboard);
    public static string CoworkerBillingUrl => WebLink(CoworkerApiV1.Links.Billing);
    public static string CoworkerPricingUrl => WebLink(CoworkerApiV1.Links.Pricing);
    public static string CoworkerLearnMoreUrl => WebLink(CoworkerApiV1.Links.About);

    /// The sign-in page through the production API host, for when a local server is not running.
    public static string ProductionLoginUrl => CoworkerApiV1.Url(CoworkerApiV1.Link(CoworkerApiV1.Links.Login));

    /// A new chat on the web with a first message. The link needs one, so a blank message opens the dashboard.
    public static string DashboardChatUrl(string message) => string.IsNullOrWhiteSpace(message)
        ? CoworkerDashboardUrl
        : WebLink(CoworkerApiV1.Links.DashboardChat, new Dictionary<string, string> { ["message"] = message });

    /// Marketing version (Mac CFBundleShortVersionString), single-sourced from Coworker.csproj (AppVersion).
    public static string AppVersion { get; } = ReadAppVersion();

    /// Build number (Mac CFBundleVersion, appcast sparkle:version): 4th part of the file version, from AppBuild.
    public static string AppBuild { get; } = ReadAppBuild();

    /// "1.2.0 (7)", the About string on the Mac ("{short} ({build})").
    public static string AppVersionDisplay => $"{AppVersion} ({AppBuild})";

    internal static string SocketBase(string httpBase) =>
        httpBase.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "wss://" + httpBase["https://".Length..]
        : httpBase.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "ws://" + httpBase["http://".Length..]
        : httpBase;

    private static string ResolveBaseUrl(string envVar, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(envVar)?.Trim();
        if (!string.IsNullOrEmpty(value) &&
            Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            return value.TrimEnd('/');
        }
        return fallback;
    }

    private static string ReadAppVersion()
    {
        var info = typeof(ApiConstants).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrEmpty(info)) return "1.0.0";
        var plus = info.IndexOf('+');
        return plus < 0 ? info : info[..plus];
    }

    private static string ReadAppBuild()
    {
        var file = typeof(ApiConstants).Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
        var parts = file?.Split('.');
        return parts is { Length: >= 4 } && int.TryParse(parts[3], out var build) ? build.ToString() : "1";
    }
}

public static class LanguageOption
{
    public static readonly (string Code, string Name)[] Languages = new[]
    {
        ("en", "English"),
        ("es", "Spanish"),
        ("fr", "French"),
        ("de", "German"),
        ("it", "Italian"),
        ("pt", "Portuguese"),
        ("nl", "Dutch"),
        ("pl", "Polish"),
        ("ja", "Japanese"),
        ("ko", "Korean"),
        ("zh", "Chinese"),
        ("ar", "Arabic"),
        ("hi", "Hindi"),
        ("ru", "Russian"),
        ("tr", "Turkish"),
        ("sv", "Swedish"),
        ("da", "Danish"),
        ("fi", "Finnish"),
        ("no", "Norwegian"),
        ("el", "Greek"),
        ("he", "Hebrew"),
        ("th", "Thai"),
        ("vi", "Vietnamese"),
        ("uk", "Ukrainian"),
        ("cs", "Czech"),
        ("ro", "Romanian"),
        ("hu", "Hungarian"),
        ("auto", "Auto-detect"),
    };
}
