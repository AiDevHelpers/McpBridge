using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>What a child process did. Output is capped; <see cref="TimedOut"/> means it was killed at the timeout.</summary>
public sealed record ChildResult(int ExitCode, string StdOut, string StdErr, bool TimedOut);

/// <summary>
/// Runs a program in the logged-on user's normal (medium integrity) token even though the caller is elevated: it takes the token of the
/// shell window's process (explorer), duplicates it as a primary token and starts the child with CreateProcessWithTokenW, which an
/// elevated administrator may call (SeImpersonatePrivilege). The child gets its environment from the user's profile, not from this
/// process, so nothing in the broker's environment reaches it. Standard handles are pipes: stdin in, stdout and stderr out.
/// The broker runs elevated but is not SYSTEM, so CreateProcessAsUser (SeAssignPrimaryTokenPrivilege) is not available to it.
/// A child that starts its own children is not tracked here (no job object yet); the timeout kills only the child it started.
/// </summary>
public interface IChildLauncher
{
    /// <param name="exePath">Absolute path of the program.</param>
    /// <param name="args">Arguments, quoted into one command line.</param>
    /// <param name="workingDirectory">Null for the program's default.</param>
    /// <param name="stdin">Text written to the child's stdin, which is then closed. Null closes it at once.</param>
    /// <param name="timeout">The child is killed after this long.</param>
    /// <param name="environment">Variables added to the user's profile environment; null adds none.</param>
    ChildResult Run(string exePath, IReadOnlyList<string> args, string? workingDirectory, string? stdin, TimeSpan timeout, IReadOnlyDictionary<string, string>? environment = null);
}

[SupportedOSPlatform("windows")]
public sealed class DeElevatedLauncher : IChildLauncher
{
    /// <summary>The cap a caller applies to output it hands on, after scrubbing.</summary>
    public const int MaxOutputChars = 64 * 1024;

    /// <summary>The most this launcher reads per stream. It is larger than <see cref="MaxOutputChars"/> so a caller scrubs the whole output before cutting it, and a secret is never split by the cut.</summary>
    public const int HardReadLimit = 4 * 1024 * 1024;

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenDuplicate = 0x2;
    private const uint TokenForChild = 0x1 | 0x2 | 0x8 | 0x80 | 0x100;
    private const int SecurityImpersonation = 2;
    private const int TokenPrimary = 1;
    private const uint CreateNoWindow = 0x08000000;
    private const uint CreateUnicodeEnvironment = 0x400;
    private const uint StartfUseStdHandles = 0x100;
    private const uint HandleFlagInherit = 0x1;
    private const uint WaitObject0 = 0;

    /// <summary>True when a shell window exists, so there is a normal token to take. False in a service or a session without a desktop.</summary>
    public static bool HasInteractiveShell() => GetShellWindow() != IntPtr.Zero;

    public static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public ChildResult Run(string exePath, IReadOnlyList<string> args, string? workingDirectory, string? stdin, TimeSpan timeout, IReadOnlyDictionary<string, string>? environment = null)
    {
        if (!Path.IsPathFullyQualified(exePath))
            throw new ArgumentException("The program path must be absolute.", nameof(exePath));

        var token = NormalToken();
        var handles = new List<IntPtr>();
        try
        {
            var inRead = Pipe(out var inWrite, parentWrites: true);
            var outWrite = Pipe(out var outRead, parentWrites: false);
            var errWrite = Pipe(out var errRead, parentWrites: false);
            handles.AddRange([inRead, inWrite, outWrite, outRead, errWrite, errRead]);

            var startup = new StartupInfo
            {
                Size = (uint)Marshal.SizeOf<StartupInfo>(),
                Flags = StartfUseStdHandles,
                StdInput = inRead,
                StdOutput = outWrite,
                StdError = errWrite,
            };
            var commandLine = new StringBuilder(QuoteIfNeeded(exePath));
            foreach (var arg in args)
                commandLine.Append(' ').Append(QuoteIfNeeded(arg));

            if (!CreateEnvironmentBlock(out var profileEnvironment, token, false))
                throw new InvalidOperationException("The user environment could not be built: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);

            var environmentBlock = environment is { Count: > 0 } ? MergeEnvironment(profileEnvironment, environment) : profileEnvironment;
            ProcessInformation process;
            try
            {
                // An elevated caller must go through the shell's token. A caller that is not elevated already has the normal token, and its
                // filtered token lacks the privilege CreateProcessWithTokenW needs, so it starts the child directly.
                var started = IsElevated()
                    ? CreateProcessWithTokenW(token, 0, exePath, commandLine, CreateNoWindow | CreateUnicodeEnvironment, environmentBlock, workingDirectory, ref startup, out process)
                    : CreateProcessW(exePath, commandLine, IntPtr.Zero, IntPtr.Zero, true, CreateNoWindow | CreateUnicodeEnvironment, environmentBlock, workingDirectory, ref startup, out process);
                if (!started)
                    throw new InvalidOperationException("The program could not be started: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
            }
            finally
            {
                if (environmentBlock != profileEnvironment)
                    Marshal.FreeHGlobal(environmentBlock);

                DestroyEnvironmentBlock(profileEnvironment);
            }

            Track(process.Thread, process.Process);

            // The child owns its ends now; closing ours is what lets the readers see end of file.
            CloseHandle(process.Thread);
            Close(handles, inRead, outWrite, errWrite);

            // The readers own their pipe handles now and close them when they finish. Run must not close them: a reader that has
            // not started yet would otherwise read a closed handle.
            // Each reader has its own thread: a busy thread pool could start it after the wait below has given up.
            var outText = new StringBuilder();
            var errText = new StringBuilder();
            var output = Task.Factory.StartNew(() => ReadCapped(outRead, outText), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            var error = Task.Factory.StartNew(() => ReadCapped(errRead, errText), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            handles.Remove(outRead);
            handles.Remove(errRead);
            // The writer closes its end; closing it again here could close whatever was opened in between under that number.
            handles.Remove(inWrite);
            Task.Run(() => WriteAndClose(inWrite, stdin));

            var finished = WaitForSingleObject(process.Process, (uint)Math.Min(int.MaxValue, (long)timeout.TotalMilliseconds)) == WaitObject0;
            if (!finished)
                TerminateProcess(process.Process, 1);

            var exitCode = 1;
            if (finished)
                GetExitCodeProcess(process.Process, out exitCode);

            CloseHandle(process.Process);
            output.Wait(TimeSpan.FromSeconds(3));
            error.Wait(TimeSpan.FromSeconds(3));
            // Another process can hold the write end open past the child, so take what has arrived, not only what reached end of file.
            return new ChildResult(exitCode, Snapshot(outText), Snapshot(errText), !finished);
        }
        finally
        {
            CloseHandle(token);
            foreach (var handle in handles.Where(h => h != IntPtr.Zero))
                CloseHandle(handle);
        }
    }

    /// <summary>Reads the profile block (UTF-16 NAME=value entries, each ending in a null, the list ending in two), adds <paramref name="extra"/> and returns a new block the caller frees with FreeHGlobal.</summary>
    private static IntPtr MergeEnvironment(IntPtr profile, IReadOnlyDictionary<string, string> extra)
    {
        var merged = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var cursor = profile;
        while (true)
        {
            var entry = Marshal.PtrToStringUni(cursor)!;
            if (entry.Length == 0)
                break;

            cursor += (entry.Length + 1) * sizeof(char);
            var split = entry.IndexOf('=', 1);
            if (split > 0)
                merged[entry[..split]] = entry[(split + 1)..];
        }

        foreach (var (name, value) in extra)
            merged[name] = value;

        var text = string.Concat(merged.Select(p => p.Key + "=" + p.Value + "\0")) + "\0";
        return Marshal.StringToHGlobalUni(text);
    }

    /// <summary>Quotes only what needs it, because some programs (cmd.exe) read a quoted word differently from a bare one.</summary>
    private static string QuoteIfNeeded(string token) =>
        token.Length > 0 && token.IndexOfAny([' ', '\t', '"', '\n']) < 0 ? token : WindowsArguments.Quote(token);

    private static IntPtr NormalToken()
    {
        if (!IsElevated())
        {
            // Already normal: duplicate this process's own token (needed to build the user's environment block).
            if (!OpenProcessToken(GetCurrentProcess(), TokenDuplicate, out var own) || !DuplicateTokenEx(own, TokenForChild, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out var copy))
                throw new InvalidOperationException("The process token could not be duplicated: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);

            Track(own, copy);

            CloseHandle(own);
            return copy;
        }

        var shell = GetShellWindow();
        if (shell == IntPtr.Zero)
            throw new InvalidOperationException("There is no interactive shell window to take a normal token from.");

        GetWindowThreadProcessId(shell, out var processId);
        var process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero)
            throw new InvalidOperationException("The shell process could not be opened: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);

        try
        {
            Track(process);
            if (!OpenProcessToken(process, TokenDuplicate, out var shellToken))
                throw new InvalidOperationException("The shell token could not be opened: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);

            try
            {
                if (!DuplicateTokenEx(shellToken, TokenForChild, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out var primary))
                    throw new InvalidOperationException("The shell token could not be duplicated: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);

                Track(shellToken, primary);

                return primary;
            }
            finally
            {
                CloseHandle(shellToken);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>Makes an anonymous pipe whose child end is inheritable and whose parent end is not.</summary>
    private static IntPtr Pipe(out IntPtr parentEnd, bool parentWrites)
    {
        var attributes = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), InheritHandle = true };
        if (!CreatePipe(out var read, out var write, ref attributes, 0))
            throw new InvalidOperationException("A pipe could not be created: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);

        Track(read, write);
        parentEnd = parentWrites ? write : read;
        SetHandleInformation(parentEnd, HandleFlagInherit, 0);
        return parentWrites ? read : write;
    }

    private static void Close(List<IntPtr> handles, params IntPtr[] toClose)
    {
        foreach (var handle in toClose)
        {
            CloseHandle(handle);
            handles.Remove(handle);
        }
    }

    private static string Snapshot(StringBuilder text)
    {
        lock (text)
            return text.ToString();
    }

    /// <summary>Reads a child's pipe into <paramref name="text"/> until its end and closes the handle. A read that fails keeps what was read and never throws.</summary>
    private static void ReadCapped(IntPtr handle, StringBuilder text)
    {
        try
        {
            using var stream = new FileStream(new SafeFileHandle(handle, ownsHandle: false), FileAccess.Read, 4096, isAsync: false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var buffer = new char[4096];
            int read;
            while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                lock (text)
                {
                    if (text.Length < HardReadLimit)
                        text.Append(buffer, 0, Math.Min(read, HardReadLimit - text.Length));
                }
            }
        }
        catch (IOException)
        {
            // The pipe broke; what arrived stays in the buffer.
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static void WriteAndClose(IntPtr handle, string? text)
    {
        try
        {
            if (!string.IsNullOrEmpty(text))
            {
                using var stream = new FileStream(new SafeFileHandle(handle, ownsHandle: false), FileAccess.Write, 4096, isAsync: false);
                var bytes = new UTF8Encoding(false).GetBytes(text);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }
        }
        catch (IOException)
        {
            // The child closed stdin early; that is its right.
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(IntPtr existing, uint access, IntPtr attributes, int impersonationLevel, int tokenType, out IntPtr newToken);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessWithTokenW(IntPtr token, uint logonFlags, string applicationName, StringBuilder commandLine, uint creationFlags, IntPtr environment, string? currentDirectory, ref StartupInfo startup, out ProcessInformation process);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessW(string applicationName, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles, uint creationFlags, IntPtr environment, string? currentDirectory, ref StartupInfo startup, out ProcessInformation process);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool CreateEnvironmentBlock(out IntPtr environment, IntPtr token, bool inherit);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool DestroyEnvironmentBlock(IntPtr environment);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out IntPtr read, out IntPtr write, ref SecurityAttributes attributes, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetHandleInformation(IntPtr handle, uint mask, uint flags);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [DllImport("kernel32.dll")]
    private static extern bool GetExitCodeProcess(IntPtr process, out int exitCode);

    /// <summary>Told every handle this launcher closes, in the calling flow only; the tests use it to catch a second close.</summary>
    internal static readonly AsyncLocal<Action<IntPtr>?> Closing = new();

    /// <summary>Told every handle this launcher gets, because a closed number is soon reused.</summary>
    internal static readonly AsyncLocal<Action<IntPtr>?> Opened = new();

    private static void Track(params IntPtr[] handles)
    {
        foreach (var handle in handles)
            Opened.Value?.Invoke(handle);
    }

    private static bool CloseHandle(IntPtr handle)
    {
        Closing.Value?.Invoke(handle);
        return CloseNative(handle);
    }

    [DllImport("kernel32.dll", EntryPoint = "CloseHandle")]
    private static extern bool CloseNative(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)]
        public bool InheritHandle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public uint Size;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public uint X;
        public uint Y;
        public uint XSize;
        public uint YSize;
        public uint XCountChars;
        public uint YCountChars;
        public uint FillAttribute;
        public uint Flags;
        public ushort ShowWindow;
        public ushort Reserved2;
        public IntPtr Reserved2Pointer;
        public IntPtr StdInput;
        public IntPtr StdOutput;
        public IntPtr StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public uint ProcessId;
        public uint ThreadId;
    }
}
