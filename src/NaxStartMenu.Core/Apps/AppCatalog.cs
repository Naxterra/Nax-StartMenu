using System.Runtime.InteropServices;
using NaxStartMenu.Core.Native;

namespace NaxStartMenu.Core.Apps;

/// <param name="Id">The AppsFolder parsing name: an AppUserModelID or a (known-folder) path. Start11 stores the same.</param>
/// <param name="Name">The localized display name, as the Windows "All apps" list shows it.</param>
public sealed record AppEntry(string Id, string Name, bool ShowInAppList = true)
{
    /// <summary>The Start Menu folder the app list shows this app in, or null for a top-level entry.</summary>
    public string? Folder { get; init; }
}

/// <summary>A 32-bit premultiplied BGRA image, top-down.</summary>
public sealed record IconPixels(int Width, int Height, byte[] Bgra);

/// <summary>
/// Reads desktop shortcuts and packaged applications from the shell's Applications folder. The folder also contains
/// documents and system utilities, so the app list filters those entries while existing pins can still resolve them.
/// Call from an STA thread.
/// </summary>
public static class AppCatalog
{
    private static readonly PropertyKey s_targetPath = new(new Guid("b9b4b3fc-2b51-4a42-b5d8-324146afcf25"), 2);

    public static List<AppEntry> Enumerate(bool includeHidden = false)
    {
        var result = new List<AppEntry>();
        var targets = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Marshal.ThrowExceptionForHR(ShellNative.SHGetKnownFolderItem(ShellNative.FolderIdAppsFolder, 0, IntPtr.Zero, ShellNative.IidShellItem, out IShellItem folder));
        try
        {
            Marshal.ThrowExceptionForHR(folder.BindToHandler(IntPtr.Zero, ShellNative.BindHandlerEnumItems, ShellNative.IidEnumShellItems, out IntPtr enumPointer));
            var enumerator = (IEnumShellItems)Marshal.GetObjectForIUnknown(enumPointer);
            Marshal.Release(enumPointer);
            try
            {
                var batch = new IShellItem[1];
                int status;
                // S_FALSE ends the list. An error must not pass for the end: a cut-off list would make pinned apps look
                // uninstalled, so it throws and the whole read is discarded.
                while ((status = enumerator.Next(1, batch, out uint fetched)) == 0 && fetched == 1)
                {
                    IShellItem item = batch[0];
                    try
                    {
                        string? id = GetName(item, ShellNative.SigdnParentRelativeParsing);
                        string? name = GetName(item, ShellNative.SigdnNormalDisplay);
                        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name)) continue;
                        string? target = GetTarget(item);
                        bool visible = AppVisibility.IsApplication(id, name, target);
                        if (visible && target is not null && Path.IsPathFullyQualified(target))
                            visible = File.Exists(Environment.ExpandEnvironmentVariables(target));
                        if (includeHidden || visible) result.Add(new AppEntry(id, name, visible));
                        if (visible) targets[id] = target;
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(item);
                    }
                }
                if (status < 0) Marshal.ThrowExceptionForHR(status);
            }
            finally
            {
                Marshal.ReleaseComObject(enumerator);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(folder);
        }
        return PlaceInFolders(result, targets);
    }

    private static List<AppEntry> PlaceInFolders(List<AppEntry> apps, Dictionary<string, string?> targets)
    {
        List<StartMenuShortcut> shortcuts;
        try
        {
            shortcuts = StartMenuFolders.Scan();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException)
        {
            return apps; // without the folders every app stays a top-level entry
        }
        Dictionary<string, string> folders = StartMenuFolders.Assign(
            apps.Where(app => app.ShowInAppList).Select(app => (app.Id, app.Name, targets.GetValueOrDefault(app.Id))).ToList(),
            shortcuts);
        return apps.Select(app => folders.TryGetValue(app.Id, out string? folder) ? app with { Folder = folder } : app).ToList();
    }

    /// <summary>The app's icon at <paramref name="pixelSize"/>, or null when the shell has none.</summary>
    public static IconPixels? GetIcon(string appId, int pixelSize)
    {
        if (ShellNative.SHCreateItemFromParsingName(AppsFolderPath(appId), IntPtr.Zero, ShellNative.IidShellItem, out IShellItem item) != 0) return null;
        IntPtr bitmap = IntPtr.Zero;
        try
        {
            var factory = (IShellItemImageFactory)item;
            if (factory.GetImage(new NativeSize(pixelSize, pixelSize), ShellNative.SiigbfIconOnly, out bitmap) != 0 || bitmap == IntPtr.Zero) return null;
            return ReadBitmap(bitmap);
        }
        catch (InvalidCastException)
        {
            return null;
        }
        finally
        {
            if (bitmap != IntPtr.Zero) ShellNative.DeleteObject(bitmap);
            Marshal.ReleaseComObject(item);
        }
    }

    internal static string AppsFolderPath(string appId) => Path.IsPathFullyQualified(appId) ? appId : @"shell:AppsFolder\" + appId;

    internal static string? GetTarget(IShellItem item)
    {
        try
        {
            return item is IShellItem2 properties && properties.GetString(s_targetPath, out IntPtr text) == 0 ? ShellNative.TakeString(text) : null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static string? GetName(IShellItem item, uint form)
    {
        return item.GetDisplayName(form, out IntPtr name) == 0 ? ShellNative.TakeString(name) : null;
    }

    private static IconPixels? ReadBitmap(IntPtr bitmap)
    {
        if (ShellNative.GetObject(bitmap, Marshal.SizeOf<ShellNative.GdiBitmap>(), out ShellNative.GdiBitmap info) == 0) return null;
        int width = info.Width, height = Math.Abs(info.Height);
        if (width <= 0 || height <= 0) return null;

        var header = new ShellNative.BitmapInfoHeader
        {
            Size = Marshal.SizeOf<ShellNative.BitmapInfoHeader>(),
            Width = width,
            Height = -height, // top-down
            Planes = 1,
            BitCount = 32,
        };
        byte[] pixels = new byte[width * height * 4];
        IntPtr dc = ShellNative.GetDC(IntPtr.Zero);
        try
        {
            if (ShellNative.GetDIBits(dc, bitmap, 0, (uint)height, pixels, ref header, 0) == 0) return null;
        }
        finally
        {
            ShellNative.ReleaseDC(IntPtr.Zero, dc);
        }

        // Icons without an alpha channel come back fully transparent; treat those as opaque.
        bool anyAlpha = false;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0) { anyAlpha = true; break; }
        }
        if (!anyAlpha)
        {
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        }
        return new IconPixels(width, height, pixels);
    }
}
