using System.Diagnostics;
using NaxStartMenu.Core.Launch;

// Starts Nax-StartMenu.exe from this folder with a clean environment (see LaunchEnvironment), passes the arguments on,
// waits for it and returns its exit code, so the sign-in task and Setup see the menu's own result.
string menu = Path.Combine(AppContext.BaseDirectory, "Nax-StartMenu.exe");
var start = new ProcessStartInfo(menu) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
foreach (string argument in args) start.ArgumentList.Add(argument);
LaunchEnvironment.Clean(start.Environment, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
try
{
    using Process process = Process.Start(start)!;
    process.WaitForExit();
    return process.ExitCode;
}
catch (System.ComponentModel.Win32Exception ex)
{
    return ex.NativeErrorCode == 0 ? 1 : ex.NativeErrorCode;
}
