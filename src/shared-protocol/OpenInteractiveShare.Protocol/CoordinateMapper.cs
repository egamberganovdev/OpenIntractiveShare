namespace OpenInteractiveShare.Protocol;

public readonly record struct DisplayRect(int Left, int Top, int Width, int Height)
{
    public bool IsValid => Width > 0 && Height > 0;
}

public static class CoordinateMapper
{
    /// <summary>
    /// Maps a normalized coordinate from the video surface (0..1, relative to the
    /// selected display) to a physical desktop pixel. Letterbox removal happens on
    /// the Android side before the value is sent.
    /// </summary>
    public static (int X, int Y) NormalizedToScreen(double normalizedX, double normalizedY, DisplayRect display)
    {
        if (!display.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(display), "Display bounds are invalid.");
        }

        if (!double.IsFinite(normalizedX) || !double.IsFinite(normalizedY))
        {
            throw new ArgumentOutOfRangeException(nameof(normalizedX), "Coordinates must be finite.");
        }

        double x = Math.Clamp(normalizedX, 0.0, 1.0);
        double y = Math.Clamp(normalizedY, 0.0, 1.0);
        int screenX = display.Left + (int)Math.Round(x * (display.Width - 1), MidpointRounding.AwayFromZero);
        int screenY = display.Top + (int)Math.Round(y * (display.Height - 1), MidpointRounding.AwayFromZero);
        return (screenX, screenY);
    }
}
