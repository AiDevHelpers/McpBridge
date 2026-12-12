using AiDevHelpers.MCP.Core.ContextClean;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.ContextClean;

public sealed class ContextCleanDiTests
{
    [Fact]
    public void ContextCleanerService_resolves_from_the_real_registrations()
    {
        var services = new ServiceCollection();
        _ = services.AddLogging();
        _ = services.AddAiDevHelpersMcp(new ConfigurationBuilder().Build());

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<ContextCleanerService>());
    }
}
