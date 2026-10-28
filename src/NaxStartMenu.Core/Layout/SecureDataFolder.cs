using System.Security.AccessControl;
using System.Security.Principal;

namespace NaxStartMenu.Core.Layout;

/// <summary>
/// The data folder of the elevated menu: %ProgramData%\NaxStartMenu\&lt;user SID&gt;, owned by Administrators, with a
/// protected permission list (SYSTEM and Administrators full control, the user read only).
/// </summary>
/// <remarks>
/// The elevated menu must not write in a folder that a normal-rights program can change: such a program could swap the
/// folder for a junction between a check and the write and so make the elevated process write anywhere. In a folder that
/// only administrators can write, delete or rename, there is nothing to swap. A folder at the expected place that does
/// not meet this (for example one created in advance by another program, or a link) is moved aside, never used.
/// </remarks>
public static class SecureDataFolder
{
    private const FileSystemRights WriteRights = FileSystemRights.WriteData | FileSystemRights.AppendData |
        FileSystemRights.WriteExtendedAttributes | FileSystemRights.WriteAttributes | FileSystemRights.Delete |
        FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    private const int GenericWriteBits = 0x40000000 | 0x10000000;

    public static string RootPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NaxStartMenu");

    /// <summary>
    /// The fallback root inside the installed program folder. Normal users cannot create anything in Program Files, so
    /// unlike %ProgramData% nobody can occupy this name in advance. Uninstalling always removes it with the program.
    /// </summary>
    public static string FallbackRootPath { get; } = Path.Combine(AppContext.BaseDirectory, "UserData");

    private static string ProgramFolder => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);

    private static readonly List<(string Original, string Aside)> s_movedAside = [];

    /// <summary>
    /// The places of the user's layout in folders this process moved aside as untrusted: the per-user folder itself, or
    /// the per-user folder inside a moved root. Their content may have been changed by others, so read it only through
    /// a verified handle and parse it as a layout.
    /// </summary>
    public static IEnumerable<string> MovedAsideLayouts(string userFolder)
    {
        string user = Path.GetFileName(userFolder);
        foreach ((string original, string aside) in s_movedAside)
        {
            if (string.Equals(original, userFolder, StringComparison.OrdinalIgnoreCase)) yield return Path.Combine(aside, "layout.json");
            else if (string.Equals(Path.Combine(original, user), userFolder, StringComparison.OrdinalIgnoreCase)) yield return Path.Combine(aside, user, "layout.json");
        }
    }

    /// <summary>
    /// Creates or checks the folder for the current user and returns its path. Needs administrator rights. Uses
    /// %ProgramData%\NaxStartMenu whenever it can be secured, and the fallback in the program folder only when it cannot
    /// (for example because another user created it first and keeps a file in it open).
    /// </summary>
    /// <param name="earlierFolder">
    /// The user's other trusted data folder, whose layout may be newer: the fallback folder when %ProgramData% is used,
    /// and the %ProgramData% folder when the fallback is used after a passing failure. Null when there is none.
    /// </param>
    public static string PrepareForCurrentUser(out string? earlierFolder)
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User ?? throw new InvalidOperationException("The current user has no security identifier.");
        string fallback = Path.Combine(FallbackRootPath, user.Value);
        try
        {
            string folder = PrepareUnder(RootPath, user);
            earlierFolder = Directory.Exists(fallback) && IsTrusted(ProgramFolder) && IsTrusted(FallbackRootPath) && IsTrusted(fallback) ? fallback : null;
            return folder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The program folder itself holds UserData, so it must be one that only administrators can change.
            if (!IsTrusted(ProgramFolder)) throw;
            string shared = Path.Combine(RootPath, user.Value);
            earlierFolder = Directory.Exists(shared) && IsTrusted(RootPath) && IsTrusted(shared) ? shared : null;
            return PrepareUnder(FallbackRootPath, user);
        }
    }

    /// <summary>
    /// Removes the data folders for the uninstaller: always the fallback in the program folder, so the program folder
    /// can go, and with <paramref name="includeShared"/> also %ProgramData%\NaxStartMenu. Returns false when something
    /// was left in place.
    /// </summary>
    /// <remarks>
    /// Only folders that only administrators can change are entered. A folder a normal user can write (one created in
    /// advance by another user, or a folder that was moved aside as untrusted) is left alone: its content could be swapped
    /// for a link to a system folder while it is deleted, and the elevated uninstaller would then delete files there.
    /// </remarks>
    /// <remarks>
    /// Any failure counts as "something was left" (false), never as an error that ends the helper step: the uninstaller
    /// takes an unexpected exit code for "the app could not run" and then deletes the fallback folder itself, which must
    /// not happen to layouts the user chose to keep.
    /// </remarks>
    public static bool RemoveData(bool includeShared)
    {
        try
        {
            bool complete = true;
            if (Directory.Exists(FallbackRootPath) || IsDanglingLink(FallbackRootPath))
            {
                // "Keep the layouts" also covers layouts in the fallback folder: they are moved to %ProgramData% first.
                // When that is not possible, the fallback folder stays, and the uninstaller names it.
                if (!includeShared && !KeepFallbackLayouts()) complete = false;
                else complete &= IsTrusted(ProgramFolder) && RemoveTrustedTree(FallbackRootPath, IsTrusted);
            }
            if (includeShared && (Directory.Exists(RootPath) || IsDanglingLink(RootPath))) complete &= RemoveTrustedTree(RootPath, IsTrusted);
            // Folders that were moved aside as untrusted are never entered (others could change them), so they are left
            // to their owner; reporting them lets the uninstaller name them. Keeping the layouts can move one aside too.
            string parent = Path.GetDirectoryName(RootPath)!;
            if (Directory.EnumerateFileSystemEntries(parent, Path.GetFileName(RootPath) + ".untrusted-*").Any()) complete = false;
            return complete;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Copies each user's layout from the fallback folder into that user's protected %ProgramData% folder. The newer of
    /// the two becomes layout.json, as everywhere else, and the other one is kept next to it as a dated copy. Returns
    /// false when a layout could not be kept.
    /// </summary>
    private static bool KeepFallbackLayouts()
    {
        if (!IsTrusted(ProgramFolder) || !IsTrusted(FallbackRootPath)) return false;
        bool kept = true;
        foreach (string userFolder in Directory.EnumerateDirectories(FallbackRootPath))
        {
            string source = Path.Combine(userFolder, "layout.json");
            if (!File.Exists(source)) continue;
            try
            {
                if (!IsTrusted(userFolder)) return false;
                string target = PrepareUnder(RootPath, new SecurityIdentifier(Path.GetFileName(userFolder)));
                string layout = Path.Combine(target, "layout.json");
                // A unique name, so a second run in the same second cannot collide with the first one's copy.
                string dated = Path.Combine(target, $"layout.before-uninstall-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.json");
                // The source is first copied completely to a temporary file next to the target and only then swapped in,
                // so an interrupted copy can never leave a half-written layout.json.
                string temp = Path.Combine(target, $"layout.uninstall-{Guid.NewGuid():N}.tmp");
                try
                {
                    File.Copy(source, temp);
                    if (!File.Exists(layout)) File.Move(temp, layout);
                    else if (File.GetLastWriteTimeUtc(source) > File.GetLastWriteTimeUtc(layout)) File.Replace(temp, layout, dated, ignoreMetadataErrors: true);
                    else File.Move(temp, dated);
                }
                finally
                {
                    // File.Replace can fail after renaming layout.json to the dated copy; then that copy goes back, so the
                    // menu still finds a layout. A half-copied temporary file is always removed.
                    if (!File.Exists(layout) && File.Exists(dated)) File.Move(dated, layout);
                    if (File.Exists(temp)) File.Delete(temp);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                kept = false;
            }
        }
        return kept;
    }

    /// <summary>
    /// Deletes <paramref name="path"/> and everything below it, entering only folders <paramref name="isTrusted"/>
    /// accepts. Links are removed as links. Returns false when an untrusted folder was left in place.
    /// </summary>
    internal static bool RemoveTrustedTree(string path, Func<string, bool> isTrusted)
    {
        try
        {
            if (!isTrusted(path)) return false;
            bool complete = true;
            foreach (string child in Directory.EnumerateDirectories(path))
            {
                if (IsDanglingLink(child)) Directory.Delete(child); // removes the link itself, never its target
                else complete &= RemoveTrustedTree(child, isTrusted);
            }
            foreach (string file in Directory.EnumerateFiles(path))
            {
                // A read-only file would make File.Delete fail; in a trusted folder its attributes can be cleared safely.
                if ((File.GetAttributes(file) & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file); // removes the name, even of a link
            }
            if (complete) Directory.Delete(path);
            return complete;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string PrepareUnder(string root, SecurityIdentifier user)
    {
        Ensure(root, new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null));
        string folder = Path.Combine(root, user.Value);
        Ensure(folder, user);
        return folder;
    }

    /// <summary>
    /// True when <paramref name="path"/> is a real folder (not a link) owned by Administrators or SYSTEM, in which nobody
    /// else may write, delete or change permissions.
    /// </summary>
    public static bool IsTrusted(string path)
    {
        try
        {
            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0 || (attributes & FileAttributes.Directory) == 0) return false;
            DirectorySecurity security = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
            if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || !IsAdministrative(owner)) return false;
            foreach (FileSystemAccessRule rule in security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType != AccessControlType.Allow || rule.IdentityReference is not SecurityIdentifier sid) continue;
                // An inherit-only entry (such as CREATOR OWNER in Program Files) grants nothing on this folder itself.
                if ((rule.PropagationFlags & PropagationFlags.InheritOnly) != 0) continue;
                if (IsAdministrative(sid)) continue;
                // Generic rights (GENERIC_WRITE 0x40000000, GENERIC_ALL 0x10000000) grant writing as well, although .NET
                // shows them as raw bits outside the named rights.
                if ((rule.FileSystemRights & WriteRights) != 0 || ((int)rule.FileSystemRights & GenericWriteBits) != 0) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// True when a file belongs to <paramref name="user"/> or an administrative account and nobody else may write it.
    /// A layout in a folder that was moved aside as untrusted is only taken over when this holds for the opened file, so
    /// another user cannot plant a layout for this user by creating the folder in advance.
    /// </summary>
    public static bool IsOnlyWritableBy(FileSystemSecurity security, SecurityIdentifier user)
    {
        if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || (owner != user && !IsAdministrative(owner))) return false;
        foreach (FileSystemAccessRule rule in security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow || rule.IdentityReference is not SecurityIdentifier sid) continue;
            if ((rule.PropagationFlags & PropagationFlags.InheritOnly) != 0 || sid == user || IsAdministrative(sid)) continue;
            if ((rule.FileSystemRights & WriteRights) != 0 || ((int)rule.FileSystemRights & GenericWriteBits) != 0) return false;
        }
        return true;
    }

    private static void Ensure(string path, SecurityIdentifier reader)
    {
        if ((Directory.Exists(path) || File.Exists(path) || IsDanglingLink(path)) && !IsTrusted(path))
        {
            string aside = $"{path}.untrusted-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
            if (Directory.Exists(path) || IsDanglingLink(path)) Directory.Move(path, aside); // moves a link itself, not its target
            else File.Move(path, aside);
            s_movedAside.Add((path, aside));
        }
        if (!Directory.Exists(path))
        {
            var security = new DirectorySecurity();
            var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            security.SetOwner(administrators);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(administrators, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(reader, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(path).Create(security);
        }
        // Checked again after creating: another program could have created the folder in the meantime.
        if (!IsTrusted(path)) throw new IOException($"{path} could not be secured for the elevated menu.");
    }

    private static bool IsDanglingLink(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // The Windows servicing account owns or controls Program Files; it is as trusted as Administrators.
    private static readonly SecurityIdentifier s_trustedInstaller = new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

    private static bool IsAdministrative(SecurityIdentifier sid) =>
        sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || sid.IsWellKnown(WellKnownSidType.LocalSystemSid) || sid == s_trustedInstaller;
}
