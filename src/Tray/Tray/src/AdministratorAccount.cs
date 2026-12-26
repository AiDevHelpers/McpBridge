using System.Security.Claims;
using System.Security.Principal;

namespace AiDevHelpers.Tray;

public static class AdministratorAccount
{
    /// <summary>
    /// True when the signed-in account is an administrator, even unelevated: an administrator's unelevated token still lists the Administrators
    /// group, as deny-only. IsInRole is false there, so this reads the claims instead. Standard accounts are false.
    /// </summary>
    public static bool IsAdministrator()
    {
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value;
        using var identity = WindowsIdentity.GetCurrent();
        return identity.Claims.Any(c => c.Value == administrators && c.Type is ClaimTypes.GroupSid or ClaimTypes.DenyOnlySid);
    }
}
