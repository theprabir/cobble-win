using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace Cobble.Services;

/// <summary>Places windows inside the usable desktop area, so the taskbar never covers the composer.</summary>
public static class WindowPlacement
{
    public static void Center(AppWindow window, int width, int height)
    {
        var area = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Primary).WorkArea;
        window.Move(new PointInt32(
            area.X + Math.Max(0, (area.Width - width) / 2),
            area.Y + Math.Max(0, (area.Height - height) / 2)));
    }
}
