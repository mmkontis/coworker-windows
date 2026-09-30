using Coworker.Helpers;
using Coworker.Models;
using Windows.Graphics;

namespace Coworker.Views;

/// Where the voice-command feedback windows sit: at the edge chosen by AppSettings.BarPosition on the
/// monitor of the window being dictated into, i.e. exactly where the recording bar was.
internal static class CommandBarPlacement
{
    private const int MarginDip = 12;

    public static (RectInt32 Bounds, double Scale) Compute(IntPtr focusedWindow, int widthDip, int heightDip)
    {
        var display = focusedWindow != IntPtr.Zero ? DisplayInfo.FromWindow(focusedWindow) : DisplayInfo.Primary;
        var scale = display.Scale;
        var work = display.WorkArea;
        var width = (int)Math.Round(widthDip * scale);
        var height = (int)Math.Round(heightDip * scale);
        var margin = (int)Math.Round(MarginDip * scale);

        var (x, y) = AppSettings.Instance.BarPosition switch
        {
            "Top" => (work.X + (work.Width - width) / 2, work.Y + margin),
            "Left" => (work.X + margin, work.Y + (work.Height - height) / 2),
            "Right" => (work.X + work.Width - width - margin, work.Y + (work.Height - height) / 2),
            _ => (work.X + (work.Width - width) / 2, work.Y + work.Height - height - margin),
        };
        return (new RectInt32(x, y, width, height), scale);
    }
}
