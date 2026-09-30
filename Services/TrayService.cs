using System.Runtime.InteropServices;
using Coworker.Helpers;
using Coworker.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Coworker.Services;

/// The notification-area icon and its menu. Click shows the main window plus a quick-settings menu
/// (language, model, bar position, quit).
public sealed class TrayService : IDisposable
{
    public static TrayService Shared { get; } = new();

    private const uint WM_APP_TRAYICON = 0x8001;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_RBUTTONUP = 0x0205;

    private const uint NIF_MESSAGE = 0x01;
    private const uint NIF_ICON = 0x02;
    private const uint NIF_TIP = 0x04;
    private const uint NIM_ADD = 0x00;
    private const uint NIM_DELETE = 0x02;

    // Model choices offered in the menu (Mac status menu stops).
    private static readonly (string Code, string Name)[] Models =
    {
        ("microsoft/mai-transcribe-2", "MAI-Transcribe 2"),
        ("groq-whisper-v3-turbo", "Whisper v3 Turbo"),
        ("gpt-transcribe", "GPT Transcribe"),
        ("nari-qwen3-asr-fast", "Qwen Fast"),
    };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

    private NOTIFYICONDATA _data;
    private bool _created;
    private Func<FrameworkElement?> _menuAnchor = () => null;

    private TrayService() { }

    /// <param name="menuAnchor">Element inside the main window the menu opens from.</param>
    public void Initialize(Func<FrameworkElement?> menuAnchor)
    {
        _menuAnchor = menuAnchor;

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "coworker.ico");
        if (!File.Exists(iconPath)) return;

        const uint IMAGE_ICON = 1, LR_LOADFROMFILE = 0x0010, LR_DEFAULTSIZE = 0x0040;
        var icon = LoadImage(IntPtr.Zero, iconPath, IMAGE_ICON, 32, 32, LR_LOADFROMFILE | LR_DEFAULTSIZE);
        if (icon == IntPtr.Zero) return;

        _data = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = WindowService.Shared.Hwnd,
            uID = 1,
            uFlags = NIF_ICON | NIF_TIP | NIF_MESSAGE,
            uCallbackMessage = WM_APP_TRAYICON,
            hIcon = icon,
            szTip = "Coworker",
        };
        _created = Shell_NotifyIcon(NIM_ADD, ref _data);

        WindowService.Shared.AddMessageHook(WM_APP_TRAYICON, OnTrayMessage);

        // Explorer restarted: its notification area is empty again.
        var taskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");
        WindowService.Shared.AddMessageHook(taskbarCreated, (IntPtr wParam, IntPtr lParam, out IntPtr result) =>
        {
            _created = Shell_NotifyIcon(NIM_ADD, ref _data);
            result = IntPtr.Zero;
            return true;
        });
    }

    public void Dispose()
    {
        if (!_created) return;
        Shell_NotifyIcon(NIM_DELETE, ref _data);
        _created = false;
    }

    private bool OnTrayMessage(IntPtr wParam, IntPtr lParam, out IntPtr result)
    {
        result = IntPtr.Zero;
        var message = (uint)(lParam.ToInt64() & 0xFFFF);
        if (message is WM_LBUTTONUP or WM_RBUTTONUP)
            UiThread.Post(ShowMenu);
        return true;
    }

    private void ShowMenu()
    {
        WindowService.Shared.Show();

        var anchor = _menuAnchor();
        if (anchor == null) return;

        var settings = AppSettings.Instance;
        var flyout = new MenuFlyout();

        var openItem = new MenuFlyoutItem { Text = "Open Coworker", Icon = new FontIcon { Glyph = "" } };
        openItem.Click += (_, _) => WindowService.Shared.Show();
        flyout.Items.Add(openItem);

        if (!SessionService.Shared.IsAuthenticated)
        {
            flyout.Items.Add(new MenuFlyoutSeparator());
            var signInItem = new MenuFlyoutItem { Text = "Sign In", Icon = new FontIcon { Glyph = "" } };
            signInItem.Click += (_, _) =>
            {
                WindowService.Shared.Show();
                _ = Windows.System.Launcher.LaunchUriAsync(new Uri(ApiConstants.CoworkerLoginUrl));
            };
            flyout.Items.Add(signInItem);
            flyout.Items.Add(new MenuFlyoutSeparator());
            flyout.Items.Add(CreateQuitItem());
            flyout.ShowAt(anchor, new FlyoutShowOptions());
            return;
        }

        flyout.Items.Add(new MenuFlyoutSeparator());

        var languageMenu = new MenuFlyoutSubItem { Text = "Language", Icon = new FontIcon { Glyph = "" } };
        foreach (var (code, name) in LanguageOption.Languages)
        {
            var item = new ToggleMenuFlyoutItem { Text = name, Tag = code, IsChecked = settings.SelectedLanguage == code };
            item.Click += (s, _) =>
            {
                settings.SelectedLanguage = (string)((ToggleMenuFlyoutItem)s!).Tag;
                settings.Save();
            };
            languageMenu.Items.Add(item);
        }
        flyout.Items.Add(languageMenu);

        var modelMenu = new MenuFlyoutSubItem { Text = "Model", Icon = new FontIcon { Glyph = "" } };
        foreach (var (code, name) in Models)
        {
            var item = new ToggleMenuFlyoutItem { Text = name, Tag = code, IsChecked = settings.SelectedModel == code };
            item.Click += (s, _) =>
            {
                settings.SelectedModel = (string)((ToggleMenuFlyoutItem)s!).Tag;
                settings.UserOverrodeSelectedModel = true;
                settings.Save();
            };
            modelMenu.Items.Add(item);
        }
        flyout.Items.Add(modelMenu);

        var positionMenu = new MenuFlyoutSubItem { Text = "Bar Position", Icon = new FontIcon { Glyph = "" } };
        foreach (var position in new[] { "Bottom", "Top", "Left", "Right" })
        {
            var item = new ToggleMenuFlyoutItem { Text = position, Tag = position, IsChecked = settings.BarPosition == position };
            item.Click += (s, _) =>
            {
                settings.BarPosition = (string)((ToggleMenuFlyoutItem)s!).Tag;
                settings.Save();
            };
            positionMenu.Items.Add(item);
        }
        flyout.Items.Add(positionMenu);

        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(CreateQuitItem());
        flyout.ShowAt(anchor, new FlyoutShowOptions());
    }

    private static MenuFlyoutItem CreateQuitItem()
    {
        var quit = new MenuFlyoutItem { Text = "Quit", Icon = new FontIcon { Glyph = "" } };
        quit.Click += (_, _) => App.Quit();
        return quit;
    }
}
