using AiDevHelpers.ScriptHelper.Core;
using AiDevHelpers.Tray;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class SecretsViewModelTests
{
    private const string Canary = "canary-View-3318";

    private sealed class FakeHelper : ISecretsHelper
    {
        public List<(string[] Args, SecretsPayload Payload)> Calls { get; } = [];

        public SecretsReply Reply { get; set; } = new(true, "done");

        public Task<SecretsReply> RunAsync(string[] args, SecretsPayload payload, CancellationToken ct)
        {
            Calls.Add((args, payload));
            return Task.FromResult(Reply);
        }
    }

    private static SecretsIndex Index() => new(
        ProtectionMode.AclOnly, DateTime.UtcNow,
        [new SecretsIndexSecret("nuget-key", false)],
        [new SecretsIndexUse("p1", @"C:\repo", "nuget-key", "nuget.exe", ["push"], ["api.nuget.org"], "stdin", "HASH", false)],
        [], ["2026-01-01 secret-admin put secret=nuget‮key"]);

    [Fact]
    public void TheIndexIsShownWithItsStringsCleaned()
    {
        var model = new SecretsViewModel(new FakeHelper(), Index);

        Assert.Equal("nuget-key", Assert.Single(model.Secrets).Name);
        Assert.Equal("push", Assert.Single(model.Uses).Arguments);
        Assert.DoesNotContain('‮', Assert.Single(model.Audit));
    }

    [Fact]
    public async Task AValueGoesInThePayloadAndStaysNowhereInTheModel()
    {
        var helper = new FakeHelper();
        var model = new SecretsViewModel(helper, Index);

        Assert.True(await model.PutAsync("nuget-key", Canary, null));

        var (args, payload) = Assert.Single(helper.Calls);
        Assert.Equal(["put", "nuget-key"], args);
        Assert.Equal(Canary, payload.Value);
        Assert.DoesNotContain(Canary, model.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(model.Audit, l => l.Contains(Canary, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("bad name", "v")]
    [InlineData("ok", "")]
    public async Task ABadNameOrEmptyValueAsksForNoElevation(string name, string value)
    {
        var helper = new FakeHelper();

        Assert.False(await new SecretsViewModel(helper, Index).PutAsync(name, value, null));
        Assert.Empty(helper.Calls);
    }

    [Fact]
    public async Task ApproveSendsTheHashThatWasShown()
    {
        var helper = new FakeHelper();
        var model = new SecretsViewModel(helper, Index);

        await model.ApproveAsync(model.Uses[0], @"C:\Tools\nuget.exe");

        Assert.Equal(["approve", "p1", "HASH", @"C:\Tools\nuget.exe"], Assert.Single(helper.Calls).Args);
    }

    [Fact]
    public async Task AFailedReplyIsShown()
    {
        var model = new SecretsViewModel(new FakeHelper { Reply = new SecretsReply(false, "declined") }, Index);

        Assert.False(await model.RemoveAsync("nuget-key"));
        Assert.Contains("declined", model.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MigrateStoresThenRemovesThePlaintextEntry()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory("secrets-migrate-").FullName, "secrets.json");
        File.WriteAllText(file, "{\"Nuget:Key\":\"" + Canary + "\"}");
        var helper = new FakeHelper();
        var model = new SecretsViewModel(helper, Index);

        Assert.True(await model.MigrateAsync(file, "Nuget:Key", "nuget-key"));

        Assert.Equal(Canary, Assert.Single(helper.Calls).Payload.Value);
        Assert.DoesNotContain(Canary, File.ReadAllText(file), StringComparison.Ordinal);
    }
}
