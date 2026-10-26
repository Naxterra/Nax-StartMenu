using NaxStartMenu.Core.Layout;

namespace NaxStartMenu.Services;

/// <summary>Small append-only log in %LOCALAPPDATA%\NaxStartMenu\log.txt, trimmed at 1 MB.</summary>
internal static class Log
{
    private static readonly Lock s_lock = new();
    // Follows the data folder, which the elevated menu switches to its protected folder at start.
    private static string s_path => Path.Combine(LayoutStore.DataDirectory, "log.txt");

    public static void Write(string message)
    {
        lock (s_lock)
        {
            // An elevated process writes only into its protected folder: nothing before that folder is set, and nothing
            // at all when there is none.
            if (LayoutStore.StorageDisabled || (Core.Apps.AppLauncher.IsElevated && !LayoutStore.DataDirectorySecured)) return;
            try
            {
                Directory.CreateDirectory(LayoutStore.DataDirectory);
                // The menu runs elevated in a folder the user can change: never write through a link to somewhere else.
                if (LayoutStore.IsRedirected(LayoutStore.DataDirectory) || LayoutStore.IsRedirected(s_path) || LayoutStore.IsRedirected(s_path + ".old")) return;
                var file = new FileInfo(s_path);
                if (file.Exists && file.Length > 1_000_000) File.Move(s_path, s_path + ".old", overwrite: true);
                File.AppendAllText(s_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
            catch (IOException)
            {
                // Logging must never break the menu.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
