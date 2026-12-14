using System.Diagnostics;
using System.IO;

namespace AiDevHelpers.Tray;

/// <summary>Lists the names (no .exe) of running processes. The real one reads Process; tests use a fake.</summary>
public interface IProcessList
{
    IReadOnlyList<string> RunningNames();
}

public sealed class SystemProcessList : IProcessList
{
    public IReadOnlyList<string> RunningNames() => Process.GetProcesses().Select(p => p.ProcessName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

public enum ExtensionTarget
{
    VisualStudio,
    VsCode,
}

/// <summary>
/// What an extension button asks the install script to do. Install replaces the installed copy. Reinstall removes it first, then installs.
/// Repair installs only when the extension is missing or its version differs from the package.
/// </summary>
public enum ExtensionMode
{
    Install,
    Reinstall,
    Repair,
}

/// <summary>What the Services page runs for an extension install (unit 8.4): the script and its arguments.</summary>
public sealed record ExtensionPlan(bool Allowed, string Message, string? Script, IReadOnlyList<string>? Arguments = null);

/// <summary>
/// Plans an extension install. The VS script checks for devenv itself and is the real gate; the tray refuses early with the same rule.
/// VS Code can stay open: the script says to reload its window.
/// </summary>
public static class ExtensionInstall
{
    public static ExtensionPlan Plan(ExtensionTarget target, IProcessList processes, string scriptsFolder, ExtensionMode mode = ExtensionMode.Install)
    {
        string[] arguments = ["-Mode", mode.ToString()];
        return target switch
        {
            ExtensionTarget.VisualStudio when processes.RunningNames().Contains("devenv", StringComparer.OrdinalIgnoreCase) =>
                new ExtensionPlan(false, Strings.Get("ExtensionVsRunning"), null),
            ExtensionTarget.VisualStudio =>
                new ExtensionPlan(true, Strings.Get("ExtensionVsInstalling"), Path.Combine(scriptsFolder, "install-vs-extension.ps1"), arguments),
            _ => new ExtensionPlan(true, Strings.Get("ExtensionCodeInstalling"), Path.Combine(scriptsFolder, "install-vscode-extension.ps1"), arguments),
        };
    }
}
