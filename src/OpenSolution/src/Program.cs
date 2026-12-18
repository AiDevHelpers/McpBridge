using System.Diagnostics;
using AiDevHelpers.MCP.Core;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.OpenSolution;

/// <summary>
/// Opens a solution in the chosen Visual Studio edition. The broker runs it elevated for an open request; it only starts devenv,
/// so it prints the outcome and exits 0 when devenv started, 1 on bad arguments, 2 when the edition is not installed.
/// </summary>
internal static class Program
{
    private static int Main(string[] argv)
    {
        var parsed = OpenSolutionArgs.Parse(argv);
        if (!parsed.Ok)
        {
            Console.Error.WriteLine(parsed.Reason);
            return 1;
        }

        if (!File.Exists(parsed.Solution))
        {
            Console.Error.WriteLine(Strings.Get("OpenSolutionFileMissing"));
            return 1;
        }

        // Normal means the newest stable install, which DevenvLauncher.Find picks when no edition is given.
        var devenv = DevenvLauncher.Find(parsed.Edition == "Normal" ? null : parsed.Edition);
        if (devenv is null)
        {
            Console.Error.WriteLine(Strings.Format("OpenSolutionNotInstalled", parsed.Edition));
            return 2;
        }

        var psi = new ProcessStartInfo(devenv) { UseShellExecute = false };
        psi.ArgumentList.Add(parsed.Solution);
        using var process = Process.Start(psi);
        if (process is null)
        {
            Console.Error.WriteLine(Strings.Get("OpenSolutionNotStarted"));
            return 2;
        }

        Console.WriteLine($"opened {parsed.Solution} in {parsed.Edition} (pid {process.Id})");
        return 0;
    }
}
