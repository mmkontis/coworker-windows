using CommunityToolkit.Mvvm.Messaging;
using Coworker.Helpers;
using Coworker.Models;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace Coworker.Services;

/// Switches the main content frame between the pages listed in <see cref="AppTabs"/>.
public sealed class NavigationService
{
    public static NavigationService Shared { get; } = new();

    private Frame? _frame;

    public AppTab CurrentTab { get; private set; } = AppTab.Home;

    /// Raised after the frame navigated (UI thread).
    public event Action<AppTab>? Navigated;

    private NavigationService()
    {
        // Mac: the OpenSettingsTab notification shows the window and switches to Settings.
        WeakReferenceMessenger.Default.Register<OpenSettingsMessage>(this, (_, _) => UiThread.Post(() =>
        {
            WindowService.Shared.Show();
            Navigate(AppTab.Settings);
        }));
    }

    public void Attach(Frame frame) => _frame = frame;

    public void Navigate(AppTab tab)
    {
        if (_frame == null) return;

        CurrentTab = tab;
        _frame.Navigate(AppTabs.Get(tab).PageType, null, new SuppressNavigationTransitionInfo());
        Navigated?.Invoke(tab);
    }
}
