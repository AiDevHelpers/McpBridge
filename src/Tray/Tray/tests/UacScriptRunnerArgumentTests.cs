using System.Runtime.InteropServices;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

// The elevated pwsh command line is parsed with the Windows argv rules. A value that ends in a backslash
// must keep that backslash without its closing quote being escaped, or the script receives a broken value.
public sealed class UacScriptRunnerArgumentTests
{
    [DllImport("shell32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CommandLineToArgvW(string lpCmdLine, out int pNumArgs);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static string[] ParseLikeWindows(string commandLine)
    {
        var argv = CommandLineToArgvW("pwsh.exe " + commandLine, out var count);
        try
        {
            var result = new string[count];
            for (var i = 0; i < count; i++)
            {
                result[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size))!;
            }

            return result[1..];
        }
        finally
        {
            LocalFree(argv);
        }
    }

    [Theory]
    [InlineData(@"C:\Program Files\AiDevHelpers\")]
    [InlineData(@"C:\")]
    [InlineData(@"C:\with ""quotes"" in it\")]
    [InlineData(@"C:\plain")]
    public void SourceFolderArgumentRoundTripsUnchanged(string folder)
    {
        var arguments = UacScriptRunner.BuildArguments(@"C:\pkg\service-reinstall.ps1", ["-SourceFolder", folder]);

        var parsed = ParseLikeWindows(arguments);

        Assert.Equal(["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", @"C:\pkg\service-reinstall.ps1", "-SourceFolder", folder], parsed);
    }
}
