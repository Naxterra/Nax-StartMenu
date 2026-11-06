namespace NaxStartMenu.Core.Layout;

/// <summary>Fits the menu's client content and its measured frame into a monitor's available space.</summary>
public static class MenuWindowSizing
{
    public static (int Width, int Height) FitClientArea(double widthDip, double heightDip, double scale,
        int frameWidth, int frameHeight, int availableWidth, int availableHeight)
    {
        int width = (int)Math.Ceiling(widthDip * scale) + Math.Max(0, frameWidth);
        int height = (int)Math.Ceiling(heightDip * scale) + Math.Max(0, frameHeight);
        return (Math.Clamp(width, 1, Math.Max(1, availableWidth)), Math.Clamp(height, 1, Math.Max(1, availableHeight)));
    }
}
