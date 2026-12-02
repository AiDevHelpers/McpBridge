using System.Security.AccessControl;
using System.Security.Principal;

namespace AiDevHelpers.Updates;

/// <summary>
/// Locks the updates folder so only SYSTEM and Administrators can write to it. Standard users may read and execute, which lets the
/// tray see staged packages, but cannot plant one. Inherited rules are removed so a parent ACL cannot reopen the folder.
/// </summary>
public static class UpdatesFolderAcl
{
    private const InheritanceFlags Inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

    /// <summary>Creates the folder if needed and replaces its ACL. Needs administrator rights.</summary>
    public static void Apply(string folder) => Apply(folder, []);

    /// <summary>
    /// As <see cref="Apply(string)"/>, and grants Modify to each developer SID (dev mode only, set by enable-dev-updates.ps1).
    /// The grant is re-applied on every service start, so it survives the lock that startup applies.
    /// </summary>
    public static void Apply(string folder, IReadOnlyCollection<string> devWriterSids)
    {
        Directory.CreateDirectory(folder);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(Allow(WellKnownSidType.LocalSystemSid, FileSystemRights.FullControl));
        security.AddAccessRule(Allow(WellKnownSidType.BuiltinAdministratorsSid, FileSystemRights.FullControl));
        security.AddAccessRule(Allow(WellKnownSidType.BuiltinUsersSid, FileSystemRights.ReadAndExecute));
        foreach (string sid in devWriterSids)
        {
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid), FileSystemRights.Modify, Inherit, PropagationFlags.None, AccessControlType.Allow));
        }

        new DirectoryInfo(folder).SetAccessControl(security);
    }

    private static FileSystemAccessRule Allow(WellKnownSidType sid, FileSystemRights rights) =>
        new(new SecurityIdentifier(sid, null), rights, Inherit, PropagationFlags.None, AccessControlType.Allow);
}
