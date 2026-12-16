using System.Text;
using System.Text.Json;
using Xunit;

namespace AiDevHelpers.MCP.Http.Tests;

public sealed class ClientTokenStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mcp-token-store-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    public ClientTokenStoreTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private string StorePath => Path.Combine(_folder, "clients.json");

    private ClientTokenStore Open(IStoreProtector? protector = null) =>
        new(StorePath, protector ?? new PassThroughProtector(), () => _now);

    private const string Client = "claude-desktop";
    private const string Resource = "http://127.0.0.1:5058/mcp";

    [Fact]
    public void IssuedTokenVerifies()
    {
        var store = Open();

        var issued = store.Issue(Client, Resource);

        Assert.True(store.TryVerifyAccess(issued.AccessToken, out var grant));
        Assert.Equal(Client, grant!.ClientId);
        Assert.Equal(Resource, grant.Resource);
    }

    [Fact]
    public void TokenStoredAsHashOnly()
    {
        var store = Open();

        var issued = store.Issue(Client, Resource);

        var file = File.ReadAllText(StorePath);
        Assert.DoesNotContain(issued.AccessToken, file);
        Assert.DoesNotContain(issued.RefreshToken, file);
    }

    [Fact]
    public void ExpiredAccessRejected()
    {
        var store = Open();
        var issued = store.Issue(Client, Resource);

        _now = _now.Add(TimeSpan.FromHours(1)).AddSeconds(1);

        Assert.False(store.TryVerifyAccess(issued.AccessToken, out _));
    }

    [Fact]
    public void RefreshRotatesAndOldRefreshFails()
    {
        var store = Open();
        var first = store.Issue(Client, Resource);

        var second = store.Refresh(first.RefreshToken);

        Assert.NotNull(second);
        Assert.NotEqual(first.RefreshToken, second!.RefreshToken);
        Assert.True(store.TryVerifyAccess(second.AccessToken, out _));
        Assert.Null(store.Refresh(first.RefreshToken)); // the old one is spent
    }

    [Fact]
    public void ReplayedRefreshRevokesGrant()
    {
        var store = Open();
        var first = store.Issue(Client, Resource);
        var second = store.Refresh(first.RefreshToken);

        Assert.Null(store.Refresh(first.RefreshToken)); // replay of a spent token

        Assert.Null(store.Refresh(second!.RefreshToken));
        Assert.False(store.TryVerifyAccess(second.AccessToken, out _));
    }

    [Fact]
    public async Task A_store_file_briefly_held_by_a_reader_is_still_saved()
    {
        var store = Open();
        var first = store.Issue(Client, Resource);

        // Windows will not replace a file another handle has open without delete sharing, so the save must wait for it.
        var reader = new FileStream(StorePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(async () =>
        {
            await Task.Delay(300);
            reader.Dispose();
        });

        var second = store.Refresh(first.RefreshToken);
        await release;

        Assert.NotNull(second);
        Assert.True(Open().TryVerifyAccess(second!.AccessToken, out _));
    }

    [Fact]
    public void RevokeRemovesTokens()
    {
        var store = Open();
        var issued = store.Issue(Client, Resource);

        store.Revoke(issued.GrantId);

        Assert.False(store.TryVerifyAccess(issued.AccessToken, out _));
        Assert.Null(store.Refresh(issued.RefreshToken));
        Assert.DoesNotContain(issued.AccessToken, File.ReadAllText(StorePath));
    }

    [Fact]
    public void StoreFileIsDpapiProtected()
    {
        var store = Open(new DpapiStoreProtector());
        var issued = store.Issue(Client, Resource);

        var raw = File.ReadAllBytes(StorePath);

        Assert.ThrowsAny<JsonException>(() => JsonDocument.Parse(raw));
        var clear = new DpapiStoreProtector().Unprotect(raw);
        Assert.Contains(Client, Encoding.UTF8.GetString(clear));
        Assert.True(Open(new DpapiStoreProtector()).TryVerifyAccess(issued.AccessToken, out _));
    }

    [Fact]
    public void StoreFileHasNoPlaintextSecret()
    {
        var store = Open(new DpapiStoreProtector());
        var issued = store.Issue(Client, Resource);

        var raw = File.ReadAllBytes(StorePath);

        Assert.DoesNotContain(Encoding.UTF8.GetBytes(issued.AccessToken), raw);
        Assert.DoesNotContain(Encoding.UTF8.GetBytes(issued.RefreshToken), raw);
    }
}

/// <summary>Test double: stores bytes unchanged so the file can be read as text.</summary>
internal sealed class PassThroughProtector : IStoreProtector
{
    public byte[] Protect(byte[] data) => data;

    public byte[] Unprotect(byte[] data) => data;
}
