namespace Coworker.Settings;

/// Share the tray restart path. The app already handles the single-instance lock and flushes its settings.
public static class AppRestart
{
    public static bool Restart()
    {
        if (string.IsNullOrEmpty(Environment.ProcessPath)) return false;
        try { App.Restart(); return true; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}
