using System.Runtime.InteropServices;
using Coworker.Helpers;
using Coworker.Models;
using Windows.ApplicationModel.DataTransfer;

namespace Coworker.Services;

/// Puts text on the clipboard and pastes it into the app that had focus when dictation started
/// (Ctrl+V via SendInput), optionally followed by Enter.
public sealed class PasteService
{
    public static PasteService Shared { get; } = new();

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const ushort VK_RETURN = 0x0D;
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_V = 0x56;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    // The union is as large as its biggest member (MOUSEINPUT); declaring it makes sizeof(INPUT)
    // correct on x86 (28-byte union) as well as x64/ARM64 (32-byte).
    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    private PasteService() { }

    /// Copies <paramref name="text"/> to the clipboard and, when Auto Paste is on, pastes it into
    /// <paramref name="targetWindow"/> (the window that was focused before dictation). Call on the UI thread.
    public void PasteText(string text, IntPtr targetWindow)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
        Clipboard.Flush();

        if (!AppSettings.Instance.AutoPaste) return;

        var targetApp = GetProcessName(targetWindow);
        Task.Run(async () =>
        {
            if (targetWindow != IntPtr.Zero) NativeMethods.SetForegroundWindow(targetWindow);
            await Task.Delay(100);

            SendKeys(Key(VK_CONTROL), Key(VK_V), Key(VK_V, KEYEVENTF_KEYUP), Key(VK_CONTROL, KEYEVENTF_KEYUP));

            var settings = AppSettings.Instance;
            var submit = settings.AutoSubmitEnabled &&
                         (settings.AutoSubmitApps.Count == 0 ||
                          settings.AutoSubmitApps.Any(a => targetApp.Contains(a, StringComparison.OrdinalIgnoreCase)));
            if (submit)
            {
                await Task.Delay(10);
                SendKeys(Key(VK_RETURN), Key(VK_RETURN, KEYEVENTF_KEYUP));
            }
        });
    }

    private static INPUT Key(ushort vk, uint flags = 0) => new()
    {
        type = INPUT_KEYBOARD,
        u = new INPUTUNION { ki = new KEYBDINPUT { wVk = vk, dwFlags = flags } },
    };

    private static void SendKeys(params INPUT[] inputs) =>
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());

    private static string GetProcessName(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "";
        try
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            return System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return "";
        }
    }
}
