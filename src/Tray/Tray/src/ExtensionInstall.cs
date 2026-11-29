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

/// <summary>What the Services page runs for an extension install (unit 8.4).</summary>
public sealed record ExtensionPlan(bool Allowed, string Message, string? Script);

/// <summary>
/// Plans an extension install. The VS script checks for devenv itself and is the real gate; the tray refuses early with the same rule.
/// VS Code can stay open: the script says to reload its window.
/// </summary>
public static class ExtensionInstall
{
    public static ExtensionPlan Plan(ExtensionTarget target, IProcessList processes, string scriptsFolder) => target switch
    {
        ExtensionTarget.VisualStudio when processes.RunningNames().Contains("devenv", StringComparer.OrdinalIgnoreCase) =>
            new ExtensionPlan(false, Strings.Get("ExtensionVsRunning"), null),
        ExtensionTarget.VisualStudio =>
            new ExtensionPlan(true, Strings.Get("ExtensionVsInstalling"), Path.Combine(scriptsFolder, "install-vs-extension.ps1")),
        _ => new ExtensionPlan(true, Strings.Get("ExtensionCodeInstalling"), Path.Combine(scriptsFolder, "install-vscode-extension.ps1")),
    };
}
