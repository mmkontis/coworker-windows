using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Coworker.Helpers;
using Coworker.Models;
using Coworker.Services;
using Coworker.Views;

namespace Coworker;

/// The shell: sidebar (built from the tab registry), content frame, sign-in overlay. Window chrome,
/// tray, recording and navigation live in their own services.
public sealed partial class MainWindow : Window
{
    private readonly Dictionary<AppTab, Button> _navButtons = new();
    private GlobalHotkeyService? _hotkeys;

    public MainWindow()
    {
        InitializeComponent();
        Title = "Coworker";

        ThemeService.Shared.Attach((FrameworkElement)Content);

        var windows = WindowService.Shared;
        windows.Initialize(this, TitleBarDragRegion);
        TrayService.Shared.Initialize(() => NavItemsPanel);

        NavigationService.Shared.Attach(ContentFrame);
        NavigationService.Shared.Navigated += _ => UpdateSidebarSelection();
        BuildSidebar();

        SessionService.Shared.SessionChanged += OnSessionChanged;
        UpdateAuthState();
        UpdateShortcutsLabel();

        if (SessionService.Shared.IsAuthenticated)
        {
            NavigationService.Shared.Navigate(AppTab.Home);
            RefreshSharedState();
        }

        ClipboardService.Shared.StartMonitoring();
        SetupGlobalHotkeys();
        UpdateService.Shared.StartPeriodicChecks();
        SessionService.Shared.Start();
        RealtimeService.Shared.Start();
    }

    /// Kept for pages that navigate through the window; prefer <see cref="NavigationService"/>.
    public void NavigateTo(AppTab tab) => NavigationService.Shared.Navigate(tab);

    private void SetupGlobalHotkeys()
    {
        _hotkeys = new GlobalHotkeyService(WindowService.Shared.Hwnd, DispatcherQueue);
        WindowService.Shared.AddMessageHook(NativeMethods.WM_HOTKEY, (IntPtr wParam, IntPtr lParam, out IntPtr result) =>
        {
            _hotkeys.HandleHotkeyMessage((int)wParam);
            result = IntPtr.Zero;
            return true;
        });

        var recording = RecordingController.Shared;
        recording.Attach(_hotkeys);
        recording.MicrophoneError += ShowMicrophoneError;
        recording.Transcribed += OnTranscribed;

        _hotkeys.ClipboardHotkeyPressed += () =>
        {
            WindowService.Shared.Show();
            NavigationService.Shared.Navigate(AppTab.History);
        };
    }

    private async void OnTranscribed(RecordingMode mode, string text)
    {
        if (mode != RecordingMode.Chat) return;

        await Task.Delay(500);
        WindowService.Shared.Show();
        NavigationService.Shared.Navigate(AppTab.Chat);
    }

    private async void ShowMicrophoneError(string message)
    {
        var dialog = new ContentDialog
        {
            Title = "Microphone Not Found",
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 400,
            },
            CloseButtonText = "OK",
            XamlRoot = Content.XamlRoot,
        };

        try { await dialog.ShowAsync(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Another dialog is already open.
        }
    }

    // MARK: - Sidebar

    private void BuildSidebar()
    {
        foreach (var info in AppTabs.All.Where(t => t.ShowInSidebar))
        {
            var icon = new FontIcon
            {
                Glyph = info.Glyph,
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            Grid.SetColumn(icon, 0);

            var label = new TextBlock
            {
                Text = info.NavTitle,
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.Medium,
                Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(label, 1);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(icon);
            grid.Children.Add(label);

            var button = new Button
            {
                Tag = info.Tab,
                Content = grid,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(16, 10, 16, 10),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(10),
            };
            AutomationProperties.SetName(button, info.NavTitle);
            button.Click += OnNavClick;

            NavItemsPanel.Children.Add(button);
            _navButtons[info.Tab] = button;
        }

        UpdateSidebarSelection();
    }

    private void UpdateSidebarSelection()
    {
        var highlighted = AppTabs.HighlightFor(NavigationService.Shared.CurrentTab);

        foreach (var (tab, button) in _navButtons)
        {
            var isSelected = tab == highlighted;
            button.Background = isSelected
                ? new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF))
                : new SolidColorBrush(Colors.Transparent);

            var foreground = isSelected
                ? new SolidColorBrush(Colors.White)
                : new SolidColorBrush(Color.FromArgb(0xA6, 0xFF, 0xFF, 0xFF));

            if (button.Content is not Grid grid) continue;

            foreach (var child in grid.Children)
            {
                if (child is FontIcon icon) icon.Foreground = foreground;
                if (child is TextBlock text) text.Foreground = foreground;
            }

            var indicator = grid.Children.OfType<Border>().FirstOrDefault();
            if (isSelected && indicator == null)
            {
                var capsule = new Border
                {
                    Width = 3,
                    Height = 16,
                    CornerRadius = new CornerRadius(1.5),
                    Background = new SolidColorBrush(Colors.White),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(capsule, 2);
                grid.Children.Add(capsule);
            }
            else if (!isSelected && indicator != null)
            {
                grid.Children.Remove(indicator);
            }
        }
    }

    private void OnNavClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: AppTab tab }) NavigationService.Shared.Navigate(tab);
    }

    private void SetSidebarEnabled(bool enabled)
    {
        foreach (var button in _navButtons.Values)
        {
            button.IsEnabled = enabled;
            button.Opacity = enabled ? 1.0 : 0.4;
        }
        ShortcutsCardButton.IsEnabled = enabled;
        ShortcutsCardButton.Opacity = enabled ? 1.0 : 0.4;
    }

    // MARK: - Session

    private void OnSessionChanged(SessionChange change)
    {
        UpdateAuthState();
        if (change == SessionChange.SignedIn)
        {
            NavigationService.Shared.Navigate(AppTab.Home);
            RefreshSharedState();
        }
    }

    private static void RefreshSharedState()
    {
        _ = AppState.Shared.RefreshStatsAsync();
        _ = AppState.Shared.RefreshDictionaryAsync();
    }

    private void UpdateAuthState()
    {
        var session = SessionService.Shared;
        var email = session.UserEmail;

        if (session.IsAuthenticated)
        {
            LoginPage.Visibility = Visibility.Collapsed;
            ContentFrame.Visibility = Visibility.Visible;
            SetSidebarEnabled(true);
        }
        else
        {
            LoginPage.Visibility = Visibility.Visible;
            ContentFrame.Visibility = Visibility.Collapsed;
            SetSidebarEnabled(false);
        }

        if (!string.IsNullOrEmpty(email))
        {
            UserEmailText.Text = email;
            UserInitial.Text = email[..1].ToUpper();
            UserPlanText.Text = "Pro Plan";
        }
        else
        {
            UserEmailText.Text = "Connect Account";
            UserInitial.Text = "?";
            UserPlanText.Text = "";
        }
    }

    private void OnUserMenuClick(object sender, RoutedEventArgs e)
    {
        var flyout = new MenuFlyout();

        if (SessionService.Shared.IsAuthenticated)
        {
            flyout.Items.Add(new MenuFlyoutItem { Text = SessionService.Shared.UserEmail ?? "", IsEnabled = false });
            flyout.Items.Add(new MenuFlyoutSeparator());

            var profile = new MenuFlyoutItem { Text = "Edit Profile", Icon = new FontIcon { Glyph = "" } };
            profile.Click += (_, _) => LaunchUrl(ApiConstants.CoworkerDashboardUrl);
            flyout.Items.Add(profile);

            var billing = new MenuFlyoutItem { Text = "Billing", Icon = new FontIcon { Glyph = "" } };
            billing.Click += (_, _) => LaunchUrl(ApiConstants.CoworkerBillingUrl);
            flyout.Items.Add(billing);

            flyout.Items.Add(new MenuFlyoutSeparator());

            var logout = new MenuFlyoutItem
            {
                Text = "Log Out",
                Icon = new FontIcon { Glyph = "" },
                Foreground = new SolidColorBrush(Colors.Red),
            };
            logout.Click += (_, _) => _ = SessionService.Shared.SignOutAsync();
            flyout.Items.Add(logout);
        }
        else
        {
            var connect = new MenuFlyoutItem { Text = "Connect Account", Icon = new FontIcon { Glyph = "" } };
            connect.Click += (_, _) => LaunchUrl(ApiConstants.CoworkerLoginUrl);
            flyout.Items.Add(connect);
        }

        flyout.ShowAt(UserButton, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions());
    }

    // MARK: - Shortcuts card

    private void UpdateShortcutsLabel()
    {
        var settings = AppSettings.Instance;
        ShortcutsLabel.Text = $"Dictation {settings.DictationShortcut} · Chat {settings.ChatShortcut}";
    }

    private void OnShortcutsCardClick(object sender, RoutedEventArgs e) =>
        ShortcutsFlyout.Show(ShortcutsCardButton, UpdateShortcutsLabel);

    private static void LaunchUrl(string url) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(url));
}
