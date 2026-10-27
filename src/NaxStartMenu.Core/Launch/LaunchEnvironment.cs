namespace NaxStartMenu.Core.Launch;

/// <summary>
/// The environment the elevated menu starts with. The sign-in task passes on the user's own environment variables, which
/// any normal-rights program can set in HKCU\Environment. Several of them make the .NET runtime load code before the
/// menu's first line runs (a profiler, startup hooks, another runtime through DOTNET_ROOT), and PATH can point at folders
/// the user can write. The native launcher therefore removes all runtime settings and gives the menu only the Windows
/// folders as PATH; the menu itself cannot do this, because by then the runtime has already read them.
/// </summary>
public static class LaunchEnvironment
{
    // DOTNET_ and COMPlus_ are the runtime's settings, CORECLR_ and COR_ its profiler settings (COR_ for .NET Framework),
    // COREHOST_ the host's tracing and probing, and __COMPAT_LAYER applies compatibility shims.
    private static readonly string[] s_removedPrefixes = ["DOTNET_", "COMPlus_", "CORECLR_", "COR_", "COREHOST_", "__COMPAT_LAYER"];

    public static bool IsRemoved(string name) =>
        s_removedPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>Removes the runtime settings from <paramref name="environment"/> and sets PATH to the Windows folders.</summary>
    public static void Clean(IDictionary<string, string?> environment, string windowsDirectory)
    {
        foreach (string name in environment.Keys.Where(name => IsRemoved(name) || name.Equals("Path", StringComparison.OrdinalIgnoreCase)).ToList())
            environment.Remove(name);
        string system = Path.Combine(windowsDirectory, "System32");
        environment["Path"] = string.Join(';', system, windowsDirectory, Path.Combine(system, "Wbem"), Path.Combine(system, "WindowsPowerShell", "v1.0"));
    }
}
