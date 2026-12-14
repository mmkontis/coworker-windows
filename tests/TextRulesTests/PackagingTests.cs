using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Coworker.Helpers;
using Xunit;

namespace Coworker.TextRulesTests;

public sealed class PackagingTests
{
    private static XElement Manifest([CallerFilePath] string file = "") =>
        XElement.Load(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "installer", "msix", "AppxManifest.xml"));

    [Fact]
    public void TestBuildUsesADistinctDesktopIdentity()
    {
        var manifest = Manifest();
        var ns = manifest.Name.Namespace;
        var id = manifest.Element(ns + "Identity")!;
        Assert.Equal("Coworker.PackagingTest", (string?)id.Attribute("Name"));
        Assert.Equal("CN=Coworker Packaging Test", (string?)id.Attribute("Publisher"));
        Assert.Equal("x64", (string?)id.Attribute("ProcessorArchitecture"));
        Assert.Equal("Windows.Desktop", (string?)manifest.Descendants(ns + "TargetDeviceFamily").Single().Attribute("Name"));
        var app = manifest.Descendants(ns + "Application").Single();
        Assert.Equal("Coworker.exe", (string?)app.Attribute("Executable"));
        Assert.Equal("Windows.FullTrustApplication", (string?)app.Attribute("EntryPoint"));
    }

    [Fact]
    public void PackageOwnsBothCallbacksAndLeavesStartupOff()
    {
        var manifest = Manifest();
        var protocols = manifest.Descendants().Where(x => x.Name.LocalName == "Protocol")
            .Select(x => (string)x.Attribute("Name")!).Order().ToArray();
        Assert.Equal(new[] { ApiConstants.CoworkerAlternateScheme, ApiConstants.CoworkerCallbackScheme }.Order(), protocols);
        var task = manifest.Descendants().Single(x => x.Name.LocalName == "StartupTask");
        Assert.Equal("CoworkerStartup", (string?)task.Attribute("TaskId"));
        Assert.Equal("false", (string?)task.Attribute("Enabled"));
    }

    [Fact]
    public void PackageDeclaresOnlyDesktopInternetAndMicrophone()
    {
        var caps = Manifest().Descendants().Single(x => x.Name.LocalName == "Capabilities").Elements()
            .Select(x => (string)x.Attribute("Name")!).Order().ToArray();
        Assert.Equal(new[] { "internetClient", "microphone", "runFullTrust" }, caps);
    }
}
