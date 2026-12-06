using System.Windows.Forms;
using OpenInteractiveShare.Pc.Localization;
using OpenInteractiveShare.Protocol;

namespace OpenInteractiveShare.Pc.Services;

public sealed record DisplayInfo(int Index, string DeviceName, DisplayRect Bounds, bool Primary)
{
    public string Label => Strings.Format(
        "DisplayLabelFormat",
        Index + 1,
        Bounds.Width,
        Bounds.Height,
        Primary ? Strings.Get("DisplayLabelPrimarySuffix") : string.Empty);

    public override string ToString() => Label;
}

public static class DisplayEnumerator
{
    public static IReadOnlyList<DisplayInfo> GetDisplays()
    {
        return Screen.AllScreens
            .Select((screen, index) => new DisplayInfo(
                index,
                screen.DeviceName,
                new DisplayRect(screen.Bounds.X, screen.Bounds.Y, screen.Bounds.Width, screen.Bounds.Height),
                screen.Primary))
            .OrderByDescending(display => display.Primary)
            .ToList();
    }
}
