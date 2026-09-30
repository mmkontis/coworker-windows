using SkiaSharp;

namespace Coworker.Bar;

internal enum BarMode
{
    /// The resting pill.
    Idle,

    /// Listening: a pulsing dot and a live level meter.
    Recording,

    /// Recording done: a spinning dot and a flat meter.
    Transcribing,
}

/// Everything that changes from frame to frame.
/// <param name="Level">Input level 0..1 as it drives the dot (already eased).</param>
/// <param name="BarHeights">The 15 meter bars, 2 to 27 dip high.</param>
/// <param name="SpinnerDegrees">Rotation of the spinner arc while transcribing.</param>
internal readonly record struct BarFrame(BarMode Mode, double Level, IReadOnlyList<double> BarHeights, double SpinnerDegrees);

/// <summary>
/// Draws the floating bar (Mac: IdleRecordingView, ActiveRecordingView and TranscribingView in
/// RecordingViews.swift) into a transparent canvas the size of the bar's window, in device-independent
/// units scaled by the display's DPI. Sizes, radii, opacities, spacing and shadows are the Mac's. The Mac's
/// blurred ultraThinMaterial has no equivalent behind a transparent window, so the pill is a translucent
/// dark fill (dark always: the white meter needs the contrast).
/// </summary>
internal static class BarRenderer
{
    /// The window is much larger than the pill so the shadow has room; only the pill area reacts to the mouse.
    public const float WindowWidth = 300;
    public const float WindowHeight = 84;

    private const float RecordingWidth = 100.5f;     // 12 + 10 + 2 + 4 + 2 + (15 x 2.5 + 14 x 1.5) + 12
    private const float VerticalPadding = 8;
    private const float DotSize = 10;
    private const int BarCount = 15;

    private static readonly SKColor Blue = new(0x0A, 0x84, 0xFF);                 // systemBlue, dark appearance
    private static readonly SKColor Material = new(0x2B, 0x2B, 0x2D, 0x99);        // ultraThinMaterial stand-in
    private static readonly SKColor White = SKColors.White;

    /// The area that starts a drag: the idle pill and its shadow ring, or the bar's full width while it is active.
    public static SKRect InteractiveRect(BarMode mode)
    {
        var (width, height) = mode == BarMode.Idle ? (120f, 44f) : (WindowWidth, MathF.Min(WindowHeight, 56));
        return SKRect.Create((WindowWidth - width) / 2, (WindowHeight - height) / 2, width, height);
    }

    public static void Draw(SKCanvas canvas, float scale, BarFrame frame)
    {
        canvas.Clear(SKColors.Transparent);
        canvas.Save();
        canvas.Scale(scale);

        // Barely visible, but not transparent: Windows sends mouse input only to pixels that are drawn.
        using (var hit = new SKPaint { Color = new SKColor(0, 0, 0, 1) })
            canvas.DrawRect(InteractiveRect(frame.Mode), hit);

        if (frame.Mode == BarMode.Idle) DrawIdle(canvas);
        else DrawActive(canvas, frame);

        canvas.Restore();
    }

    private static void DrawIdle(SKCanvas canvas)
    {
        var pill = CenteredRect(60, 8);
        DrawShadow(canvas, pill, 10, Blue.WithAlpha(Alpha(0.15)), blurRadius: 6, offsetY: 3);

        using var tint = Fill(White.WithAlpha(Alpha(0.05)));
        using var material = Fill(Material);
        using var stroke = Stroke(White.WithAlpha(Alpha(0.15)), 0.5f);
        var radius = MathF.Min(10, pill.Height / 2);
        canvas.DrawRoundRect(pill, radius, radius, tint);
        canvas.DrawRoundRect(pill, radius, radius, material);
        canvas.DrawRoundRect(pill, radius, radius, stroke);
    }

    private static void DrawActive(SKCanvas canvas, BarFrame frame)
    {
        var recording = frame.Mode == BarMode.Recording;
        var heights = frame.BarHeights;

        // The pill is as tall as its content: the dot, or the tallest meter bar, plus the padding.
        var contentHeight = MathF.Max(DotSize, recording ? (float)heights.Max() : 2);
        var pill = CenteredRect(RecordingWidth, contentHeight + VerticalPadding * 2);
        var radius = MathF.Min(15, pill.Height / 2);

        DrawShadow(canvas, pill, 15, Blue.WithAlpha(Alpha(0.25)), blurRadius: 8, offsetY: 3);
        using (var tint = Fill(Blue.WithAlpha(Alpha(0.15)))) canvas.DrawRoundRect(pill, radius, radius, tint);
        using (var material = Fill(Material)) canvas.DrawRoundRect(pill, radius, radius, material);
        using (var stroke = Stroke(Blue.WithAlpha(Alpha(0.3)), 1)) canvas.DrawRoundRect(pill, radius, radius, stroke);

        var centerY = pill.MidY;
        var dotCenter = new SKPoint(pill.Left + 12 + DotSize / 2, centerY);
        if (recording) DrawRecordingDot(canvas, dotCenter, frame.Level);
        else DrawSpinnerDot(canvas, dotCenter, frame.SpinnerDegrees);

        // Dot, 2 + 4 + 2 of spacing, then 15 bars 2.5 wide with 1.5 between.
        var barsLeft = pill.Left + 12 + DotSize + 2 + 4 + 2;
        using var barPaint = Fill(White.WithAlpha(Alpha(0.9)));
        for (var i = 0; i < BarCount; i++)
        {
            var height = recording ? (float)heights[i] : 2f;
            var x = barsLeft + i * 4f;
            canvas.DrawRoundRect(new SKRect(x, centerY - height / 2, x + 2.5f, centerY + height / 2), 1, 1, barPaint);
        }
    }

    // Opacity 0.8 + 0.2 x level, size 1 + 0.3 x level.
    private static void DrawRecordingDot(SKCanvas canvas, SKPoint center, double level)
    {
        using var paint = Fill(Blue.WithAlpha(Alpha(0.8 + level * 0.2)));
        canvas.Save();
        canvas.Translate(center);
        canvas.Scale((float)(1 + level * 0.3));
        canvas.DrawCircle(0, 0, DotSize / 2, paint);
        canvas.Restore();
    }

    // Opacity 0.9 with a three-quarter arc turning inside it, clipped to the dot.
    private static void DrawSpinnerDot(SKCanvas canvas, SKPoint center, double degrees)
    {
        using var dot = Fill(Blue.WithAlpha(Alpha(0.9)));
        canvas.DrawCircle(center, DotSize / 2, dot);

        canvas.Save();
        using (var clip = new SKPath())
        {
            clip.AddCircle(center.X, center.Y, DotSize / 2);
            canvas.ClipPath(clip, antialias: true);
        }
        canvas.Translate(center);
        canvas.RotateDegrees((float)degrees);
        using var arc = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.5f,
            StrokeCap = SKStrokeCap.Round,
            Color = White.WithAlpha(Alpha(0.9)),
        };
        canvas.DrawArc(new SKRect(-DotSize / 2, -DotSize / 2, DotSize / 2, DotSize / 2), 0, 270, false, arc);
        canvas.Restore();
    }

    // SwiftUI's shadow radius is twice the Gaussian sigma.
    private static void DrawShadow(SKCanvas canvas, SKRect pill, float cornerRadius, SKColor color, float blurRadius, float offsetY)
    {
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Color = color,
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blurRadius / 2),
        };
        var shadow = pill;
        shadow.Offset(0, offsetY);
        var radius = MathF.Min(cornerRadius, pill.Height / 2);
        canvas.DrawRoundRect(shadow, radius, radius, paint);
    }

    private static SKRect CenteredRect(float width, float height) =>
        SKRect.Create((WindowWidth - width) / 2, (WindowHeight - height) / 2, width, height);

    private static SKPaint Fill(SKColor color) => new() { IsAntialias = true, Style = SKPaintStyle.Fill, Color = color };

    private static SKPaint Stroke(SKColor color, float width) =>
        new() { IsAntialias = true, Style = SKPaintStyle.Stroke, Color = color, StrokeWidth = width };

    private static byte Alpha(double opacity) => (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
}
