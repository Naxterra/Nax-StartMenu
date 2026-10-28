using System.Diagnostics;
using NaxStartMenu.Core.Launch;

// Starts Nax-StartMenu.exe from this folder with a clean environment (see LaunchEnvironment), passes the arguments on,
// waits for it and returns its exit code, so the sign-in task and Setup see the menu's own result. The Windows folders
// come from Windows' known folders, which are machine settings, never from the inherited environment.
string menu = Path.Combine(AppContext.BaseDirectory, "Nax-StartMenu.exe");
var start = new ProcessStartInfo(menu) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
foreach (string argument in args) start.ArgumentList.Add(argument);
var folders = new SystemFolders(
    Environment.GetFolderPath(Environment.SpecialFolder.Windows),
    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
    Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
    Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86),
    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
    Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments))!);
bool helperMode = args.Any(argument => argument is "--register-task" or "--unregister-task" or "--remove-data");
LaunchEnvironment.Clean(start.Environment, folders, helperMode);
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
