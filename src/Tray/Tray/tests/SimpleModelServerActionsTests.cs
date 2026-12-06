using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class SimpleModelServerActionsTests
{
    [Theory]
    [InlineData(SimpleModelServerState.Missing, ServiceState.NotInstalled, SimpleModelServerAction.Install)]
    [InlineData(SimpleModelServerState.Outdated, ServiceState.NotInstalled, SimpleModelServerAction.Install)]
    [InlineData(SimpleModelServerState.Outdated, ServiceState.Running, SimpleModelServerAction.Upgrade)]
    [InlineData(SimpleModelServerState.Outdated, ServiceState.Stopped, SimpleModelServerAction.Upgrade)]
    [InlineData(SimpleModelServerState.Current, ServiceState.Running, SimpleModelServerAction.None)]
    [InlineData(SimpleModelServerState.Current, ServiceState.Stopped, SimpleModelServerAction.Start)]
    [InlineData(SimpleModelServerState.Missing, ServiceState.Stopped, SimpleModelServerAction.Start)]
    [InlineData(SimpleModelServerState.Missing, ServiceState.Running, SimpleModelServerAction.Repair)]
    [InlineData(SimpleModelServerState.Missing, ServiceState.Transitioning, SimpleModelServerAction.None)]
    [InlineData(SimpleModelServerState.Current, ServiceState.Transitioning, SimpleModelServerAction.None)]
    public void ChoosesTheActionForTheStateAndService(SimpleModelServerState state, ServiceState service, SimpleModelServerAction expected)
    {
        Assert.Equal(expected, SimpleModelServerActions.Choose(state, service));
    }
}
