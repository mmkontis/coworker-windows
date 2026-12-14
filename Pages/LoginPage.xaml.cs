using Coworker.Helpers;
using Coworker.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace Coworker.Pages;

public sealed partial class LoginPage : UserControl
{
    private static readonly HttpClient Probe = new() { Timeout = TimeSpan.FromSeconds(2) };

    public LoginPage()
    {
        InitializeComponent();
        // The Mac copy also promises "AI chat", which the Windows app does not have.
        BodyText.Text = "Connect your account to unlock transcription\nand cloud sync.";
        ElementShadow.Attach(ButtonShadow, 10, Color.FromArgb(0x26, 0, 0, 0), 12, 3);
    }

    private void ResetEmail()
    {
        MailCode.Password = "";
        MailAddress.IsReadOnly = false;
        MailCode.Visibility = ChangeAddress.Visibility = Visibility.Collapsed;
        EmailStatus.Text = "";
        EmailAction.Content = "Continue with email";
    }

    private void OnChangeAddress(object sender, RoutedEventArgs e)
    {
        ResetEmail();
        MailAddress.Focus(FocusState.Programmatic);
    }

    private async void OnEmail(object sender, RoutedEventArgs e)
    {
        string address = MailAddress.Text.Trim();
        if (!global::System.Net.Mail.MailAddress.TryCreate(address, out var parsed) || parsed.Address != address)
        {
            EmailStatus.Text = "Enter your email address.";
            return;
        }
        bool verify = MailCode.Visibility == Visibility.Visible;
        if (verify && (MailCode.Password.Length != 6 || !MailCode.Password.All(char.IsAsciiDigit)))
        {
            EmailStatus.Text = "Enter the six digits of your code.";
            return;
        }
        EmailAction.IsEnabled = ChangeAddress.IsEnabled = GoogleSignInButton.IsEnabled = false;
        MailAddress.IsReadOnly = true;
        EmailStatus.Text = verify ? "Signing in…" : "Requesting your code…";
        try
        {
            if (!verify)
            {
                await ApiService.Shared.RequestEmailCodeAsync(address);
                MailCode.Visibility = ChangeAddress.Visibility = Visibility.Visible;
                EmailStatus.Text = "Enter your six-digit sign-in code.";
                EmailAction.Content = "Sign in";
                MailCode.Focus(FocusState.Programmatic);
            }
            else
            {
                await SessionService.Shared.SignInWithEmailAsync(address, MailCode.Password);
                MailAddress.Text = "";
                ResetEmail();
            }
        }
        catch (ApiException ex)
        {
            MailCode.Password = "";
            MailAddress.IsReadOnly = verify;
            EmailStatus.Text = ex.StatusCode switch
            {
                429 => "Too many attempts. Please wait before trying again.",
                400 or 401 when verify => "Check the code or request a new one.",
                _ => "Couldn’t sign in. Check your connection and try again."
            };
        }
        finally { EmailAction.IsEnabled = ChangeAddress.IsEnabled = GoogleSignInButton.IsEnabled = true; }
    }

    // No source parameter: the web app then redirects to coworker-auth://callback, back into this app.
    private async void OnGoogleSignIn(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchUriAsync(await ResolveLoginUrlAsync());

    private void OnLearnMore(object sender, RoutedEventArgs e) =>
        _ = Windows.System.Launcher.LaunchUriAsync(new Uri(ApiConstants.CoworkerLearnMoreUrl));

    // Mac resolveLoginURL: a local dev server that is not running falls back to production. The sign-in page
    // opens through the API host's links/login, which answers 302 to where the page lives now.
    private static async Task<Uri> ResolveLoginUrlAsync()
    {
        var login = new Uri(ApiConstants.CoworkerLoginUrl);
        if (login.Host != "localhost") return login;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, login);
            using var response = await Probe.SendAsync(request);
            var status = (int)response.StatusCode;
            if (status is >= 200 and < 400 or 405) return login;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            DebugLog.Write($"Local login unavailable, using production ({ex.Message})");
        }
        return new Uri(ApiConstants.ProductionLoginUrl);
    }
}
