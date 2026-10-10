using NaxStartMenu.Core.Layout;

namespace NaxStartMenu.Services;

/// <summary>Small append-only log in %LOCALAPPDATA%\NaxStartMenu\log.txt, trimmed at 1 MB.</summary>
internal static class Log
{
    private static readonly Lock s_lock = new();
    private static readonly string s_path = Path.Combine(LayoutStore.DataDirectory, "log.txt");

    public static void Write(string message)
    {
        lock (s_lock)
        {
            try
            {
                Directory.CreateDirectory(LayoutStore.DataDirectory);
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
