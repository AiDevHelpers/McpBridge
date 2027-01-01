using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Host.Tests;

public sealed class PluginsCliTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "plugins-cli-" + Guid.NewGuid().ToString("N"));
    private readonly StringWriter output = new();
    private readonly StringWriter error = new();

    private string Store => Path.Combine(temp, "store");

    private string Policy => Path.Combine(temp, "policy");

    public void Dispose()
    {
        if (Directory.Exists(temp))
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private int Run(string[] args, bool admin = true, string input = "") => PluginsCli.Run(args, new PluginsCliContext(
        Store, Policy, Path.Combine(temp, "builtin"), () => admin, f => Directory.CreateDirectory(f), new StringReader(input), output, error)
    {
        SettingsAudit = Path.Combine(temp, "audit.log"),
    });

    private void AddPlugin(string root, string name, string id)
    {
        var folder = Path.Combine(temp, root, name);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "plugin.xml"), $"""
            <Plugin xmlns="urn:aidevhelpers:plugin:1" SchemaVersion="1" Id="{id}" Name="{name}" DisplayNameKey="Plugin_Name"
                    Version="1.0.0" ApiVersion="1" Type="Other" IsIdeBased="false">
              <SupportedIdes />
              <Assemblies><Common File="C.dll" Sha256="{new string('A', 64)}" /><Core File="P.dll" Sha256="{new string('B', 64)}" /></Assemblies>
              <Tools><Tool Name="a_tool" /></Tools>
              <DataEntries />
            </Plugin>
            """);
    }

    private void AddConfigurable()
    {
        AddPlugin("builtin", "One", "acme.one");
        var file = Path.Combine(temp, "builtin", "One", "plugin.xml");
        File.WriteAllText(file, File.ReadAllText(file)
            .Replace("SchemaVersion=\"1\"", "SchemaVersion=\"3\"")
            .Replace("<DataEntries />", "<DataEntries /><Settings><Setting Key=\"name\" Kind=\"Text\" Title=\"Name\" Description=\"A name.\" Scope=\"GlobalAndRepo\" />"
                + "<Setting Key=\"count\" Kind=\"Number\" Title=\"Count\" Description=\"How many.\" /><Setting Key=\"token\" Kind=\"Secret\" Title=\"Token\" Description=\"A token.\" /></Settings>"));
    }

    [Fact]
    public void ASettingIsSetShownAndResetAndOnlyTheGlobalLevelNeedsElevation()
    {
        AddConfigurable();
        var repo = Path.Combine(temp, "repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));

        Assert.Equal(1, Run(["config", "set", "acme.one", "name", "g"], admin: false));
        Assert.Equal(0, Run(["config", "set", "acme.one", "name", "g"]));
        Assert.Equal(0, Run(["config", "set", "acme.one", "name", "r", "--repo", repo], admin: false));
        Assert.Equal(0, Run(["config", "get", "acme.one", "--repo", repo], admin: false));
        Assert.Contains("name global=g repo=r default=-", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("token (secret)", output.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, Run(["config", "reset", "acme.one", "name", "--scope", "repo", "--repo", repo], admin: false));
        Assert.Equal(0, Run(["config", "reset", "acme.one", "name"]));
        Assert.Equal(3 + 1, File.ReadAllLines(Path.Combine(temp, "audit.log")).Length);
    }

    [Fact]
    public void TheLogLevelNeedsElevationAKnownPluginAndALevelName()
    {
        AddConfigurable();

        Assert.Equal(1, Run(["log-level", "acme.one", "Debug"], admin: false));
        Assert.Equal(1, Run(["log-level", "acme.none", "Debug"]));
        Assert.Equal(1, Run(["log-level", "acme.one", "99"]));
        Assert.Equal(0, Run(["log-level", "acme.one", "Debug"]));
        Assert.Contains("\"logLevel\": \"Debug\"", File.ReadAllText(Path.Combine(Store, "settings.json")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("token", "hunter2")]
    [InlineData("count", "hunter2")]
    [InlineData("nothing", "hunter2")]
    public void ARefusedValueIsNotWrittenOrEchoed(string key, string value)
    {
        AddConfigurable();

        Assert.Equal(1, Run(["config", "set", "acme.one", key, value]));

        Assert.False(File.Exists(Path.Combine(Store, "settings.json")));
        Assert.DoesNotContain("hunter2", output.ToString() + error, StringComparison.Ordinal);
    }

    private void AddProvider(string name, string id)
    {
        AddPlugin("builtin", name, id);
        var file = Path.Combine(temp, "builtin", name, "plugin.xml");
        File.WriteAllText(file, File.ReadAllText(file)
            .Replace("SchemaVersion=\"1\"", "SchemaVersion=\"2\"")
            .Replace("</Assemblies>", $"<Contract File=\"K.dll\" Sha256=\"{new string('C', 64)}\" /></Assemblies>")
            .Replace("<DataEntries />", "<DataEntries /><Provides><Contract Id=\"acme.notes\" Version=\"1.0\" Assembly=\"K.dll\" /></Provides>"));
    }

    [Fact]
    public void TheFirstEnabledProviderKeepsItsContractUntilAnAdministratorRebinds()
    {
        AddProvider("One", "acme.one");
        AddProvider("Two", "acme.two");

        Assert.Equal(0, Run(["enable", "acme.two"]));
        Assert.Equal(0, Run(["enable", "acme.one"]));
        Assert.Equal("acme.two", PluginStore.Load(Store).ContractBindings["acme.notes"]);
        Assert.Contains("plugins bind acme.notes acme.one", error.ToString());
        Assert.Equal(0, Run(["list"]));
        Assert.Contains("provides=acme.notes", output.ToString());
        Assert.Contains("ContractTaken", output.ToString());

        Assert.Equal(1, Run(["bind", "acme.other", "acme.one"]));
        Assert.Equal(1, Run(["bind", "acme.notes", "acme.one"], admin: false));
        Assert.Equal(0, Run(["bind", "acme.notes", "acme.one"]));
        Assert.Equal("acme.one", PluginStore.Load(Store).ContractBindings["acme.notes"]);
    }

    private void AddUserPlugin() => AddPlugin(Path.Combine("store", "user"), "Fixture", "acme.fixture");

    private string Mode() => PolicyWriter.Read(Policy).GetValueOrDefault("acme.fixture", "none");

    [Theory]
    [InlineData("enable", "acme.fixture")]
    [InlineData("disable", "acme.fixture")]
    [InlineData("trust", "acme.fixture")]
    [InlineData("remove", "acme.fixture")]
    public void AChangeWithoutElevationWritesNothing(string verb, string id)
    {
        Assert.Equal(1, Run([verb, id], admin: false));
        Assert.False(Directory.Exists(temp));
    }

    [Fact]
    public void EnableDefaultsToRequestAndDisableDenies()
    {
        Assert.Equal(0, Run(["enable", "acme.fixture"]));
        Assert.Equal("request", Mode());
        Assert.Equal(0, Run(["enable", "acme.fixture", "--mode", "allow"]));
        Assert.Equal("allow", Mode());
        Assert.Equal(0, Run(["disable", "acme.fixture"]));
        Assert.Equal("deny", Mode());
    }

    [Theory]
    [InlineData("enable", "files")]
    [InlineData("nonsense", "x")]
    public void ACoreCategoryOrAnUnknownVerbIsRefused(string verb, string id)
    {
        Assert.NotEqual(0, Run([verb, id]));
        Assert.Empty(PolicyWriter.Read(Policy));
    }

    [Fact]
    public void TrustShowsThePluginAndStoresTheShownHashOnAYes()
    {
        AddUserPlugin();

        Assert.Equal(1, Run(["trust", "acme.fixture"], input: "n\n"));
        Assert.Empty(PluginStore.Load(Store).Trusted);
        Assert.Equal(0, Run(["trust", "acme.fixture"], input: "y\n"));

        var hash = PluginStore.Load(Store).Trusted["acme.fixture"];
        Assert.Contains(hash, output.ToString());
        Assert.Contains("a_tool", output.ToString());
    }

    [Fact]
    public void AnApprovalFromChatNeedsTheRightHash()
    {
        AddUserPlugin();

        Assert.Equal(1, Run(["trust", "acme.fixture", "--approved-in-chat", "--hash", "00"]));
        Assert.Empty(PluginStore.Load(Store).Trusted);
    }

    [Fact]
    public void RemoveForgetsTrustAndThePolicyEntry()
    {
        AddUserPlugin();
        Run(["trust", "acme.fixture"], input: "y\n");
        Run(["enable", "acme.fixture"]);

        Assert.Equal(0, Run(["remove", "acme.fixture"]));

        Assert.Empty(PluginStore.Load(Store).Trusted);
        Assert.Equal("none", Mode());
        Assert.True(Directory.Exists(Path.Combine(Store, "user", "Fixture")));
    }

    [Fact]
    public void ABuiltInPluginCannotBeRemoved()
    {
        AddPlugin("builtin", "Fixture", "acme.fixture");

        Assert.Equal(1, Run(["remove", "acme.fixture"]));
    }

    [Theory]
    [InlineData(@"relative\folder")]
    [InlineData(@"\\server\share")]
    public void ADevFolderMustBeAFullLocalPath(string folder)
    {
        Assert.Equal(1, Run(["dev", "add", folder]));
        Assert.Empty(PluginStore.Load(Store).DevFolders);
    }

    [Fact]
    public void DevFoldersAreAddedOnceAndRemoved()
    {
        var folder = Path.Combine(temp, "dev");
        Run(["dev", "add", folder]);
        Run(["dev", "add", folder]);
        Assert.Equal(folder, Assert.Single(PluginStore.Load(Store).DevFolders));

        Run(["dev", "remove", folder]);
        Assert.Empty(PluginStore.Load(Store).DevFolders);
    }

    [Fact]
    public void ListAsJsonNamesEachPluginWithItsModeAndTrust()
    {
        AddUserPlugin();

        Assert.Equal(0, Run(["list", "--json"], admin: false));

        using var doc = System.Text.Json.JsonDocument.Parse(output.ToString());
        var plugin = Assert.Single(doc.RootElement.GetProperty("plugins").EnumerateArray().ToList());
        Assert.Equal("acme.fixture", plugin.GetProperty("id").GetString());
        Assert.Equal("deny", plugin.GetProperty("mode").GetString());
        Assert.False(plugin.GetProperty("trusted").GetBoolean());
    }

    private void AddHostPlugin(string root, string name, string id, string requires)
    {
        var folder = Path.Combine(temp, root, name);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "plugin.xml"), $"""
            <Plugin xmlns="urn:aidevhelpers:plugin:1" SchemaVersion="4" Id="{id}" Name="{name}" DisplayNameKey="Plugin_Name"
                    Version="1.0.0" ApiVersion="1" Type="Other" IsIdeBased="false">
              <SupportedIdes />
              <Assemblies><Common File="C.dll" Sha256="{new string('A', 64)}" /><Core File="P.dll" Sha256="{new string('B', 64)}" /></Assemblies>
              <Tools />
              <DataEntries />
              <Requires>{requires}</Requires>
            </Plugin>
            """);
    }

    [Fact]
    public void ListAsJsonReportsSchemaFourAndTheHostContractsABuiltInRequires()
    {
        AddHostPlugin("builtin", "Host", "acme.host", """<Contract Id="aidevhelpers.elevation" Range="1.0" />""");
        Assert.Equal(0, Run(["enable", "acme.host"]));

        output.GetStringBuilder().Clear();
        Assert.Equal(0, Run(["list", "--json"], admin: false));

        using var doc = System.Text.Json.JsonDocument.Parse(output.ToString());
        var plugin = doc.RootElement.GetProperty("plugins").EnumerateArray().Single();
        Assert.Equal(4, plugin.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("aidevhelpers.elevation", Assert.Single(plugin.GetProperty("hostContracts").EnumerateArray()).GetString());
        // Nothing is offered yet, so the host refuses it, and says so rather than calling it a missing provider.
        var skipped = Assert.Single(doc.RootElement.GetProperty("skipped").EnumerateArray());
        Assert.Equal("HostContractNotImplemented", skipped.GetProperty("reason").GetString());
    }

    [Fact]
    public void ListAsJsonRefusesAUserPluginThatRequiresAHostContract()
    {
        var folder = Path.Combine(temp, "dev", "Guest");
        AddHostPlugin("dev", "Guest", "acme.guest", """<Contract Id="aidevhelpers.elevation" Range="1.0" />""");
        Assert.Equal(0, Run(["dev", "add", Path.Combine(temp, "dev")]));
        Assert.True(Directory.Exists(folder));
        Assert.Equal(0, Run(["enable", "acme.guest"]));

        output.GetStringBuilder().Clear();
        Assert.Equal(0, Run(["list", "--json"], admin: false));

        using var doc = System.Text.Json.JsonDocument.Parse(output.ToString());
        var skipped = doc.RootElement.GetProperty("skipped").EnumerateArray().Single(s => s.GetProperty("message").GetString()!.Contains("aidevhelpers.elevation"));
        Assert.Equal("HostContractNotForUserPlugins", skipped.GetProperty("reason").GetString());
    }

    [Fact]
    public void APluginKeepsTheFirstPublisherKeyItIsBoundTo()
    {
        var first = Convert.ToBase64String([.. Enumerable.Repeat((byte)1, 32)]);
        var second = Convert.ToBase64String([.. Enumerable.Repeat((byte)2, 32)]);

        Assert.Equal(1, Run(["publisher", "acme.fixture", "not-a-key"]));
        Assert.Equal(0, Run(["publisher", "acme.fixture", first]));
        Assert.Equal(1, Run(["publisher", "acme.fixture", second]));
        Assert.Equal(1, Run(["publisher", "acme.other", first], admin: false));
    }
}
