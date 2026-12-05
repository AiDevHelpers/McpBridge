using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class ElevClientRunnerTests
{
    [Fact]
    public void RunArgumentsPutRunVerbRootScriptThenArguments()
    {
        var args = ElevCommand.RunArguments(@"C:\pkg", "scripts/service-install.ps1", ["-SourceFolder", @"C:\pkg"]);

        Assert.Equal(["run", @"C:\pkg", "scripts/service-install.ps1", "-SourceFolder", @"C:\pkg"], args);
    }

    [Fact]
    public async Task MissingElevIsRefusedWithoutRunningAnything()
    {
        var runner = new ElevClientRunner(@"C:\does\not\exist\scripthelper.exe", @"C:\pkg");

        var result = await runner.RunAsync("scripts/service-install.ps1", [], CancellationToken.None);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("not found", result.Message);
    }
}
