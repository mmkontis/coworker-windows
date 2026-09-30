using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Coworker.Helpers;

namespace Coworker.Pages;

public sealed partial class LoginPage : UserControl
{
    public LoginPage()
    {
        InitializeComponent();
    }

    private void OnGoogleSignIn(object sender, RoutedEventArgs e)
    {
        // No source param = web app redirects to coworker-auth://callback (deep link back to this app)
        _ = Windows.System.Launcher.LaunchUriAsync(
            new Uri(ApiConstants.CoworkerLoginUrl));
    }

    private void OnLearnMore(object sender, RoutedEventArgs e)
    {
        _ = Windows.System.Launcher.LaunchUriAsync(
            new Uri(ApiConstants.CoworkerLearnMoreUrl));
    }
}
