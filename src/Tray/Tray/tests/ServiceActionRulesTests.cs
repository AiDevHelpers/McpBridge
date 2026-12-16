using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class ServiceActionRulesTests
{
    [Fact]
    public void InstallOnlyWhenNotInstalled()
    {
        Assert.True(ServiceActionRules.Allowed(ServiceState.NotInstalled).Contains(ServiceAction.Install));
        Assert.False(ServiceActionRules.Allowed(ServiceState.Running).Contains(ServiceAction.Install));
        Assert.False(ServiceActionRules.Allowed(ServiceState.Stopped).Contains(ServiceAction.Install));
    }

    [Fact]
    public void StartOnlyWhenStopped()
    {
        Assert.Contains(ServiceAction.Start, ServiceActionRules.Allowed(ServiceState.Stopped));
        Assert.DoesNotContain(ServiceAction.Start, ServiceActionRules.Allowed(ServiceState.Running));
    }

    [Fact]
    public void StopAndRestartOnlyWhenRunning()
    {
        var running = ServiceActionRules.Allowed(ServiceState.Running);
        Assert.Contains(ServiceAction.Stop, running);
        Assert.Contains(ServiceAction.Restart, running);
        var stopped = ServiceActionRules.Allowed(ServiceState.Stopped);
        Assert.DoesNotContain(ServiceAction.Stop, stopped);
        Assert.DoesNotContain(ServiceAction.Restart, stopped);
    }

    // While the service is changing state, no action is offered: a second request would race the first.
    [Fact]
    public void TransitioningAllowsNothing()
    {
        Assert.Empty(ServiceActionRules.Allowed(ServiceState.Transitioning));
    }

    [Fact]
    public void StartupTypeAllowedWhenInstalled()
    {
        Assert.Contains(ServiceAction.StartupAutomatic, ServiceActionRules.Allowed(ServiceState.Running));
        Assert.Contains(ServiceAction.StartupManual, ServiceActionRules.Allowed(ServiceState.Stopped));
        Assert.DoesNotContain(ServiceAction.StartupManual, ServiceActionRules.Allowed(ServiceState.NotInstalled));
        Assert.Contains(ServiceAction.StartupDisabled, ServiceActionRules.Allowed(ServiceState.Running));
        Assert.Contains(ServiceAction.StartupDisabled, ServiceActionRules.Allowed(ServiceState.Stopped));
    }

    [Fact]
    public void ReinstallWhenInstalledOnly()
    {
        Assert.Contains(ServiceAction.Reinstall, ServiceActionRules.Allowed(ServiceState.Running));
        Assert.Contains(ServiceAction.Reinstall, ServiceActionRules.Allowed(ServiceState.Stopped));
        Assert.DoesNotContain(ServiceAction.Reinstall, ServiceActionRules.Allowed(ServiceState.NotInstalled));
    }

    [Fact]
    public void UninstallWhenInstalledAndStopped()
    {
        Assert.Contains(ServiceAction.Uninstall, ServiceActionRules.Allowed(ServiceState.Running));
        Assert.Contains(ServiceAction.Uninstall, ServiceActionRules.Allowed(ServiceState.Stopped));
        Assert.DoesNotContain(ServiceAction.Uninstall, ServiceActionRules.Allowed(ServiceState.NotInstalled));
    }
}
