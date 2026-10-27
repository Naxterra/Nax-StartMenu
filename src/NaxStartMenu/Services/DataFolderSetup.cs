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
        // so it does not look lost, and the menu says what happened.
        foreach (string aside in SecureDataFolder.MovedAsideLayouts(folder))
        {
            if (MigrateLayout(folder, aside, replaceOlder: false))
            {
                Notice = Loc.FolderMovedAsideNotice;
                break;
            }
        }
        // Between the %ProgramData% folder and the fallback folder, the newer layout wins, so changes made in either are
        // never dropped or rolled back. A layout taken from the fallback is removed there, so an old copy cannot come
        // back the next time the fallback is used. The save keeps the replaced layout as layout.json.bak.
        if (earlierFolder is not null)
        {
            string earlier = Path.Combine(earlierFolder, "layout.json");
            bool fromFallback = earlierFolder.StartsWith(SecureDataFolder.FallbackRootPath, StringComparison.OrdinalIgnoreCase);
            if (MigrateLayout(folder, earlier, replaceOlder: true) && fromFallback) RemoveTakenOverLayout(earlier);
        }
        // The layout of builds before 0.1.1 is taken over once. The marker keeps a later start from copying that old
        // layout in again when layout.json is missing (then layout.json.bak, if any, is the newer copy to restore).
        string marker = Path.Combine(folder, "layout.local-taken-over");
        if (!File.Exists(marker) && !File.Exists(Path.Combine(folder, "layout.json.bak")))
            MigrateLayout(folder, Path.Combine(LayoutStore.LocalDataDirectory, "layout.json"), replaceOlder: false);
        try
        {
            if (!File.Exists(marker)) File.WriteAllText(marker, "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("The take-over marker could not be written: " + ex.Message);
        }
    }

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

    /// <summary>Copies the layout at <paramref name="source"/> into <paramref name="folder"/>; true when it did.</summary>
    /// <param name="replaceOlder">Also replaces an existing layout that is older than the source.</param>
    private static bool MigrateLayout(string folder, string source, bool replaceOlder)
    {
        string target = Path.Combine(folder, "layout.json");
        if (!File.Exists(source)) return false;
        if (File.Exists(target) && !(replaceOlder && File.GetLastWriteTimeUtc(source) > File.GetLastWriteTimeUtc(target))) return false;
        try
        {
            // The old folder may be user-writable: read only through a verified handle, so a link swapped in at any
            // moment is refused, and keep only what parses as a layout.
            if (VerifiedFile.ReadAllText(source) is not { } text || LayoutStore.Parse(text, out _) is not { } layout)
            {
                Log.Write($"The layout {source} was not taken over: it is missing, a link, or not a layout.");
                return false;
            }
            LayoutStore.Default.Save(layout);
            Log.Write($"Took over the layout from {source} into the protected data folder {folder}.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Taking over the layout from {source} failed: {ex.Message}");
            return false;
        }
    }
}
