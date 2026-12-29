using System.IO.Compression;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests;

public sealed class PluginSchemaTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "pluginschema-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(temp, recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
            // A loaded assembly stays mapped until it is collected.
        }
    }

    [Theory]
    [InlineData("request", "loaded")]
    [InlineData("deny", "DeniedByPolicy")]
    public void APluginsDeclarationsAreWrittenWhetherOrNotItRuns(string mode, string state)
    {
        ZipFile.ExtractToDirectory(Path.Combine(AppContext.BaseDirectory, "compat", "Notes-1.1.0.zip"), Path.Combine(temp, "Plugins", "Notes"));
        var policy = Path.Combine(temp, "policy.json");
        File.WriteAllText(policy, "{\"categories\":{\"aidevhelpers.notes\":\"" + mode + "\"}}");
        var schema = Path.Combine(temp, SettingsSchema.FileName);

        using var set = PluginHosting.Add(new Microsoft.Extensions.DependencyInjection.ServiceCollection(), new PluginHostingOptions(
            Path.Combine(temp, "Plugins"), Path.Combine(temp, "data"), new ToolPolicyStore(policy), new Trusting(),
            new ToolRegistry([]), Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance) { SchemaPath = schema });

        var owners = SettingsSchema.TryRead(schema)!.Owners;
        Assert.Equal("core", owners[0].Id);
        var notes = Assert.Single(owners.Skip(1));
        Assert.Equal(("aidevhelpers.notes", state), (notes.Id, notes.State));
    }

    private sealed class Trusting : AiDevHelpers.Plugins.Loader.IPluginTrustStore
    {
        public bool IsTrusted(AiDevHelpers.Plugins.Loader.DiscoveredPlugin plugin) => true;
    }
}
