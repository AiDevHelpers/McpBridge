using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using static AiDevHelpers.Helpers.WindowsSession.NativeMethods;

namespace AiDevHelpers.Helpers.WindowsSession;

/// <summary>One terminal-services session: its id, its WTS state (0 active, 1 connected, 4 disconnected, ...), and whether a user is signed in.</summary>
public sealed record SessionEntry(uint SessionId, int State, bool HasUser);

/// <summary>Enumerates sessions and picks the ones the tray runs in.</summary>
[SupportedOSPlatform("windows")]
public static class SessionFilter
{
    private const int WtsActive = 0;
    private const int WtsDisconnected = 4;
    private const int WtsUserName = 5;

    /// <summary>Sessions with a signed-in user that are active or disconnected (RDP). Other states are not interactive.</summary>
    public static IReadOnlyList<SessionEntry> LoggedOn(IEnumerable<SessionEntry> entries) =>
        entries.Where(e => e.HasUser && e.State is WtsActive or WtsDisconnected).ToList();

    /// <summary>Every session on this machine, with whether a user is signed in. Needs no privilege.</summary>
    public static IReadOnlyList<SessionEntry> ListSessions()
    {
        if (!WTSEnumerateSessionsW(IntPtr.Zero, 0, 1, out IntPtr infos, out int count))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        try
        {
            var size = Marshal.SizeOf<SessionInfoRecord>();
            var result = new List<SessionEntry>(count);
            for (int i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<SessionInfoRecord>(infos + i * size);
                result.Add(new SessionEntry(info.SessionId, info.State, HasUser(info.SessionId)));
            }

            return result;
        }
        finally
        {
            WTSFreeMemory(infos);
        }
    }

    private static bool HasUser(uint session)
    {
        if (!WTSQuerySessionInformationW(IntPtr.Zero, session, WtsUserName, out IntPtr buffer, out uint bytes))
        {
            return false;
        }

        try
        {
            return bytes > 2 && !string.IsNullOrEmpty(Marshal.PtrToStringUni(buffer));
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SessionInfoRecord
    {
        public uint SessionId;
        public IntPtr pWinStationName;
        public int State;
    }
}
