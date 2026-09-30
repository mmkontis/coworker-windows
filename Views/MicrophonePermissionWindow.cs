using Coworker.Helpers;
using Coworker.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;

namespace Coworker.Views;

/// <summary>
/// "Microphone Permission Required": what to do when Windows blocks the microphone for this app
/// (Mac: MicrophonePermissionView, 420x320). Its own always-on-top window, so it shows even while the
/// app lives in the tray.
/// </summary>
public sealed class MicrophonePermissionWindow : FloatingWindow
{
    private const double WidthDip = 420;
    private const double HeightDip = 320;

    private static MicrophonePermissionWindow? _open;

    private MicrophonePermissionWindow() : base(new FloatingWindowOptions { NoActivate = false, Acrylic = true })
    {
        Title = "Microphone Permission Required";
        Content = BuildContent();
        Closed += (_, _) => _open = null;

        var display = DisplayInfo.FromCursor();
        var scale = display.Scale;
        var width = (int)Math.Round(WidthDip * scale);
        var height = (int)Math.Round(HeightDip * scale);
        var work = display.WorkArea;
        Place(new RectInt32(work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height), scale);
    }

    /// Shows the window, or brings the open one forward.
    public static void ShowPrompt()
    {
        if (_open != null)
        {
            _open.Activate();
            return;
        }

        _open = new MicrophonePermissionWindow();
        _open.Present();
    }

    private UIElement BuildContent()
    {
        var secondary = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];

        var icon = new Image
        {
            Width = 44,
            Height = 44,
            Source = new BitmapImage(new Uri("ms-appx:///Assets/coworker-icon.png")),
        };
        var iconFrame = new Border { CornerRadius = new CornerRadius(10), Child = icon, VerticalAlignment = VerticalAlignment.Top };

        var heading = new StackPanel { Spacing = 4 };
        heading.Children.Add(new TextBlock
        {
            Text = "Microphone Permission Required",
            FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        heading.Children.Add(new TextBlock
        {
            Text = "Coworker needs microphone access to transcribe audio.",
            FontSize = 13,
            Foreground = secondary,
            TextWrapping = TextWrapping.Wrap,
        });

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        header.Children.Add(iconFrame);
        header.Children.Add(new Border { Child = heading, Width = 320 });

        var steps = new StackPanel { Spacing = 4 };
        foreach (var step in new[]
        {
            "1. Click \"Open Settings\" below.",
            "2. Navigate to Privacy & security → Microphone.",
            "3. Turn on Microphone access and Let desktop apps access your microphone.",
            "4. Find Coworker in the list and turn it on.",
        })
        {
            steps.Children.Add(new TextBlock { Text = step, FontSize = 12, Foreground = secondary, TextWrapping = TextWrapping.Wrap });
        }

        var instructions = new StackPanel { Spacing = 8 };
        instructions.Children.Add(new TextBlock
        {
            Text = "To enable microphone access:",
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        instructions.Children.Add(steps);

        var note = new TextBlock
        {
            Text = "Note: You may need to restart Coworker after granting permission.",
            FontSize = 11,
            Foreground = secondary,
            TextWrapping = TextWrapping.Wrap,
        };

        var ok = new Button { Content = "OK", MinWidth = 72 };
        AutomationProperties.SetName(ok, "OK");
        ok.Click += (_, _) => Close();

        var openSettings = new Button
        {
            Content = "Open Settings",
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
        };
        AutomationProperties.SetName(openSettings, "Open Settings");
        openSettings.Click += (_, _) =>
        {
            MicrophonePermission.OpenSettings();
            Close();
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(openSettings);

        var content = new Grid { Padding = new Thickness(24), RowSpacing = 20 };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.Children.Add(header);
        Grid.SetRow(instructions, 1);
        content.Children.Add(instructions);
        Grid.SetRow(note, 2);
        content.Children.Add(note);
        Grid.SetRow(buttons, 3);
        content.Children.Add(buttons);

        AutomationProperties.SetName(content, "Microphone Permission Required");
        return content;
    }
}
