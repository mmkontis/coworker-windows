namespace Coworker.Helpers;

/// <summary>
/// Lightweight append-only logger for diagnosing the global hotkey / recording
/// bar pipeline. Writes to %LOCALAPPDATA%\Coworker\logs\debug.log (Settings > About > Open Logs Folder).
/// </summary>
public static class DebugLog
{
    private static readonly object Gate = new();

    private const long MaxBytes = 5 * 1024 * 1024;

    public static readonly string LogPath = AppPaths.GetPath(Path.Combine("logs", "debug.log"));

    // Logging is OFF unless "Verbose logging" is on in Settings or a "debug.flag" file exists next to settings.json.
    // Keeps the hotkey hook from touching disk on every modifier event in normal use.
    private static readonly bool Flagged = File.Exists(AppPaths.GetPath("debug.flag"));
    private static volatile bool _verbose;

    /// The "Verbose logging" switch. Set from AppSettings rather than read here: loading the settings writes to this log.
    public static bool Verbose
    {
        get => _verbose;
        set => _verbose = value;
    }

    public static void Write(string message)
    {
        if (!Flagged && !_verbose) return;
        try
        {
            lock (Gate)
            {
                var dir = Path.GetDirectoryName(LogPath);
                if (dir != null) Directory.CreateDirectory(dir);
                // The switch can stay on for weeks: keep this file and the one before it, no more.
                if (new FileInfo(LogPath) is { Exists: true, Length: > MaxBytes }) File.Move(LogPath, LogPath + ".old", overwrite: true);
                File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff}  {message}{Environment.NewLine}");
            }
        }
        catch { }
    }
}
