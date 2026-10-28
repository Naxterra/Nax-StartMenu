using System.Diagnostics;
using System.Runtime.InteropServices;
using NaxStartMenu.Core.Native;

namespace NaxStartMenu.Core.Apps;

/// <summary>
/// Starts apps the way Explorer does: ShellExecuteEx on the AppsFolder item's ID list. When this process is elevated,
/// normal launches go through Explorer instead, so apps never inherit administrator rights by accident.
/// </summary>
public static class AppLauncher
{
    private const int SwShowNormal = 1;

    public static bool IsElevated => Environment.IsPrivilegedProcess;

    /// <summary>Launches on a fresh STA thread so the menu never waits for a slow shell handler.</summary>
    public static void LaunchAsync(string appId, bool asAdministrator, Action<Exception>? onError = null)
    {
        RunOnSta(() => Launch(appId, asAdministrator), onError);
    }

    private static void RunOnSta(Action work, Action<Exception>? onError)
    {
        var thread = new Thread(() =>
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                onError?.Invoke(ex);
            }
        })
        { IsBackground = true, Name = "Nax-StartMenu launch" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public static void Launch(string appId, bool asAdministrator)
    {
        // From the elevated menu every launch goes through Explorer. A normal launch then runs with normal rights, and
        // "run as administrator" shows the usual UAC prompt instead of silently passing on the menu's own rights.
        if (IsElevated)
        {
            UnelevatedLauncher.ShellExecute(AppCatalog.AppsFolderPath(appId), verb: asAdministrator ? "runas" : null);
            return;
        }
        Marshal.ThrowExceptionForHR(ShellNative.SHCreateItemFromParsingName(AppCatalog.AppsFolderPath(appId), IntPtr.Zero, ShellNative.IidShellItem, out IShellItem item));
        IntPtr idList = IntPtr.Zero;
        try
        {
            Marshal.ThrowExceptionForHR(ShellNative.SHGetIDListFromObject(item, out idList));
            var info = new ShellNative.ShellExecuteInfo
            {
                Size = Marshal.SizeOf<ShellNative.ShellExecuteInfo>(),
                Mask = ShellNative.SeeMaskInvokeIdList | ShellNative.SeeMaskNoAsync,
                IdList = idList,
                Verb = asAdministrator ? "runas" : null,
                Show = SwShowNormal,
            };
            if (!ShellNative.ShellExecuteEx(ref info))
            {
                int error = Marshal.GetLastWin32Error();
                // 1223 = the user cancelled the UAC prompt.
                if (error != 1223) throw new System.ComponentModel.Win32Exception(error);
            }
        }
        finally
        {
            if (idList != IntPtr.Zero) ShellNative.CoTaskMemFree(idList);
            Marshal.ReleaseComObject(item);
        }
    }

    /// <summary>The executable behind a desktop app id, or null for packaged apps and unknown ids.</summary>
    public static string? TryGetFilePath(string appId) => ResolvePath(appId) is { } path && File.Exists(path) ? path : null;

    /// <summary>
    /// True for a pin whose absence from the Applications folder does not show that an app was uninstalled, so it must
    /// never be removed for that reason: links and shell items ("https:", "ms-settings:", "shell:", "steam:", "::{CLSID}"),
    /// files and folders, and program files that cannot be judged right now (on a network share, a network or removable
    /// drive, or a drive that is not connected) or that still exist. Only app ids and a missing program file on a local
    /// fixed drive count as possibly uninstalled.
    /// </summary>
    /// <remarks>
    /// UNC paths and network or removable drives are recognized without reading the disk. A local path can still lead to
    /// a share through a junction or a redirected folder, and then the existence check waits for that server, so callers
    /// run this off the UI thread.
    /// </remarks>
    public static bool IsOtherPin(string appId)
    {
        if (appId.StartsWith("::", StringComparison.Ordinal)) return true;
        int colon = appId.IndexOf(':');
        if (colon > 1 && appId.IndexOf('\\') is var slash && (slash < 0 || slash > colon)) return true; // a URI scheme, not "C:\"
        if (!appId.Contains('\\') && !appId.Contains('/')) return false; // an app id
        if (ResolvePath(appId) is not { } path || path.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        if (!string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(path)!);
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady) return true;
        }
        catch (ArgumentException)
        {
            return true;
        }
        return File.Exists(path); // the program is still there, so nothing was uninstalled
    }

    /// <summary>The full path an id stands for ("{known folder GUID}\rest" or a plain path), or null.</summary>
    private static string? ResolvePath(string appId)
    {
        string path = appId;
        if (appId.StartsWith('{'))
        {
            int end = appId.IndexOf('}');
            if (end < 0 || !Guid.TryParse(appId[..(end + 1)], out Guid folderId)) return null;
            // KF_FLAG_DONT_VERIFY: only the path is wanted; checking that the folder exists could wait for a server when
            // the known folder is redirected to a share.
            if (ShellNative.SHGetKnownFolderPath(folderId, KnownFolderDontVerify, IntPtr.Zero, out IntPtr native) != 0) return null;
            string? folder = ShellNative.TakeString(native);
            if (folder is null) return null;
            path = folder + appId[(end + 1)..];
        }
        path = Environment.ExpandEnvironmentVariables(path);
        return Path.IsPathFullyQualified(path) ? path : null;
    }

    private const uint KnownFolderDontVerify = 0x4000;

    // The files "run as administrator" and "open file location" are offered for: programs, scripts and consoles.
    private static readonly HashSet<string> s_runnableExtensions = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".com", ".bat", ".cmd", ".msc" };

    /// <summary>
    /// True for the id of a desktop program, script or console (a path to such a file), judged from the id alone. It
    /// touches no disk, so the UI thread can ask it for a menu even when the path lies on a server that does not answer.
    /// The file may be gone; the commands then do nothing (open file location) or Windows reports it (run as admin).
    /// </summary>
    public static bool IsDesktopAppId(string appId) =>
        ResolvePath(appId) is { } path && s_runnableExtensions.Contains(Path.GetExtension(path));

    public static bool CanRunAsAdministrator(string appId) => IsDesktopAppId(appId);

    /// <summary>Shows the program file in Explorer; the file is looked up on a background thread.</summary>
    public static void OpenFileLocation(string appId, Action<Exception>? onError = null)
    {
        RunOnSta(() =>
        {
            string? path = TryGetFilePath(appId);
            if (path is null) return;
            if (IsElevated) UnelevatedLauncher.ShellExecute("explorer.exe", $"/select,\"{path}\"");
            else Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }, onError);
    }

    /// <summary>Opens a shell target such as "shell:Downloads" or "ms-settings:", unelevated.</summary>
    public static void OpenShellTarget(string target, string? arguments = null, Action<Exception>? onError = null)
    {
        RunOnSta(() =>
        {
            if (IsElevated) UnelevatedLauncher.ShellExecute(target, arguments);
            else Process.Start(new ProcessStartInfo(target, arguments ?? "") { UseShellExecute = true });
        }, onError);
    }
}
