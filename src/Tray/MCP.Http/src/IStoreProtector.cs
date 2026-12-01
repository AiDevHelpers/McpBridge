using System.Security.Cryptography;

namespace AiDevHelpers.MCP.Http;

/// <summary>Encrypts the client token store at rest. The real one is DPAPI, CurrentUser: only this Windows user's logon can read it.</summary>
public interface IStoreProtector
{
    byte[] Protect(byte[] data);

    byte[] Unprotect(byte[] data);
}

/// <summary>DPAPI under CurrentUser scope. It protects against other users, not against other processes running as this user.</summary>
public sealed class DpapiStoreProtector : IStoreProtector
{
    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
}
