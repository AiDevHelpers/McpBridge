using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class ExtensionInstallTests
{
    private const string Scripts = @"C:\pkg\scripts";

    private sealed class FakeProcesses(params string[] running) : IProcessList
    {
        public IReadOnlyList<string> RunningNames() => running;
    }

    [Fact]
    public void RefusesWhileVisualStudioRuns()
    {
        var plan = ExtensionInstall.Plan(ExtensionTarget.VisualStudio, new FakeProcesses("devenv"), Scripts);

        Assert.False(plan.Allowed);
        Assert.Contains("Visual Studio", plan.Message, StringComparison.Ordinal);
        Assert.Null(plan.Script);
    }

    [Fact]
    public void VsCodeRunningDoesNotRefuse()
    {
        var plan = ExtensionInstall.Plan(ExtensionTarget.VsCode, new FakeProcesses("Code"), Scripts);

        Assert.True(plan.Allowed);
        Assert.Contains("reload", plan.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PlansInstallWhenNothingRuns()
    {
        var vs = ExtensionInstall.Plan(ExtensionTarget.VisualStudio, new FakeProcesses(), Scripts);
        var code = ExtensionInstall.Plan(ExtensionTarget.VsCode, new FakeProcesses(), Scripts);

        Assert.True(vs.Allowed);
        Assert.Equal(@"C:\pkg\scripts\install-vs-extension.ps1", vs.Script);
        Assert.True(code.Allowed);
        Assert.Equal(@"C:\pkg\scripts\install-vscode-extension.ps1", code.Script);
    }

    [Theory]
    [InlineData(ExtensionMode.Reinstall)]
    [InlineData(ExtensionMode.Repair)]
    public void ReinstallAndRepairOfVisualStudioAreRefusedWhileItRuns(ExtensionMode mode)
    {
        var plan = ExtensionInstall.Plan(ExtensionTarget.VisualStudio, new FakeProcesses("devenv"), Scripts, mode);

        Assert.False(plan.Allowed);
        Assert.Null(plan.Script);
    }

    [Fact]
    public void ThePlanCarriesTheModeAsAScriptArgument()
    {
        var plan = ExtensionInstall.Plan(ExtensionTarget.VsCode, new FakeProcesses(), Scripts, ExtensionMode.Repair);

        Assert.Equal(["-Mode", "Repair"], plan.Arguments);
        Assert.Equal(["-Mode", "Install"], ExtensionInstall.Plan(ExtensionTarget.VsCode, new FakeProcesses(), Scripts).Arguments);
    }
}
