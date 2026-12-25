using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>
/// Turns an executable into the string an approval pins. Null means it cannot be pinned that way, and then it cannot be approved.
/// Tests use a fake; <see cref="WindowsExecutablePinner"/> is the real one.
/// </summary>
public interface IExecutablePinner
{
    string? Pin(string fullPath, PinKind kind);
}

/// <summary>
/// <see cref="PinKind.Hash"/>: <c>sha256:</c> and the hash of the file. <see cref="PinKind.Signer"/>: <c>signer:</c>, the full path
/// (lower case) and the Authenticode publisher subject, but only when WinVerifyTrust accepts the embedded signature of the file as it is on
/// disk (a signature copied onto a modified file fails). Files signed through a catalog, not embedded, cannot be signer-pinned; use a hash pin.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsExecutablePinner : IExecutablePinner
{
    public string? Pin(string fullPath, PinKind kind)
    {
        if (!Path.IsPathFullyQualified(fullPath) || !File.Exists(fullPath))
            return null;

        return kind == PinKind.Hash ? HashPin(fullPath) : SignerPin(fullPath);
    }

    private static string HashPin(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return "sha256:" + AiDevHelpers.Common.Sha256Hex.OfStream(stream);
    }

    private static string? SignerPin(string path)
    {
        if (!IsTrusted(path))
            return null;

        try
        {
            // CreateFromSignedFile is the only API that reads the signer of an embedded Authenticode signature; X509CertificateLoader does not read signed files.
#pragma warning disable SYSLIB0057
            using var signer = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            return "signer:" + Path.GetFullPath(path).ToLowerInvariant() + "|" + signer.Subject;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static bool IsTrusted(string path)
    {
        var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        var file = new WintrustFileInfo { Size = (uint)Marshal.SizeOf<WintrustFileInfo>(), FilePath = Marshal.StringToCoTaskMemUni(path) };
        var fileMemory = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustFileInfo>());
        var dataMemory = IntPtr.Zero;
        try
        {
            Marshal.StructureToPtr(file, fileMemory, false);
            var data = new WintrustData
            {
                Size = (uint)Marshal.SizeOf<WintrustData>(),
                UiChoice = 2,
                RevocationChecks = 0,
                UnionChoice = 1,
                File = fileMemory,
                StateAction = 0,
                ProviderFlags = 0x10 | 0x1000,
            };
            dataMemory = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustData>());
            Marshal.StructureToPtr(data, dataMemory, false);
            return WinVerifyTrust(IntPtr.Zero, ref action, dataMemory) == 0;
        }
        finally
        {
            Marshal.FreeCoTaskMem(file.FilePath);
            Marshal.FreeHGlobal(fileMemory);
            if (dataMemory != IntPtr.Zero)
                Marshal.FreeHGlobal(dataMemory);
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr window, ref Guid action, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustFileInfo
    {
        public uint Size;
        public IntPtr FilePath;
        public IntPtr FileHandle;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustData
    {
        public uint Size;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProviderFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
    }
}
