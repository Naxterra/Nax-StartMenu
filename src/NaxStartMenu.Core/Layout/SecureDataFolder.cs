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

    public static string RootPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NaxStartMenu");

    /// <summary>Creates or checks the folder for the current user and returns its path. Needs administrator rights.</summary>
    public static string PrepareForCurrentUser()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User ?? throw new InvalidOperationException("The current user has no security identifier.");
        Ensure(RootPath, new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null));
        string folder = Path.Combine(RootPath, user.Value);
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
                if (IsAdministrative(sid)) continue;
                if ((rule.FileSystemRights & WriteRights) != 0) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    private static void Ensure(string path, SecurityIdentifier reader)
    {
        if ((Directory.Exists(path) || File.Exists(path) || IsDanglingLink(path)) && !IsTrusted(path))
        {
            string aside = $"{path}.untrusted-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
            if (Directory.Exists(path) || IsDanglingLink(path)) Directory.Move(path, aside); // moves a link itself, not its target
            else File.Move(path, aside);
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

    private static bool IsAdministrative(SecurityIdentifier sid) =>
        sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || sid.IsWellKnown(WellKnownSidType.LocalSystemSid);
}
