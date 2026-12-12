using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AiDevHelpers.MCP.Shim;

/// <summary>The program that started this shim, so a client is told apart by what launched it as well as by the name it sends.</summary>
public static class ParentProcess
{
    private const string Unknown = "unknown-parent";

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessBasicInformation
    {
        public nint ExitStatus;
        public nint PebBaseAddress;
        public nint AffinityMask;
        public nint BasePriority;
        public nint UniqueProcessId;
        public nint InheritedFromUniqueProcessId;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(nint handle, int infoClass, ref ProcessBasicInformation info, int size, out int returned);

    /// <summary>The parent's executable path, or a fixed placeholder when it cannot be read (every unreadable parent then shares one vault).</summary>
    public static string ExePath()
    {
        try
        {
            using var self = Process.GetCurrentProcess();
            var info = new ProcessBasicInformation();
            if (NtQueryInformationProcess(self.Handle, 0, ref info, Marshal.SizeOf<ProcessBasicInformation>(), out _) != 0)
            {
                return Unknown;
            }

            using var parent = Process.GetProcessById((int)info.InheritedFromUniqueProcessId);
            return parent.MainModule?.FileName ?? Unknown;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return Unknown;
        }
    }
}
