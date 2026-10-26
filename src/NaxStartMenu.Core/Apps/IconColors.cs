namespace NaxStartMenu.Core.Apps;

/// <summary>An opaque color picked from an icon, for tinting its tile.</summary>
public readonly record struct TileColor(byte R, byte G, byte B);

/// <summary>Finds the color an icon is known by (Spotify green, Firefox orange), so its tile can carry it.</summary>
public static class IconColors
{
    private const int HueBuckets = 24;

    /// <summary>
    /// The icon's strongest hue, evened out to a medium lightness so every tile has the same weight; null for icons
    /// that are mostly gray, white or black, which keep the neutral tile.
    /// </summary>
    public static TileColor? Dominant(IconPixels icon)
    {
        var weight = new double[HueBuckets];
        var sumR = new double[HueBuckets];
        var sumG = new double[HueBuckets];
        var sumB = new double[HueBuckets];
        double visible = 0;
        byte[] p = icon.Bgra;
        for (int i = 0; i + 3 < p.Length; i += 4)
        {
            int a = p[i + 3];
            if (a < 128) continue;
            // The pixels are premultiplied; undo that to judge the real color.
            double b = p[i] * 255.0 / a, g = p[i + 1] * 255.0 / a, r = p[i + 2] * 255.0 / a;
            visible++;
            (double hue, double saturation, double value) = ToHsv(r, g, b);
            if (saturation < 0.25 || value < 0.2) continue;
            int bucket = (int)(hue / 360.0 * HueBuckets) % HueBuckets;
            double w = saturation * value;
            weight[bucket] += w;
            sumR[bucket] += r * w;
            sumG[bucket] += g * w;
            sumB[bucket] += b * w;
        }
        if (visible == 0) return null;

        // Neighbouring buckets count together, so a hue split across a bucket edge still wins.
        int best = -1;
        double bestWeight = 0;
        for (int k = 0; k < HueBuckets; k++)
        {
            double w = weight[k] + 0.5 * (weight[(k + HueBuckets - 1) % HueBuckets] + weight[(k + 1) % HueBuckets]);
            if (w > bestWeight)
            {
                bestWeight = w;
                best = k;
            }
        }
        // Too little color: a gray or monochrome icon.
        if (best < 0 || weight[best] / visible < 0.08) return null;

        (double h, double s, _) = ToHsl(sumR[best] / weight[best], sumG[best] / weight[best], sumB[best] / weight[best]);
        return FromHsl(h, Math.Clamp(s, 0.45, 0.85), 0.5);
    }

    private static (double Hue, double Saturation, double Value) ToHsv(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), delta = max - min;
        double hue = delta == 0 ? 0 : max == r ? 60 * ((g - b) / delta % 6) : max == g ? 60 * ((b - r) / delta + 2) : 60 * ((r - g) / delta + 4);
        if (hue < 0) hue += 360;
        return (hue, max == 0 ? 0 : delta / max, max / 255.0);
    }

    private static (double Hue, double Saturation, double Lightness) ToHsl(double r, double g, double b)
    {
        r /= 255; g /= 255; b /= 255;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), delta = max - min;
        double lightness = (max + min) / 2;
        if (delta == 0) return (0, 0, lightness);
        double saturation = delta / (1 - Math.Abs(2 * lightness - 1));
        double hue = max == r ? 60 * ((g - b) / delta % 6) : max == g ? 60 * ((b - r) / delta + 2) : 60 * ((r - g) / delta + 4);
        if (hue < 0) hue += 360;
        return (hue, saturation, lightness);
    }

    private static TileColor FromHsl(double hue, double saturation, double lightness)
    {
        double c = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        double x = c * (1 - Math.Abs(hue / 60 % 2 - 1));
        double m = lightness - c / 2;
        (double r, double g, double b) = hue switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return new TileColor(ToByte(r + m), ToByte(g + m), ToByte(b + m));

        static byte ToByte(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
    }
}
