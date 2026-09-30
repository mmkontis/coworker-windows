using System.Runtime.InteropServices.WindowsRuntime;
using Coworker.Controls;
using Coworker.Models;
using Coworker.Pages;
using Coworker.Services;
using Coworker.Services.VoiceCommands;
using Coworker.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Coworker.Helpers;

/// TEMPORARY visual harness (not committed): renders the Shortcuts UI to PNGs with RenderTargetBitmap.
internal static class ZzVoiceRender
{
    private static string _out = "";
    private static Window? _window;
    private static Frame? _frame;

    public static async void Run(string outDir)
    {
        _out = outDir;
        Directory.CreateDirectory(outDir);
        try
        {
            var settings = AppSettings.Instance;
            settings.UserEmail = "test@example.com";
            settings.AccessToken = "test-token";
            settings.IsConnected = true;
            ThemeService.Shared.Initialize();

            _window = new Window();
            _frame = new Frame();
            _window.Content = _frame;
            _window.Activate();
            _window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1100, 900));
            _frame.Navigate(typeof(VoiceCommandsPage));
            await Task.Delay(3500);

            foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
            {
                _frame.RequestedTheme = theme;
                _frame.Background = new SolidColorBrush(theme == ElementTheme.Dark ? Windows.UI.Color.FromArgb(255, 32, 32, 32) : Windows.UI.Color.FromArgb(255, 243, 243, 243));
                var t = theme.ToString().ToLowerInvariant();
                await Task.Delay(400);
                await Save(_frame, $"1-list-{t}.png");

                var page = (VoiceCommandsPage)_frame.Content;
                Invoke(page, "HeaderButton");
                await Task.Delay(600);
                await Save(_frame, $"2-form-new-{t}.png");
                {
                    var sp = (StackPanel)page.FindName("StepsPanel");
                    var ed = (FrameworkElement)sp.Children[0];
                    File.AppendAllText(Path.Combine(_out, "diag.txt"), $"{t}: steps panel {sp.ActualWidth}x{sp.ActualHeight} children={sp.Children.Count}; editor {ed.ActualWidth}x{ed.ActualHeight} opacity={ed.Opacity} vis={ed.Visibility}" + Environment.NewLine);
                }

                // pick an action in step 1 then show the flyout
                var editor = (ActionStepEditor)((StackPanel)page.FindName("StepsPanel")).Children[0];
                var picker = (ActionPicker)editor.FindName("Picker");
                var trigger = (Button)picker.FindName("TriggerButton");
                trigger.Flyout.ShowAt(trigger);
                await Task.Delay(800);
                await SaveFlyout((Flyout)trigger.Flyout, $"3-action-flyout-{t}.png", theme);
                await Task.Delay(300);

                // choose open_app via the step VM
                editor.Step.ActionType = "open_app";
                picker.SelectedId = "open_app";
                await Task.Delay(500);
                var appChooser = (AppPicker)editor.FindName("AppChooser");
                var appButton = (Button)appChooser.FindName("TriggerButton");
                appButton.Flyout.ShowAt(appButton);
                await Task.Delay(3500);
                await SaveFlyout((Flyout)appButton.Flyout, $"4-app-flyout-{t}.png", theme);
                await Task.Delay(300);

                ((TextBox)page.FindName("TriggerBox")).Text = "open notes|notes";
                Invoke(page, "AddStepPlaceholder");
                await Task.Delay(500);
                await Save(_frame, $"5-form-filled-{t}.png");

                Invoke(page, "HeaderButton");   // cancel
                await Task.Delay(500);
            }

            // edit an existing command
            _frame.RequestedTheme = ElementTheme.Light;
            {
                var page = (VoiceCommandsPage)_frame.Content;
                var repeater = (ItemsRepeater)page.FindName("RowsRepeater");
                var firstRow = repeater.TryGetElement(0);
                var edit = FindButton(firstRow!, "Edit call|phone");
                Invoke(edit);
                await Task.Delay(700);
                await Save(_frame, "6-form-edit.png");
            }

            // feedback windows
            var command = new VoiceCommand { Id = "x", TriggerPhrase = "search", IconName = "globe", IconColor = "#007AFF" };
            CommandExecutedWindow.ShowFor(command, IntPtr.Zero);
            await Task.Delay(700);
            var input = new CommandInputWindow(command, IntPtr.Zero);
            input.ShowAndFocus();
            await Task.Delay(900);
            await Save((FrameworkElement)input.Content, "7-input.png");
            input.Close();
            await Task.Delay(300);

            File.WriteAllText(Path.Combine(_out, "done.txt"), "ok");
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(_out, "error.txt"), ex.ToString());
        }
        Application.Current.Exit();
    }

    private static Button FindButton(DependencyObject root, string automationName)
    {
        Button? found = null;
        void Walk(DependencyObject node)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node) && found == null; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is Button b && Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b) == automationName) { found = b; return; }
                Walk(child);
            }
        }
        Walk(root);
        return found ?? throw new InvalidOperationException("button not found: " + automationName);
    }

    private static void Invoke(Page page, string name)
    {
        if (name == "AddStepPlaceholder")
        {
            var add = FindButton(page, "Add step");
            Invoke(add);
            return;
        }
        Invoke((Button)page.FindName(name));
    }

    private static void Invoke(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

    private static async Task SaveFlyout(Flyout flyout, string name, ElementTheme theme)
    {
        var content = (FrameworkElement)flyout.Content;
        {
            TextBlock? target = null;
            void Walk(DependencyObject node)
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node) && target == null; i++)
                {
                    var child = VisualTreeHelper.GetChild(node, i);
                    if (child is TextBlock tb && tb.Text.StartsWith("Launch a specific")) { target = tb; return; }
                    Walk(child);
                }
            }
            Walk(content);
            var chain = new System.Text.StringBuilder();
            DependencyObject? cur = target;
            while (cur != null && cur != content)
            {
                if (cur is FrameworkElement fe) chain.Append($"{fe.GetType().Name}({fe.ActualWidth:0}) < ");
                cur = VisualTreeHelper.GetParent(cur);
            }
            File.AppendAllText(Path.Combine(_out, "diag.txt"), "chain: " + chain + Environment.NewLine);
        }
        flyout.Hide();
        await Task.Delay(300);
        flyout.Content = null;
        var backdrop = theme == ElementTheme.Dark ? Windows.UI.Color.FromArgb(255, 44, 44, 44) : Windows.UI.Color.FromArgb(255, 249, 249, 249);
        var root = new Grid { Padding = new Thickness(16), RequestedTheme = theme, Background = new SolidColorBrush(theme == ElementTheme.Dark ? Windows.UI.Color.FromArgb(255, 32, 32, 32) : Windows.UI.Color.FromArgb(255, 243, 243, 243)) };
        root.Children.Add(new Border { Background = new SolidColorBrush(backdrop), CornerRadius = new CornerRadius(8), Child = content, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
        var w2 = new Window { Content = root };
        w2.Activate();
        w2.AppWindow.Resize(new Windows.Graphics.SizeInt32(420, 560));
        await Task.Delay(1200);
        {
            TextBlock? target = null;
            void Walk(DependencyObject node)
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node) && target == null; i++)
                {
                    var child = VisualTreeHelper.GetChild(node, i);
                    if (child is TextBlock tb && tb.Text.StartsWith("Launch a specific")) { target = tb; return; }
                    Walk(child);
                }
            }
            Walk(content);
            var chain = new System.Text.StringBuilder();
            DependencyObject? cur = target;
            while (cur != null && cur != content)
            {
                if (cur is FrameworkElement fe) chain.Append($"{fe.GetType().Name}({fe.ActualWidth:0}) < ");
                cur = VisualTreeHelper.GetParent(cur);
            }
            File.AppendAllText(Path.Combine(_out, "diag.txt"), $"after move (scale {root.XamlRoot.RasterizationScale}): " + chain + Environment.NewLine);
            File.AppendAllText(Path.Combine(_out, "diag.txt"), $"target text='{target?.Text}' trimming={target?.TextTrimming} maxlines={target?.MaxLines} wrapping={target?.TextWrapping} isTextTrimmed={target?.IsTextTrimmed}" + Environment.NewLine);
        }
        await Save(root, name);
        w2.Close();
    }

    private static async Task SavePopup(string name)
    {
        var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(_frame!.XamlRoot);
        FrameworkElement? best = null;
        foreach (var popup in popups)
        {
            if (popup.Child is FrameworkElement child)
            {
                File.AppendAllText(Path.Combine(_out, "diag.txt"), $"popup child {child.GetType().Name} {child.ActualWidth}x{child.ActualHeight}" + Environment.NewLine);
                if (best == null || child.ActualWidth * child.ActualHeight > best.ActualWidth * best.ActualHeight) best = child;
            }
        }
        if (best != null && best.ActualWidth > 0) await Save(best, name);
        else File.WriteAllText(Path.Combine(_out, name + ".missing.txt"), "no popup");
    }

    private static async Task Save(FrameworkElement element, string name)
    {
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(element);
        var pixels = await bitmap.GetPixelsAsync();
        File.AppendAllText(Path.Combine(_out, "diag.txt"), $"save {name}: {bitmap.PixelWidth}x{bitmap.PixelHeight} bytes={pixels.Length}" + Environment.NewLine);
        if (bitmap.PixelWidth == 0 || pixels.Length == 0) return;
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels.ToArray());
        await encoder.FlushAsync();
        stream.Seek(0);
        var bytes = new byte[stream.Size];
        await stream.ReadAsync(bytes.AsBuffer(), (uint)stream.Size, InputStreamOptions.None);
        await File.WriteAllBytesAsync(Path.Combine(_out, name), bytes);
    }
}
