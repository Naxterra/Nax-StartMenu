using System.Security.AccessControl;
using System.Security.Principal;
using NaxStartMenu.Core.Apps;
using NaxStartMenu.Core.Layout;
using NaxStartMenu.Core.Native;

namespace NaxStartMenu.Services;

/// <summary>
/// Chooses the data folder before anything is written. An elevated process (the menu itself and the installer's helper
/// modes) uses a folder only administrators can change (see <see cref="SecureDataFolder"/>) and moves the layout there
/// once, from an earlier fallback folder or from the old place in %LOCALAPPDATA%. Until this has run, an elevated process
/// writes nothing, also no log.
/// </summary>
internal static class DataFolderSetup
{
    /// <summary>Why nothing can be saved; the menu shows it in its storage notice. Null when storage works.</summary>
    public static string? Problem { get; private set; }

    public static void Prepare()
    {
        if (!AppLauncher.IsElevated) return;
        string folder;
        string? earlierFolder;
        try
        {
            folder = SecureDataFolder.PrepareForCurrentUser(out earlierFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // The log cannot be written either, so the menu shows this in its storage notice.
            LayoutStore.DisableStorage();
            Problem = ex.Message;
            return;
        }
        LayoutStore.UseDataDirectory(folder, secured: true);
        // A data folder that others could change was moved aside just now. The user's layout in it is taken over first,
        // so it does not look lost, but only when the layout file belongs to the user or the administrators and nobody
        // else can write it: another user could otherwise create the folder in advance and plant tiles for this user.
        // Either way the menu says what happened.
        using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
        {
            SecurityIdentifier user = identity.User!;
            foreach (string aside in SecureDataFolder.MovedAsideLayouts(folder).Where(File.Exists))
            {
                if (MigrateLayout(folder, aside, Replace.Never, security => SecureDataFolder.IsOnlyWritableBy(security, user)) == TakeOver.TakenOver)
                {
                    Notice = Loc.FolderMovedAsideNotice;
                    break;
                }
                Notice = string.Format(Loc.FolderMovedAsideNotTakenNotice, aside);
            }
        }
        // Between the %ProgramData% folder and the fallback folder, the newer layout wins, so changes made in either are
        // never dropped or rolled back. A layout taken from the fallback is removed there, so an old copy cannot come
        // back the next time the fallback is used. The save keeps the replaced layout as layout.json.bak.
        if (earlierFolder is not null)
        {
            string earlier = Path.Combine(earlierFolder, "layout.json");
            bool fromFallback = earlierFolder.StartsWith(SecureDataFolder.FallbackRootPath, StringComparison.OrdinalIgnoreCase);
            if (MigrateLayout(folder, earlier, Replace.IfOlder) == TakeOver.TakenOver && fromFallback) RemoveTakenOverLayout(earlier);
        }
        TakeOverLocalLayout(folder);
    }

    /// <summary>
    /// Takes over the layout of builds before 0.1.1 from %LOCALAPPDATA% when there is no layout yet. A layout that is
    /// already there is never replaced by that old one: the menu may have been used for weeks since. The "taken over"
    /// marker keeps a later start from copying the old layout in again (when layout.json is missing, layout.json.bak is
    /// the newer copy to restore). When the take-over fails (the old file locked by a sync tool, for example), nothing is
    /// marked, so a later start without a layout tries again, and the menu says where the old file is.
    /// </summary>
    private static void TakeOverLocalLayout(string folder)
    {
        string marker = Path.Combine(folder, "layout.local-taken-over");
        if (File.Exists(marker)) return;
        string localLayout = Path.Combine(LayoutStore.LocalDataDirectory, "layout.json");
        TakeOver result = File.Exists(Path.Combine(folder, "layout.json.bak"))
            ? TakeOver.TargetKept
            : MigrateLayout(folder, localLayout, Replace.Never);
        if (result == TakeOver.Failed)
        {
            AddNotice(string.Format(Loc.OldLayoutNotTakenNotice, localLayout, s_lastTakeOverError));
            return;
        }
        try
        {
            File.WriteAllText(marker, "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("The take-over marker could not be written: " + ex.Message);
        }
    }

    private static void AddNotice(string text) => Notice = Notice is null ? text : Notice + Environment.NewLine + text;

    private static string? s_lastTakeOverError;

    private enum TakeOver { TakenOver, SourceMissing, Refused, TargetKept, Failed }

    private enum Replace { Never, IfOlder }

    /// <summary>Something the user should know about the data folder, for the menu's notice; null when nothing happened.</summary>
    public static string? Notice { get; private set; }

    private static void RemoveTakenOverLayout(string path)
    {
        try
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"The taken over layout {path} could not be removed: {ex.Message}");
        }
    }

    /// <summary>Copies the layout at <paramref name="source"/> into <paramref name="folder"/> and says how that went.</summary>
    /// <param name="replace">Whether an existing layout is replaced: never, or when it is older than the source.</param>
    /// <param name="accept">Optionally checks the owner and permissions of the opened source file.</param>
    private static TakeOver MigrateLayout(string folder, string source, Replace replace, Func<FileSecurity, bool>? accept = null)
    {
        string target = Path.Combine(folder, "layout.json");
        if (!File.Exists(source)) return TakeOver.SourceMissing;
        if (File.Exists(target) && !(replace == Replace.IfOlder && File.GetLastWriteTimeUtc(source) > File.GetLastWriteTimeUtc(target)))
            return TakeOver.TargetKept;
        try
        {
            // The old folder may be user-writable: read only through a verified handle, so a link swapped in at any
            // moment is refused, and keep only what parses as a layout.
            if (VerifiedFile.ReadAllText(source, accept) is not { } text || LayoutStore.Parse(text, out _) is not { } layout)
            {
                Log.Write($"The layout {source} was not taken over: it is a link, not a layout, or others could change it.");
                return TakeOver.Refused;
            }
            LayoutStore.Default.Save(layout);
            Log.Write($"Took over the layout from {source} into the protected data folder {folder}.");
            return TakeOver.TakenOver;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file locked by another program (IOException) or permissions that cannot be read (UnauthorizedAccessException,
            // which PrivilegeNotHeldException derives from). Anything else is a programming error and is not hidden here.
            Log.Write($"Taking over the layout from {source} failed: {ex.Message}");
            // The notice gives the reason in the menu's own language; Windows' message (in the system language, with the
            // path) stays in the log.
            s_lastTakeOverError = ex is UnauthorizedAccessException ? Loc.ReasonNoAccess
                : (ex.HResult & 0xFFFF) is 32 or 33 ? Loc.ReasonLocked // sharing or lock violation
                : (ex.HResult & 0xFFFF) is 112 or 39 ? Loc.ReasonDiskFull // disk full
                : Loc.ReasonOther;
            return TakeOver.Failed;
        }
    }
}
