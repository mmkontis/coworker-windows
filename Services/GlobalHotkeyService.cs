using System.Runtime.InteropServices;
using Coworker.Helpers;
using Coworker.Models;

namespace Coworker.Services;

/// A key or mouse press seen while <see cref="GlobalHotkeyService.SetObserver"/> is active.
public readonly record struct InputObservation(bool IsMouse, uint Vk, ShortcutModifiers Modifiers, long Timestamp);

/// <summary>
/// System-wide dictation shortcut, Escape-to-cancel and the clipboard hotkey (Mac: HotkeyManager).
/// Everything lives on one dedicated thread with its own message loop: the low-level keyboard hook, the
/// state machine and its timers, and the message window that owns the clipboard hotkey. The UI thread
/// may be busy (layout, navigation, network), and a low-level hook served late makes the whole
/// system's input lag. Events are raised on the UI thread.
/// </summary>
public sealed class GlobalHotkeyService : IHotkeyPlatform, IDisposable
{
    public static GlobalHotkeyService? Instance { get; private set; }

    private const int ClipboardHotkeyId = 1;
    private const uint MOD_NOREPEAT = 0x4000;
    private const uint CmdApply = InputNative.WM_APP + 1;
    private const uint CmdObserver = InputNative.WM_APP + 2;
    private const uint CmdQuit = InputNative.WM_APP + 3;
    private const string WindowClass = "CoworkerHotkeyWindow";

    private readonly ManualResetEventSlim _ready = new(false);
    private readonly HotkeyStateMachine _machine;
    private readonly InputNative.HookProc _keyboardProc;
    private readonly InputNative.HookProc _mouseProc;
    private readonly RawWindowNative.WndProc _windowProc;

    private Thread? _thread;
    private IntPtr _window;
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;
    private volatile int _suspendCount;
    private volatile bool _cancelArmed;
    private volatile Action<InputObservation>? _observer;

    public GlobalHotkeyService()
    {
        _machine = new HotkeyStateMachine(this, OnAction, () => _cancelArmed);
        _keyboardProc = KeyboardProc;
        _mouseProc = MouseProc;
        _windowProc = WindowProc;
        Instance = this;

        _thread = new Thread(Run) { IsBackground = true, Name = "CoworkerHotkeys" };
        _thread.Start();
        _ready.Wait(2000);
    }

    /// The dictation shortcut went down (UI thread).
    public event Action? DictationKeyDown;

    /// The dictation shortcut was released (UI thread).
    public event Action? DictationKeyUp;

    /// Escape was pressed while a take is in flight (UI thread).
    public event Action? CancelPressed;

    /// The clipboard shortcut was pressed (UI thread).
    public event Action? ClipboardHotkeyPressed;

    /// Escape only cancels while a take is in flight; the dictation controller keeps this current.
    public bool CancelArmed
    {
        set => _cancelArmed = value;
    }

    /// Re-reads the shortcuts from <see cref="AppSettings"/> (after the user changed one).
    public void RegisterAllHotkeys() => Post(CmdApply);

    /// Stops all hotkeys while a shortcut is being recorded, so pressing the current shortcut records it
    /// instead of starting a take (Mac: hotkeyManagerSuspend). Calls nest; each needs a <see cref="Resume"/>.
    public void Suspend()
    {
        Interlocked.Increment(ref _suspendCount);
        Post(CmdApply);
    }

    public void Resume()
    {
        if (Interlocked.Decrement(ref _suspendCount) < 0) Interlocked.Exchange(ref _suspendCount, 0);
        Post(CmdApply);
    }

    /// Reports every real (not injected) key press and mouse click to <paramref name="observer"/> on the UI
    /// thread until called again with null. Used for the short interval after a paste.
    public void SetObserver(Action<InputObservation>? observer)
    {
        _observer = observer;
        Post(CmdObserver);
    }

    public void Dispose()
    {
        if (Instance == this) Instance = null;
        var thread = _thread;
        if (thread == null) return;
        _thread = null;
        Post(CmdQuit);
        thread.Join(2000);
        GC.SuppressFinalize(this);
    }

    // ===== IHotkeyPlatform (hook thread) =====

    bool IHotkeyPlatform.IsKeyDown(uint vk) => InputNative.IsDown((int)vk);

    void IHotkeyPlatform.StartTimer(HotkeyTimer timer, int milliseconds) =>
        InputNative.SetTimer(_window, (UIntPtr)((int)timer + 1), (uint)milliseconds, null);

    void IHotkeyPlatform.StopTimer(HotkeyTimer timer) =>
        InputNative.KillTimer(_window, (UIntPtr)((int)timer + 1));

    // ===== Hook thread =====

    private void Run()
    {
        var instance = InputNative.GetModuleHandle(null);
        var wndClass = new RawWindowNative.WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<RawWindowNative.WNDCLASSEX>(),
            lpfnWndProc = _windowProc,
            hInstance = instance,
            lpszClassName = WindowClass,
        };
        RawWindowNative.RegisterClassEx(ref wndClass);
        _window = RawWindowNative.CreateWindowEx(0, WindowClass, "", 0, 0, 0, 0, 0, RawWindowNative.HWND_MESSAGE, IntPtr.Zero, instance, IntPtr.Zero);

        _keyboardHook = InputNative.SetWindowsHookEx(InputNative.WH_KEYBOARD_LL, _keyboardProc, instance, 0);
        DebugLog.Write($"Keyboard hook {(_keyboardHook == IntPtr.Zero ? "FAILED" : "installed")} (error {Marshal.GetLastWin32Error()})");
        Apply();
        _ready.Set();

        while (InputNative.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            InputNative.TranslateMessage(ref msg);
            InputNative.DispatchMessage(ref msg);
        }

        if (_mouseHook != IntPtr.Zero) InputNative.UnhookWindowsHookEx(_mouseHook);
        if (_keyboardHook != IntPtr.Zero) InputNative.UnhookWindowsHookEx(_keyboardHook);
        InputNative.UnregisterHotKey(_window, ClipboardHotkeyId);
        RawWindowNative.DestroyWindow(_window);
    }

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case InputNative.WM_HOTKEY when (int)wParam == ClipboardHotkeyId:
                UiThread.Post(() => ClipboardHotkeyPressed?.Invoke());
                return IntPtr.Zero;
            case InputNative.WM_TIMER:
                _machine.OnTimer((HotkeyTimer)((int)wParam - 1));
                return IntPtr.Zero;
            case CmdApply:
                Apply();
                return IntPtr.Zero;
            case CmdObserver:
                ApplyObserver();
                return IntPtr.Zero;
            case CmdQuit:
                InputNative.PostMessage(IntPtr.Zero, (uint)InputNative.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                return IntPtr.Zero;
        }
        return RawWindowNative.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private void Apply()
    {
        InputNative.UnregisterHotKey(_window, ClipboardHotkeyId);

        if (_suspendCount > 0)
        {
            _machine.Configure(HotkeyShortcut.None);
            return;
        }

        var settings = AppSettings.Instance;
        // A stored shortcut nobody can use (no modifier) falls back to the default instead of turning dictation off.
        var dictation = HotkeyShortcut.TryParse(settings.DictationShortcut, out var parsed) && parsed.IsValid
            ? parsed
            : HotkeyShortcut.TryParse(AppSettings.DefaultDictationShortcut, out parsed) ? parsed : HotkeyShortcut.None;
        _machine.Configure(dictation);

        if (HotkeyShortcut.TryParse(settings.ClipboardShortcut, out var clipboard) && clipboard.Vk != 0 && clipboard.Modifiers != ShortcutModifiers.None &&
            !InputNative.RegisterHotKey(_window, ClipboardHotkeyId, (uint)clipboard.Modifiers | MOD_NOREPEAT, clipboard.Vk))
        {
            DebugLog.Write($"Clipboard shortcut {clipboard} is in use by another app (error {Marshal.GetLastWin32Error()})");
        }
        DebugLog.Write($"Hotkeys applied: dictation={dictation} clipboard={settings.ClipboardShortcut}");
    }

    private void ApplyObserver()
    {
        var wanted = _observer != null;
        if (wanted && _mouseHook == IntPtr.Zero)
            _mouseHook = InputNative.SetWindowsHookEx(InputNative.WH_MOUSE_LL, _mouseProc, InputNative.GetModuleHandle(null), 0);
        else if (!wanted && _mouseHook != IntPtr.Zero)
        {
            InputNative.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
    }

    private void OnAction(HotkeyAction action)
    {
        DebugLog.Write($"Hotkey action: {action}");
        switch (action)
        {
            case HotkeyAction.Start:
                UiThread.Post(() => DictationKeyDown?.Invoke());
                break;
            case HotkeyAction.Stop:
                UiThread.Post(() => DictationKeyUp?.Invoke());
                break;
            case HotkeyAction.Cancel:
                UiThread.Post(() => CancelPressed?.Invoke());
                break;
        }
    }

    private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _suspendCount == 0)
        {
            try
            {
                var msg = (int)wParam;
                var vk = (uint)Marshal.ReadInt32(lParam, 0);
                var flags = (uint)Marshal.ReadInt32(lParam, 8);
                var isDown = msg is InputNative.WM_KEYDOWN or InputNative.WM_SYSKEYDOWN;
                var injected = (flags & InputNative.LLKHF_INJECTED) != 0;

                if (_machine.OnKey(vk, isDown, injected)) return (IntPtr)1;
                if (!injected) Observe(false, vk, isDown);
                if (!isDown && !injected && vk is InputNative.VK_LWIN or InputNative.VK_RWIN && _machine.WinKeyUsed)
                {
                    // A hold that used the Windows key would open the Start menu when it goes up. A key
                    // in between stops that, so swallow the release and send it again after the mask key.
                    _machine.WinKeyUsed = false;
                    InputNative.Send((InputNative.VK_UNASSIGNED, false), (InputNative.VK_UNASSIGNED, true), ((ushort)vk, true));
                    return (IntPtr)1;
                }
            }
            catch (Exception ex)
            {
                DebugLog.Write($"Keyboard hook error: {ex.Message}");
            }
        }
        return InputNative.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (int)wParam is InputNative.WM_LBUTTONDOWN or InputNative.WM_RBUTTONDOWN or InputNative.WM_MBUTTONDOWN or InputNative.WM_XBUTTONDOWN)
        {
            var injected = ((uint)Marshal.ReadInt32(lParam, 12) & InputNative.LLMHF_INJECTED) != 0;   // MSLLHOOKSTRUCT.flags
            if (!injected) Observe(true, 0, true);
        }
        return InputNative.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private void Observe(bool isMouse, uint vk, bool isDown)
    {
        var observer = _observer;
        if (observer == null || !isDown) return;

        var modifiers = ShortcutModifiers.None;
        if (InputNative.IsDown(InputNative.VK_CONTROL)) modifiers |= ShortcutModifiers.Ctrl;
        if (InputNative.IsDown(InputNative.VK_SHIFT)) modifiers |= ShortcutModifiers.Shift;
        if (InputNative.IsDown(InputNative.VK_MENU)) modifiers |= ShortcutModifiers.Alt;
        if (InputNative.IsDown(InputNative.VK_LWIN) || InputNative.IsDown(InputNative.VK_RWIN)) modifiers |= ShortcutModifiers.Win;

        var observation = new InputObservation(isMouse, vk, modifiers, Environment.TickCount64);
        UiThread.Post(() => observer(observation));
    }

    private void Post(uint command)
    {
        if (_window != IntPtr.Zero) InputNative.PostMessage(_window, command, IntPtr.Zero, IntPtr.Zero);
    }
}
