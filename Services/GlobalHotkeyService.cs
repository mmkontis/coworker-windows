using System.Runtime.InteropServices;
using Coworker.Models;

namespace Coworker.Services;

public class GlobalHotkeyService : IDisposable
{
    public static GlobalHotkeyService? Instance { get; private set; }

    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_DICTATION = 1;
    private const int HOTKEY_CHAT = 2;
    private const int HOTKEY_CLIPBOARD = 3;

    [Flags]
    private enum Modifiers : uint
    {
        None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8, NoRepeat = 0x4000
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    // --- Low-level keyboard hook (for modifier-only shortcuts) ---
    // Win32 RegisterHotKey requires a non-modifier key, so a shortcut like
    // "Ctrl+Shift" (hold-to-dictate, matching the macOS app) can't be registered
    // that way. We detect those with a global WH_KEYBOARD_LL hook.
    //
    // The hook MUST live on a dedicated thread with its own message loop: an LL
    // hook is serviced by the installing thread's pump, and the WinUI UI thread
    // is frequently busy (layout, navigation, network) — installing there makes
    // key events arrive late/reordered and would make system-wide input laggy.
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const uint WM_QUIT = 0x0012;

    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12;
    private const int VK_LWIN = 0x5B, VK_RWIN = 0x5C;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
    private delegate void TimerProc(IntPtr hWnd, uint uMsg, UIntPtr nIDEvent, uint dwTime);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam;
        public uint time; public int ptX; public int ptY;
    }

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);
    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);
    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern UIntPtr SetTimer(IntPtr hWnd, UIntPtr nIDEvent, uint uElapse, TimerProc lpTimerFunc);
    [DllImport("user32.dll")]
    private static extern bool KillTimer(IntPtr hWnd, UIntPtr uIDEvent);

    private readonly IntPtr _hwnd;
    private readonly Microsoft.UI.Dispatching.DispatcherQueue _dispatcher;

    public event Action? DictationKeyDown;
    public event Action? DictationKeyUp;
    public event Action? ChatKeyDown;
    public event Action? ChatKeyUp;
    public event Action? ClipboardHotkeyPressed;

    private volatile bool _dictationHeld;
    private volatile bool _chatHeld;
    private System.Timers.Timer? _releasePoller;

    private uint _dictationMods;
    private uint _dictationVk;
    private uint _chatMods;
    private uint _chatVk;

    public GlobalHotkeyService(IntPtr hwnd, Microsoft.UI.Dispatching.DispatcherQueue dispatcher)
    {
        _hwnd = hwnd;
        _dispatcher = dispatcher;
        Instance = this;
        RegisterAllHotkeys();
    }

    public void RegisterAllHotkeys()
    {
        UnregisterAll();

        var settings = AppSettings.Instance;
        var (dm, dv) = ParseShortcut(settings.DictationShortcut);
        _dictationMods = (uint)dm; _dictationVk = dv;
        var (cm, cv) = ParseShortcut(settings.ChatShortcut);
        _chatMods = (uint)cm; _chatVk = cv;
        var (clm, clv) = ParseShortcut(settings.ClipboardShortcut);

        // Shortcuts that include a real key use RegisterHotKey (cheap, no global hook).
        if (dv != 0) RegisterHotKey(_hwnd, HOTKEY_DICTATION, (uint)(dm | Modifiers.NoRepeat), dv);
        if (cv != 0) RegisterHotKey(_hwnd, HOTKEY_CHAT, (uint)(cm | Modifiers.NoRepeat), cv);
        if (clv != 0) RegisterHotKey(_hwnd, HOTKEY_CLIPBOARD, (uint)(clm | Modifiers.NoRepeat), clv);

        // Modifier-only shortcuts (vk == 0) are handled by the low-level hook.
        _modOnlyDictationMods = dv == 0 ? (uint)dm : 0u;
        _modOnlyChatMods = cv == 0 ? (uint)cm : 0u;

        Helpers.DebugLog.Write($"RegisterAllHotkeys dict='{settings.DictationShortcut}' (mods={_dictationMods},vk={_dictationVk}) " +
            $"chat='{settings.ChatShortcut}' clip='{settings.ClipboardShortcut}' modOnlyDict={_modOnlyDictationMods} modOnlyChat={_modOnlyChatMods}");

        if (_modOnlyDictationMods != 0 || _modOnlyChatMods != 0)
            InstallKeyboardHook();
        else
            RemoveKeyboardHook();
    }

    private void UnregisterAll()
    {
        UnregisterHotKey(_hwnd, HOTKEY_DICTATION);
        UnregisterHotKey(_hwnd, HOTKEY_CHAT);
        UnregisterHotKey(_hwnd, HOTKEY_CLIPBOARD);
    }

    public void HandleHotkeyMessage(int hotkeyId)
    {
        _dispatcher.TryEnqueue(() =>
        {
            switch (hotkeyId)
            {
                case HOTKEY_DICTATION:
                    if (!_dictationHeld)
                    {
                        _dictationHeld = true;
                        _chatHeld = false;
                        DictationKeyDown?.Invoke();
                        StartReleasePolling();
                    }
                    break;
                case HOTKEY_CHAT:
                    if (!_chatHeld)
                    {
                        _chatHeld = true;
                        _dictationHeld = false;
                        ChatKeyDown?.Invoke();
                        StartReleasePolling();
                    }
                    break;
                case HOTKEY_CLIPBOARD:
                    ClipboardHotkeyPressed?.Invoke();
                    break;
            }
        });
    }

    private void StartReleasePolling()
    {
        _releasePoller?.Stop();
        _releasePoller = new System.Timers.Timer(50);
        _releasePoller.Elapsed += (_, _) => CheckKeyRelease();
        _releasePoller.Start();
    }

    private void CheckKeyRelease()
    {
        if (_dictationHeld)
        {
            if (!IsComboStillHeld(_dictationMods, _dictationVk))
            {
                _dictationHeld = false;
                _releasePoller?.Stop();
                _dispatcher.TryEnqueue(() => DictationKeyUp?.Invoke());
            }
        }
        else if (_chatHeld)
        {
            if (!IsComboStillHeld(_chatMods, _chatVk))
            {
                _chatHeld = false;
                _releasePoller?.Stop();
                _dispatcher.TryEnqueue(() => ChatKeyUp?.Invoke());
            }
        }
        else
        {
            _releasePoller?.Stop();
        }
    }

    private static bool IsComboStillHeld(uint mods, uint vk)
    {
        if (vk != 0 && (GetAsyncKeyState((int)vk) & 0x8000) != 0) return true;
        if ((mods & (uint)Modifiers.Ctrl) != 0 && (GetAsyncKeyState(0x11) & 0x8000) != 0) return true;
        if ((mods & (uint)Modifiers.Shift) != 0 && (GetAsyncKeyState(0x10) & 0x8000) != 0) return true;
        if ((mods & (uint)Modifiers.Alt) != 0 && (GetAsyncKeyState(0x12) & 0x8000) != 0) return true;
        return false;
    }

    // ===================== Modifier-only hook =====================
    //
    // Everything below runs on the dedicated hook thread: the hook callback and
    // both timer callbacks (delivered as WM_TIMER through this thread's message
    // loop). So the shared trigger state needs no locking. Only the final
    // user-visible action (the recording bar) is marshalled to the UI thread.

    private Thread? _hookThread;
    private uint _hookThreadId;
    private readonly System.Threading.ManualResetEventSlim _hookReady = new(false);

    private IntPtr _llHook;
    private LowLevelKeyboardProc? _llProc;   // kept alive so the GC won't collect it
    private TimerProc? _debounceProc;
    private TimerProc? _releaseProc;
    private UIntPtr _debounceTimerId;
    private UIntPtr _releaseTimerId;

    private uint _modOnlyDictationMods;
    private uint _modOnlyChatMods;

    private readonly HashSet<uint> _regularDown = new();   // non-modifier keys currently held
    private readonly HashSet<uint> _heldModKeys = new();   // modifier keys currently held (event-driven)
    private uint _lastMask;         // last logged modifier mask (debug throttle)
    private int _modPendingKind;    // 0 none, 1 dictation, 2 chat — armed, waiting out the debounce
    private int _modActiveKind;     // 0 none, 1 dictation, 2 chat — fired, waiting for release

    // Hold the combo this long before firing, so a quick Ctrl+Shift+<key>
    // shortcut (e.g. clipboard = Ctrl+Shift+V) cancels before the bar shows.
    private const uint ModHoldDebounceMs = 130;

    private void InstallKeyboardHook()
    {
        if (_hookThread != null) return;

        _hookReady.Reset();
        _hookThread = new Thread(HookThreadProc)
        {
            IsBackground = true,
            Name = "CoworkerHotkeyHook"
        };
        _hookThread.Start();
        _hookReady.Wait(2000);
    }

    private void HookThreadProc()
    {
        _hookThreadId = GetCurrentThreadId();
        _llProc = LowLevelKeyboardCallback;
        _debounceProc = DebounceTimerProc;
        _releaseProc = ReleaseTimerProc;

        _llHook = SetWindowsHookEx(WH_KEYBOARD_LL, _llProc, GetModuleHandle(null), 0);
        int err = Marshal.GetLastWin32Error();
        Helpers.DebugLog.Write($"InstallKeyboardHook (thread {_hookThreadId}) hHook=0x{_llHook.ToInt64():X} err={err} " +
            (_llHook == IntPtr.Zero ? "<<< FAILED" : "OK"));
        _hookReady.Set();

        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }

        KillDebounce();
        KillReleaseTimer();
        if (_llHook != IntPtr.Zero) { UnhookWindowsHookEx(_llHook); _llHook = IntPtr.Zero; }
        _llProc = null;
        Helpers.DebugLog.Write("hook thread exited");
    }

    private void RemoveKeyboardHook()
    {
        if (_hookThread == null) return;

        if (_hookThreadId != 0)
            PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _hookThread.Join(2000);

        _hookThread = null;
        _hookThreadId = 0;
        _modPendingKind = 0;
        _modActiveKind = 0;
        _regularDown.Clear();
        _heldModKeys.Clear();
        _lastMask = 0;
    }

    private IntPtr LowLevelKeyboardCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = (int)wParam;
            uint vk = (uint)Marshal.ReadInt32(lParam);   // vkCode is the first field of KBDLLHOOKSTRUCT
            bool isDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
            bool isUp = msg == WM_KEYUP || msg == WM_SYSKEYUP;

            if (IsModifierVk(vk))
            {
                if (isDown) _heldModKeys.Add(vk);
                else if (isUp) _heldModKeys.Remove(vk);
                EvaluateModOnlyState();
            }
            else if (isDown)
            {
                _regularDown.Add(vk);
                CancelPendingModTrigger();   // real shortcut / typing — not a hold
            }
            else if (isUp)
            {
                _regularDown.Remove(vk);
            }
        }
        return CallNextHookEx(_llHook, nCode, wParam, lParam);
    }

    // Hook thread only. Arms the trigger when the exact configured modifier set
    // becomes held, ends it when the set breaks.
    private void EvaluateModOnlyState()
    {
        uint held = MaskFromHeld();

        if (held != _lastMask)
        {
            Helpers.DebugLog.Write($"hook mask {_lastMask}->{held} want={_modOnlyDictationMods} " +
                $"regs={_regularDown.Count} pending={_modPendingKind} active={_modActiveKind}");
            _lastMask = held;
        }

        int match = 0;
        if (_modOnlyDictationMods != 0 && held == _modOnlyDictationMods) match = 1;
        else if (_modOnlyChatMods != 0 && held == _modOnlyChatMods) match = 2;

        if (match != 0)
        {
            if (_modActiveKind == 0 && _modPendingKind == 0 &&
                _regularDown.Count == 0 && !_dictationHeld && !_chatHeld)
            {
                _modPendingKind = match;
                Helpers.DebugLog.Write($"ARM pending kind={match} (debounce {ModHoldDebounceMs}ms)");
                KillDebounce();
                _debounceTimerId = SetTimer(IntPtr.Zero, (UIntPtr)1, ModHoldDebounceMs, _debounceProc!);
            }
        }
        else
        {
            CancelPendingModTrigger();
            EndActiveModCombo();
        }
    }

    private void DebounceTimerProc(IntPtr hWnd, uint uMsg, UIntPtr nIDEvent, uint dwTime)
    {
        KillDebounce();   // one-shot

        int kind = _modPendingKind;
        _modPendingKind = 0;
        if (kind == 0 || _regularDown.Count != 0)
        {
            Helpers.DebugLog.Write($"debounce SKIP kind={kind} regs={_regularDown.Count}");
            return;
        }

        uint want = kind == 1 ? _modOnlyDictationMods : _modOnlyChatMods;
        uint cur = MaskFromHeld();
        if (cur != want)   // released or changed during the debounce
        {
            Helpers.DebugLog.Write($"debounce SKIP released cur={cur} want={want}");
            return;
        }

        _modActiveKind = kind;
        _releaseTimerId = SetTimer(IntPtr.Zero, (UIntPtr)2, 60, _releaseProc!);
        Helpers.DebugLog.Write($"FIRE kind={kind} -> invoking {(kind == 1 ? "DictationKeyDown" : "ChatKeyDown")}");

        _dispatcher.TryEnqueue(() =>
        {
            if (kind == 1)
            {
                if (!_dictationHeld) { _dictationHeld = true; _chatHeld = false; DictationKeyDown?.Invoke(); }
            }
            else
            {
                if (!_chatHeld) { _chatHeld = true; _dictationHeld = false; ChatKeyDown?.Invoke(); }
            }
        });
    }

    // Backstop in case the hook misses a key-up: poll the modifier state while a
    // combo is active and end it once the keys are released.
    private void ReleaseTimerProc(IntPtr hWnd, uint uMsg, UIntPtr nIDEvent, uint dwTime)
    {
        if (_modActiveKind == 0) { KillReleaseTimer(); return; }
        uint want = _modActiveKind == 1 ? _modOnlyDictationMods : _modOnlyChatMods;
        if (CurrentModifierMask() != want) EndActiveModCombo();
    }

    private void CancelPendingModTrigger()
    {
        if (_modPendingKind != 0)
        {
            _modPendingKind = 0;
            KillDebounce();
        }
    }

    // Hook thread only.
    private void EndActiveModCombo()
    {
        if (_modActiveKind == 0) return;
        int kind = _modActiveKind;
        _modActiveKind = 0;
        KillReleaseTimer();
        Helpers.DebugLog.Write($"END active kind={kind} -> invoking {(kind == 1 ? "DictationKeyUp" : "ChatKeyUp")}");

        _dispatcher.TryEnqueue(() =>
        {
            if (kind == 1) { _dictationHeld = false; DictationKeyUp?.Invoke(); }
            else if (kind == 2) { _chatHeld = false; ChatKeyUp?.Invoke(); }
        });
    }

    private void KillDebounce()
    {
        if (_debounceTimerId != UIntPtr.Zero) { KillTimer(IntPtr.Zero, _debounceTimerId); _debounceTimerId = UIntPtr.Zero; }
    }

    private void KillReleaseTimer()
    {
        if (_releaseTimerId != UIntPtr.Zero) { KillTimer(IntPtr.Zero, _releaseTimerId); _releaseTimerId = UIntPtr.Zero; }
    }

    // Primary mask: derived from the hook's own key-down/up event stream, so it
    // never disagrees with GetAsyncKeyState's async timing (which lags, especially
    // for injected input). The LL hook reports side-specific vks (LCtrl 0xA2 etc).
    private uint MaskFromHeld()
    {
        uint m = 0;
        if (_heldModKeys.Contains(0x11) || _heldModKeys.Contains(0xA2) || _heldModKeys.Contains(0xA3)) m |= (uint)Modifiers.Ctrl;
        if (_heldModKeys.Contains(0x10) || _heldModKeys.Contains(0xA0) || _heldModKeys.Contains(0xA1)) m |= (uint)Modifiers.Shift;
        if (_heldModKeys.Contains(0x12) || _heldModKeys.Contains(0xA4) || _heldModKeys.Contains(0xA5)) m |= (uint)Modifiers.Alt;
        if (_heldModKeys.Contains(0x5B) || _heldModKeys.Contains(0x5C)) m |= (uint)Modifiers.Win;
        return m;
    }

    // Backstop mask (release polling only): the real async key state, which still
    // reflects a release even if the hook somehow missed the key-up event.
    private static uint CurrentModifierMask()
    {
        uint m = 0;
        if ((GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0) m |= (uint)Modifiers.Ctrl;
        if ((GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0) m |= (uint)Modifiers.Shift;
        if ((GetAsyncKeyState(VK_MENU) & 0x8000) != 0) m |= (uint)Modifiers.Alt;
        if (((GetAsyncKeyState(VK_LWIN) | GetAsyncKeyState(VK_RWIN)) & 0x8000) != 0) m |= (uint)Modifiers.Win;
        return m;
    }

    private static bool IsModifierVk(uint vk) =>
        vk is 0x10 or 0xA0 or 0xA1     // Shift / LShift / RShift
           or 0x11 or 0xA2 or 0xA3     // Ctrl / LCtrl / RCtrl
           or 0x12 or 0xA4 or 0xA5     // Alt / LAlt / RAlt
           or 0x5B or 0x5C;            // LWin / RWin

    public void Dispose()
    {
        _releasePoller?.Stop();
        _releasePoller?.Dispose();
        RemoveKeyboardHook();
        UnregisterAll();
        if (Instance == this) Instance = null;
        GC.SuppressFinalize(this);
    }

    private static (Modifiers mods, uint vk) ParseShortcut(string shortcut)
    {
        if (string.IsNullOrEmpty(shortcut)) return (Modifiers.None, 0);
        var parts = shortcut.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Modifiers mods = Modifiers.None;
        uint vk = 0;

        foreach (var part in parts)
        {
            switch (part.ToLower())
            {
                case "ctrl": case "control": mods |= Modifiers.Ctrl; break;
                case "shift": mods |= Modifiers.Shift; break;
                case "alt": mods |= Modifiers.Alt; break;
                case "win": case "windows": mods |= Modifiers.Win; break;
                default: vk = KeyNameToVk(part); break;
            }
        }
        return (mods, vk);
    }

    private static uint KeyNameToVk(string name) => name.ToUpper() switch
    {
        "A" => 0x41, "B" => 0x42, "C" => 0x43, "D" => 0x44,
        "E" => 0x45, "F" => 0x46, "G" => 0x47, "H" => 0x48,
        "I" => 0x49, "J" => 0x4A, "K" => 0x4B, "L" => 0x4C,
        "M" => 0x4D, "N" => 0x4E, "O" => 0x4F, "P" => 0x50,
        "Q" => 0x51, "R" => 0x52, "S" => 0x53, "T" => 0x54,
        "U" => 0x55, "V" => 0x56, "W" => 0x57, "X" => 0x58,
        "Y" => 0x59, "Z" => 0x5A,
        "0" => 0x30, "1" => 0x31, "2" => 0x32, "3" => 0x33,
        "4" => 0x34, "5" => 0x35, "6" => 0x36, "7" => 0x37,
        "8" => 0x38, "9" => 0x39,
        "F1" => 0x70, "F2" => 0x71, "F3" => 0x72, "F4" => 0x73,
        "F5" => 0x74, "F6" => 0x75, "F7" => 0x76, "F8" => 0x77,
        "F9" => 0x78, "F10" => 0x79, "F11" => 0x7A, "F12" => 0x7B,
        "SPACE" => 0x20, "ENTER" => 0x0D, "TAB" => 0x09,
        "BACKSPACE" => 0x08, "DEL" => 0x2E, "DELETE" => 0x2E,
        "ESC" => 0x1B, "LEFT" => 0x25, "UP" => 0x26,
        "RIGHT" => 0x27, "DOWN" => 0x28, "HOME" => 0x24, "END" => 0x23,
        "PGUP" => 0x21, "PGDN" => 0x22, "INS" => 0x2D,
        _ => 0
    };
}
