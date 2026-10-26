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
        // A layout saved in the fallback folder while %ProgramData% could not be used is newer than the one in
        // %LOCALAPPDATA%, so it is taken first.
        if (earlierFolder is not null) MigrateLayout(folder, Path.Combine(earlierFolder, "layout.json"));
        MigrateLayout(folder, Path.Combine(LayoutStore.LocalDataDirectory, "layout.json"));
    }

    private static void MigrateLayout(string folder, string source)
    {
        string target = Path.Combine(folder, "layout.json");
        if (File.Exists(target) || !File.Exists(source)) return;
        try
        {
            // The old folder may be user-writable: read only through a verified handle, so a link swapped in at any
            // moment is refused, and keep only what parses as a layout.
            if (VerifiedFile.ReadAllText(source) is not { } text || LayoutStore.Parse(text, out _) is not { } layout)
            {
                Log.Write("The old layout was not moved: it is missing, a link, or not a layout.");
                return;
            }
            LayoutStore.Default.Save(layout);
            Log.Write($"Moved the layout from {source} to the protected data folder {folder}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("Moving the layout to the protected data folder failed: " + ex.Message);
        }
    }
}
