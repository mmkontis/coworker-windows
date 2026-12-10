using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Coworker.Helpers;
using Coworker.Services;
using Xunit;

namespace Coworker.TextRulesTests;

/// Every server call of the app goes to a fixed path of the Coworker API v1 (docs/app-api/COWORKER-V1.md), taken
/// from the generated Services/CoworkerApiV1.g.cs, on the API host. No address is built by hand anywhere else.
public class ApiPathsTests
{
    /// The routes the Windows app calls (Services/ApiService.*.cs, the realtime socket in Services/RealtimeService.cs),
    /// with their method.
    public static TheoryData<string, string> WindowsRoutes => new()
    {
        { "device.connect", "POST" },
        { "device.disconnect", "POST" },
        { "me.get", "GET" },
        { "models.list", "GET" },
        { "runtime_config.get", "GET" },
        { "transcribe", "POST" },
        { "transcribe.stream", "WS" },
        { "telemetry", "POST" },
        { "words.list", "GET" },
        { "words.create", "POST" },
        { "words.update", "PUT" },
        { "words.delete", "DELETE" },
        { "history.list", "GET" },
        { "stats.dashboard", "GET" },
        { "analytics.daily", "GET" },
        { "playbooks.list", "GET" },
        { "playbooks.create", "POST" },
        { "playbooks.update", "PUT" },
        { "playbooks.delete", "DELETE" },
        { "commands.list", "GET" },
        { "commands.create", "POST" },
        { "commands.update", "PUT" },
        { "commands.delete", "DELETE" },
        { "commands.execute", "POST" },
        { "commands.actions", "GET" },
        { "chat", "POST" },
        { "chat.stream", "POST" },
        { "contexts", "GET" },
        { "links.open", "GET" },
    };

    [Theory]
    [MemberData(nameof(WindowsRoutes))]
    public void EveryRouteTheAppCallsIsLiveInTheDirectory(string id, string method)
    {
        Assert.True(CoworkerApiV1.Routes.TryGetValue(id, out var route), $"{id} is not in the directory");
        Assert.Equal(method, route!.Method);
        Assert.True(route.IsLive, $"{id} is {route.Status}");
        Assert.StartsWith(CoworkerApiV1.Prefix + "/", route.Path);
    }

    [Fact]
    public void ConstantsAreTheDirectoryPaths()
    {
        var expected = new Dictionary<string, string>
        {
            ["device.connect"] = CoworkerApiV1.DeviceConnect,
            ["device.disconnect"] = CoworkerApiV1.DeviceDisconnect,
            ["me.get"] = CoworkerApiV1.MeGet,
            ["models.list"] = CoworkerApiV1.ModelsList,
            ["runtime_config.get"] = CoworkerApiV1.RuntimeConfigGet,
            ["transcribe"] = CoworkerApiV1.Transcribe,
            ["transcribe.stream"] = CoworkerApiV1.TranscribeStream,
            ["telemetry"] = CoworkerApiV1.Telemetry,
            ["words.list"] = CoworkerApiV1.WordsList,
            ["words.create"] = CoworkerApiV1.WordsCreate,
            ["stats.dashboard"] = CoworkerApiV1.StatsDashboard,
            ["analytics.daily"] = CoworkerApiV1.AnalyticsDaily,
            ["playbooks.list"] = CoworkerApiV1.PlaybooksList,
            ["playbooks.create"] = CoworkerApiV1.PlaybooksCreate,
            ["commands.list"] = CoworkerApiV1.CommandsList,
            ["commands.create"] = CoworkerApiV1.CommandsCreate,
            ["commands.execute"] = CoworkerApiV1.CommandsExecute,
            ["commands.actions"] = CoworkerApiV1.CommandsActions,
            ["chat"] = CoworkerApiV1.Chat,
            ["chat.stream"] = CoworkerApiV1.ChatStream,
            ["contexts"] = CoworkerApiV1.Contexts,
            ["workflows.runs.resume"] = CoworkerApiV1.WorkflowsRunsResume,
        };
        foreach (var (id, path) in expected) Assert.Equal(CoworkerApiV1.Routes[id].Path, path);
    }

    [Fact]
    public void PathHelpersFillTheTemplateAndEncodeEveryParam()
    {
        Assert.Equal(Fill("words.update", "w 1/2"), CoworkerApiV1.WordsUpdate("w 1/2"));
        Assert.Equal(Fill("words.delete", "w1"), CoworkerApiV1.WordsDelete("w1"));
        Assert.Equal(Fill("playbooks.update", "p1"), CoworkerApiV1.PlaybooksUpdate("p1"));
        Assert.Equal(Fill("playbooks.delete", "p1"), CoworkerApiV1.PlaybooksDelete("p1"));
        Assert.Equal(Fill("commands.update", "c1"), CoworkerApiV1.CommandsUpdate("c1"));
        Assert.Equal(Fill("commands.delete", "c1"), CoworkerApiV1.CommandsDelete("c1"));
        Assert.Equal(Fill("history.list", "u1"), CoworkerApiV1.HistoryList("u1"));

        Assert.Equal("/coworker/v1/words/w%201%2F2", CoworkerApiV1.WordsUpdate("w 1/2"));
        Assert.Equal("/coworker/v1/transcriptions/history/user-1", CoworkerApiV1.HistoryList("user-1"));
    }

    [Fact]
    public void RootsAgree()
    {
        Assert.Equal(CoworkerApiV1.Origin + CoworkerApiV1.Prefix, CoworkerApiV1.Root);
        Assert.Equal(CoworkerApiV1.SocketOrigin + CoworkerApiV1.Prefix, CoworkerApiV1.SocketRoot);
        Assert.Equal("https://api.humanlike.co/coworker/v1", CoworkerApiV1.Root);
        Assert.Equal(CoworkerApiV1.Origin, ApiConstants.ProductionApiBaseUrl);
    }

    [Fact]
    public void CallsGoToTheApiHost()
    {
        Assert.Equal(ApiConstants.ApiBaseUrl + "/coworker/v1/words", ApiConstants.ApiUrl(CoworkerApiV1.WordsList));
        Assert.Equal("https://api.humanlike.co/coworker/v1/dashboard/stats", CoworkerApiV1.Url(CoworkerApiV1.StatsDashboard));
        Assert.Equal("http://localhost:1001/coworker/v1/models", CoworkerApiV1.Url(CoworkerApiV1.ModelsList, "http://localhost:1001"));
    }

    [Fact]
    public void DictationSocketIsTheTranscribeStream()
    {
        Assert.Equal("wss://api.humanlike.co", ApiConstants.SocketBase("https://api.humanlike.co"));
        Assert.Equal("ws://localhost:1001", ApiConstants.SocketBase("http://localhost:1001"));
        Assert.Equal(ApiConstants.SocketBase(ApiConstants.ApiBaseUrl) + "/coworker/v1/transcribe/stream", ApiConstants.WebSocketUrl);
        Assert.Equal("wss://api.humanlike.co/coworker/v1/transcribe/stream",
            CoworkerApiV1.SocketUrl(CoworkerApiV1.TranscribeStream));
    }

    [Fact]
    public void WebsitePagesOpenThroughTheirFixedLinks()
    {
        var links = ApiConstants.ApiBaseUrl + "/coworker/v1/links/";
        Assert.Equal(links + "login", ApiConstants.CoworkerLoginUrl);
        Assert.Equal(links + "connect", ApiConstants.CoworkerConnectUrl);
        Assert.Equal(links + "dashboard", ApiConstants.CoworkerDashboardUrl);
        Assert.Equal(links + "billing", ApiConstants.CoworkerBillingUrl);
        Assert.Equal(links + "pricing", ApiConstants.CoworkerPricingUrl);
        Assert.Equal(links + "about", ApiConstants.CoworkerLearnMoreUrl);
        Assert.Equal("https://api.humanlike.co/coworker/v1/links/login", ApiConstants.ProductionLoginUrl);

        // The upgrade panel treats an address with "connect" in it as the sign-in prompt (Controls/UpgradeCard).
        Assert.Contains("connect", ApiConstants.CoworkerConnectUrl);
        Assert.DoesNotContain("connect", ApiConstants.CoworkerPricingUrl);
    }

    [Fact]
    public void ChatLinkCarriesTheMessage()
    {
        Assert.Equal(ApiConstants.ApiBaseUrl + "/coworker/v1/links/dashboard-chat?message=open%20my%20%26%20mail",
            ApiConstants.DashboardChatUrl("open my & mail"));
        // links/dashboard-chat answers 400 without a message.
        Assert.Equal(ApiConstants.CoworkerDashboardUrl, ApiConstants.DashboardChatUrl("  "));
    }

    /// Files that may name a website address on purpose: the update feed (Services/UpdateService.cs, read from
    /// humanlike.co directly by every build in people's hands) and the workflow editor the app embeds
    /// (Services/WorkflowBrowser.cs, a WebView2 profile per website origin).
    private static readonly string[] WebsiteFiles =
    {
        Path.Combine("Services", "UpdateService.cs"),
        Path.Combine("Services", "WorkflowBrowser.cs"),
    };

    private static readonly Regex StringLiteral = new("\"(?:[^\"\\\\\\n]|\\\\.)*\"", RegexOptions.Compiled);
    private static readonly Regex CoworkerPath = new("/coworker(?:-lite)?(?=[/?#\"]|$)", RegexOptions.Compiled);

    [Fact]
    public void NoAddressIsBuiltByHandOutsideTheGeneratedFile()
    {
        var root = AppRoot();
        var offenders = new List<string>();
        foreach (var file in AppSources(root))
        {
            var relative = Path.GetRelativePath(root, file);
            if (relative == Path.Combine("Services", "CoworkerApiV1.g.cs") || WebsiteFiles.Contains(relative)) continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                if (line.Contains("api/coworker", StringComparison.Ordinal) ||
                    StringLiteral.Matches(line).Any(m => CoworkerPath.IsMatch(m.Value)))
                {
                    offenders.Add($"{relative}:{i + 1}: {line.Trim()}");
                }
            }
        }
        Assert.True(offenders.Count == 0, "Use CoworkerApiV1 for these:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void TheScanSeesTheAppAndCatchesAnOldPath()
    {
        var root = AppRoot();
        Assert.Contains(AppSources(root), f => f.EndsWith(Path.Combine("Services", "ApiService.Dictionary.cs"), StringComparison.Ordinal));
        Assert.Contains(StringLiteral.Matches("_api.GetAsync<X>(\"/coworker/words\")"), m => CoworkerPath.IsMatch(m.Value));
        Assert.Contains(StringLiteral.Matches("$\"{Base}/coworker\""), m => CoworkerPath.IsMatch(m.Value));
        Assert.DoesNotContain(StringLiteral.Matches("new Uri(\"ms-appx:///Assets/coworker-icon.png\")"), m => CoworkerPath.IsMatch(m.Value));
    }

    private static string Fill(string id, string value)
    {
        var template = CoworkerApiV1.Routes[id].Path;
        var colon = template.IndexOf(':');
        var end = template.IndexOf('/', colon);
        return template[..colon] + Uri.EscapeDataString(value) + (end < 0 ? "" : template[end..]);
    }

    private static IEnumerable<string> AppSources(string root) =>
        Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Where(file =>
        {
            var first = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar)[0];
            return first is not ("tests" or "installer" or "bin" or "obj" or "docs" or "store");
        });

    /// Humanlike-apps/coworker-windows: two folders up from this file, or found from the test's output folder.
    private static string AppRoot([CallerFilePath] string thisFile = "")
    {
        foreach (var start in new[] { Path.GetDirectoryName(thisFile), AppContext.BaseDirectory })
        {
            for (var dir = start; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            {
                if (File.Exists(Path.Combine(dir, "Coworker.csproj"))) return dir;
            }
        }
        throw new DirectoryNotFoundException("Coworker.csproj not found above " + thisFile);
    }
}
