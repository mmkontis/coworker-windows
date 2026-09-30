using Coworker.Helpers;
using Coworker.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using Windows.UI;

namespace Coworker.Views;

/// The small pill shown while dictating: a pulsing dot and a live mic-level meter while recording,
/// a spinner and flat meter while the audio is transcribed. Placed at the edge chosen by
/// AppSettings.BarPosition. Never takes focus.
public sealed class RecordingBarWindow : FloatingWindow
{
    private const int WidthDip = 140;
    private const int HeightDip = 36;
    private const int MarginDip = 12;
    private const int BarCount = 15;

    private static readonly Color Panel = Color.FromArgb(0xE8, 0x0C, 0x14, 0x2B);
    private static readonly Color Blue = Color.FromArgb(0xFF, 0x3B, 0x82, 0xF6);
    private static readonly Color BarColor = Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF);

    private readonly IntPtr _focusedWindow;
    private readonly double[] _barHeights = new double[BarCount];
    private DispatcherTimer? _timer;
    private Ellipse? _dot;
    private Border[]? _bars;

    /// Current input level, 0 to 1. Written from the audio thread; read by the animation tick.
    public float MicLevel { get; set; }

    /// <param name="focusedWindow">The window the user is dictating into; the bar goes on its monitor.</param>
    public RecordingBarWindow(IntPtr focusedWindow)
        : base(new FloatingWindowOptions { CornerRadius = 17 })
    {
        _focusedWindow = focusedWindow;
        Array.Fill(_barHeights, 2.0);
    }

    public void ShowRecording()
    {
        var pill = CreatePill();
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _dot = new Ellipse { Width = 10, Height = 10, Fill = new SolidColorBrush(Blue) };
        content.Children.Add(_dot);
        _bars = CreateBars(content);
        pill.Child = content;

        var root = new Grid { Background = new SolidColorBrush(Panel) };
        root.Children.Add(pill);
        // Start fully visible so the pill never shows its bare backing if the entrance animation
        // fails to run; the animation still fades/scales in from its own From values.
        root.Opacity = 1;
        root.RenderTransform = new ScaleTransform { ScaleX = 1.0, ScaleY = 1.0 };
        root.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        Content = root;

        Position();
        Present();

        if (root.IsLoaded) AnimateEntrance(root);
        else root.Loaded += (_, _) => AnimateEntrance(root);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    /// Swaps the meter for a spinner while the recording is being transcribed.
    public void ShowTranscribing()
    {
        StopTimer();

        var spinner = new Grid { Width = 18, Height = 18 };
        spinner.Children.Add(new ProgressRing
        {
            Width = 18,
            Height = 18,
            IsActive = true,
            Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
        });
        spinner.Children.Add(new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = new SolidColorBrush(Color.FromArgb(0xE6, 0x3B, 0x82, 0xF6)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        content.Children.Add(spinner);
        CreateBars(content);

        var pill = CreatePill();
        pill.Child = content;
        var root = new Grid { Background = new SolidColorBrush(Panel) };
        root.Children.Add(pill);
        Content = root;
    }

    /// Stops the animation and closes the window.
    public void Dismiss()
    {
        StopTimer();
        Close();
    }

    private void StopTimer()
    {
        _timer?.Stop();
        _timer = null;
    }

    private static Border CreatePill() => new()
    {
        CornerRadius = new CornerRadius(17),
        Padding = new Thickness(10, 6, 12, 6),
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        Background = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 1),
            GradientStops =
            {
                new GradientStop { Color = Color.FromArgb(0x2E, 0x3B, 0x82, 0xF6), Offset = 0 },
                new GradientStop { Color = Color.FromArgb(0x14, 0x3B, 0x82, 0xF6), Offset = 1 },
            },
        },
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x4D, 0x3B, 0x82, 0xF6)),
        BorderThickness = new Thickness(1),
    };

    private static Border[] CreateBars(StackPanel content)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 1.5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var bars = new Border[BarCount];
        for (var i = 0; i < BarCount; i++)
        {
            bars[i] = new Border
            {
                Width = 2.5,
                Height = 2,
                CornerRadius = new CornerRadius(1),
                Background = new SolidColorBrush(BarColor),
            };
            panel.Children.Add(bars[i]);
        }
        content.Children.Add(panel);
        return bars;
    }

    private void Position()
    {
        var display = _focusedWindow != IntPtr.Zero ? DisplayInfo.FromWindow(_focusedWindow) : DisplayInfo.Primary;
        var scale = display.Scale;
        var work = display.WorkArea;
        var width = (int)Math.Round(WidthDip * scale);
        var height = (int)Math.Round(HeightDip * scale);
        var margin = (int)Math.Round(MarginDip * scale);

        var (x, y) = AppSettings.Instance.BarPosition switch
        {
            "Top" => (work.X + (work.Width - width) / 2, work.Y + margin),
            "Left" => (work.X + margin, work.Y + (work.Height - height) / 2),
            "Right" => (work.X + work.Width - width - margin, work.Y + (work.Height - height) / 2),
            _ => (work.X + (work.Width - width) / 2, work.Y + work.Height - height - margin),
        };
        Place(new RectInt32(x, y, width, height), scale);
    }

    private void Tick()
    {
        if (_bars == null || _dot == null) return;
        try
        {
            var random = Random.Shared;
            var level = Math.Clamp(MicLevel, 0, 1);
            const double baseHeight = 2, maxHeight = 18, damping = 0.6;

            for (var i = 0; i < BarCount; i++)
            {
                var sensitivity = 1.0 - Math.Abs(i - 7) / 10.0;
                var variation = 0.7 + random.NextDouble() * 0.6;
                var target = baseHeight + level * sensitivity * variation * (maxHeight - baseHeight);
                _barHeights[i] += (target - _barHeights[i]) * damping;
                // Capped at maxHeight so tall bars stay inside the pill (36 minus 6+6 padding)
                // instead of being clipped by the rounded ends.
                _bars[i].Height = Math.Max(baseHeight, Math.Min(maxHeight, _barHeights[i]));
            }

            // Pulse only the dot's opacity: scaling its size pushed the bars sideways on loud frames.
            _dot.Opacity = 0.8 + level * 0.2;
        }
        catch
        {
            StopTimer();
        }
    }

    private static void AnimateEntrance(Grid root)
    {
        try
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var opacity = new DoubleAnimation { From = 0, To = 1, Duration = TimeSpan.FromMilliseconds(150), EasingFunction = ease };
            var scaleX = new DoubleAnimation { From = 0.8, To = 1.0, Duration = TimeSpan.FromMilliseconds(200), EasingFunction = ease };
            var scaleY = new DoubleAnimation { From = 0.8, To = 1.0, Duration = TimeSpan.FromMilliseconds(200), EasingFunction = ease };

            Storyboard.SetTarget(opacity, root);
            Storyboard.SetTargetProperty(opacity, "Opacity");
            Storyboard.SetTarget(scaleX, root.RenderTransform);
            Storyboard.SetTargetProperty(scaleX, "ScaleX");
            Storyboard.SetTarget(scaleY, root.RenderTransform);
            Storyboard.SetTargetProperty(scaleY, "ScaleY");

            var storyboard = new Storyboard();
            storyboard.Children.Add(opacity);
            storyboard.Children.Add(scaleX);
            storyboard.Children.Add(scaleY);
            storyboard.Begin();
        }
        catch
        {
            // Cosmetic only; the pill is already fully visible.
        }
    }
}
