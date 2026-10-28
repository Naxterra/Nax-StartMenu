using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace NaxStartMenu.Core.Native;

/// <summary>
/// Reads a file from a folder a normal-rights program can change, as an elevated process, without being redirected:
/// the file is opened without following a link at its end, and the opened handle must be a plain file with a single
/// name whose final path is exactly the expected one. A junction swapped into the folder path, a symbolic link or a
/// hard link to another file is therefore refused instead of read.
/// </summary>
public static class VerifiedFile
{
    private const uint GenericRead = 0x80000000;
    private const uint ReadControl = 0x00020000;
    private const uint FileShareRead = 0x1;
    private const uint OpenExisting = 3;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint FileAttributeReparsePoint = 0x400;
    private const uint FileAttributeDirectory = 0x10;

    /// <summary>The file's text, or null when the file is missing or is not exactly what <paramref name="path"/> names.</summary>
    /// <param name="accept">
    /// Optionally checks the owner and permissions of the opened file itself, so the file that is checked is the one
    /// that is read; null means no such check.
    /// </param>
    public static string? ReadAllText(string path, Func<FileSecurity, bool>? accept = null)
    {
        string expected = Path.GetFullPath(path);
        using SafeFileHandle handle = CreateFile(expected, GenericRead | ReadControl, FileShareRead, IntPtr.Zero, OpenExisting, FileFlagOpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        if (!GetFileInformationByHandle(handle, out ByHandleFileInformation info)) return null;
        if ((info.Attributes & (FileAttributeReparsePoint | FileAttributeDirectory)) != 0 || info.NumberOfLinks != 1) return null;
        if (!string.Equals(FinalPath(handle), expected, StringComparison.OrdinalIgnoreCase)) return null;
        using var stream = new FileStream(handle, FileAccess.Read);
        if (accept is not null && !accept(stream.GetAccessControl())) return null;
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string? FinalPath(SafeFileHandle handle)
    {
        var buffer = new StringBuilder(1024);
        uint length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        if (length == 0 || length >= buffer.Capacity) return null;
        string path = buffer.ToString();
        return path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + path[8..]
            : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..]
            : path;
    }

    // FILETIME is two 32-bit halves, so the native structure has no padding before the 64-bit times.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ByHandleFileInformation
    {
        public uint Attributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleFileInformation information);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, uint length, uint flags);
}
