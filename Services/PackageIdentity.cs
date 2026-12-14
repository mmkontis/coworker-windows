using System.Runtime.InteropServices;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;

namespace Coworker.Services;

/// Runtime package identity determines which edition Windows launched.
internal static class PackageIdentity
{
    internal static readonly string? Family = GetFamily();
    internal static bool IsPackaged => Family != null;
    internal const string StartupTaskId = "CoworkerStartup";

    private static string? GetFamily()
    {
        try { return Package.Current.Id.FamilyName; }
        catch (Exception ex) when (ex is InvalidOperationException || ex.HResult == unchecked((int)0x80073D54))
        {
            return null; // APPMODEL_ERROR_NO_PACKAGE
        }
    }

    internal static (string? Link, bool AtLogin) Activation()
    {
        if (!IsPackaged) return (null, false);
        try
        {
            var args = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
            if (args.Kind == ExtendedActivationKind.Protocol && args.Data is IProtocolActivatedEventArgs protocol)
                return (protocol.Uri.AbsoluteUri, false);
            return (null, args.Kind == ExtendedActivationKind.StartupTask);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            Coworker.Helpers.DebugLog.Write($"Cannot read activation ({ex.HResult})");
            return (null, false);
        }
    }
}
