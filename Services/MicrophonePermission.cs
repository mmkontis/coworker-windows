using Microsoft.Win32;

namespace Coworker.Services;

/// <summary>
/// Windows' microphone privacy switches (Mac: AVCaptureDevice authorization). A blocked desktop app
/// still opens the microphone; it just receives silence, so the switches are read from the consent
/// store: the global one, "Let desktop apps access your microphone", and this app's own entry.
/// </summary>
public static class MicrophonePermission
{
    private const string ConsentPath = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";

    /// False when Windows will hand the app silence instead of microphone audio.
    public static bool IsAllowed()
    {
        var appKey = (Environment.ProcessPath ?? "").Replace('\\', '#');
        return !IsDenied(Registry.LocalMachine, ConsentPath) &&
               !IsDenied(Registry.CurrentUser, ConsentPath) &&
               !IsDenied(Registry.CurrentUser, ConsentPath + @"\NonPackaged") &&
               (appKey.Length == 0 || !IsDenied(Registry.CurrentUser, ConsentPath + @"\NonPackaged\" + appKey));
    }

    /// Opens Settings, Privacy &amp; security, Microphone.
    public static void OpenSettings() =>
        _ = Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-microphone"));

    private static bool IsDenied(RegistryKey root, string path)
    {
        try
        {
            using var key = root.OpenSubKey(path);
            return string.Equals(key?.GetValue("Value") as string, "Deny", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
