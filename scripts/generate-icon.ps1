[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$iconPath = Join-Path $root "src\NaxStartMenu\Assets\AppIcon.ico"
$previewPath = Join-Path $root "src\NaxStartMenu\Assets\AppIcon-preview.png"

Add-Type -AssemblyName System.Drawing.Common
$gdiAssembly = [AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -eq "System.Private.Windows.GdiPlus" } | Select-Object -First 1
$windowsCoreAssembly = [AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -eq "System.Private.Windows.Core" } | Select-Object -First 1
$collectionsAssembly = [AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -eq "System.Collections" } | Select-Object -First 1
$runtimeAssembly = [AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -eq "System.Runtime" } | Select-Object -First 1
$drawingReferences = @([object].Assembly.Location, [System.Drawing.Bitmap].Assembly.Location, [System.Drawing.RectangleF].Assembly.Location, $gdiAssembly.Location, $windowsCoreAssembly.Location, $collectionsAssembly.Location, $runtimeAssembly.Location)
Add-Type -ReferencedAssemblies $drawingReferences -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public static class NaxStartMenuIconGenerator
{
    private static GraphicsPath Rounded(RectangleF rectangle, float radius)
    {
        float diameter = radius * 2f;
        var path = new GraphicsPath();
        path.AddArc(rectangle.Left, rectangle.Top, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Top, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.Left, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    // A rounded plate with a 2x2 grid of tiles; the top-left tile is brighter, like a pinned group.
    private static Bitmap Render(int size)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float scale = size / 256f;

            RectangleF outer = new RectangleF(8f * scale, 8f * scale, 240f * scale, 240f * scale);
            using (GraphicsPath outerPath = Rounded(outer, 48f * scale))
            using (var gradient = new LinearGradientBrush(outer, Color.FromArgb(255, 14, 70, 140), Color.FromArgb(255, 48, 170, 220), 45f))
            using (var border = new Pen(Color.FromArgb(220, 190, 230, 255), Math.Max(1f, 4f * scale)))
            {
                graphics.FillPath(gradient, outerPath);
                graphics.DrawPath(border, outerPath);
            }

            float tile = 76f * scale, gap = 14f * scale, start = (256f * scale - (2 * tile + gap)) / 2f;
            Color[] colors =
            {
                Color.FromArgb(255, 255, 255, 255),
                Color.FromArgb(215, 255, 255, 255),
                Color.FromArgb(215, 255, 255, 255),
                Color.FromArgb(150, 255, 255, 255),
            };
            for (int i = 0; i < 4; i++)
            {
                var rect = new RectangleF(start + (i % 2) * (tile + gap), start + (i / 2) * (tile + gap), tile, tile);
                using (GraphicsPath path = Rounded(rect, Math.Max(1f, 12f * scale)))
                using (var brush = new SolidBrush(colors[i]))
                {
                    graphics.FillPath(brush, path);
                }
            }
        }
        return bitmap;
    }

    public static void Generate(string iconPath, string previewPath)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var images = new byte[sizes.Length][];
        for (int index = 0; index < sizes.Length; index++)
        {
            using (Bitmap bitmap = Render(sizes[index]))
            using (var stream = new MemoryStream())
            {
                bitmap.Save(stream, ImageFormat.Png);
                images[index] = stream.ToArray();
            }
        }

        using (var file = new FileStream(iconPath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new BinaryWriter(file))
        {
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)sizes.Length);
            int offset = 6 + (16 * sizes.Length);
            for (int index = 0; index < sizes.Length; index++)
            {
                int size = sizes[index];
                writer.Write((byte)(size == 256 ? 0 : size));
                writer.Write((byte)(size == 256 ? 0 : size));
                writer.Write((byte)0);
                writer.Write((byte)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write((uint)images[index].Length);
                writer.Write((uint)offset);
                offset += images[index].Length;
            }
            foreach (byte[] image in images) writer.Write(image);
        }

        using (Bitmap preview = Render(256)) preview.Save(previewPath, ImageFormat.Png);
    }
}
'@

[System.IO.Directory]::CreateDirectory((Split-Path -Parent $iconPath)) | Out-Null
[NaxStartMenuIconGenerator]::Generate($iconPath, $previewPath)
Write-Host "Generated application icon: $iconPath"
