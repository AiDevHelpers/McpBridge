using AiDevHelpers.Common;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.Plugins.Loader;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using System.IO.Compression;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests;

/// <summary>A plugin id bound to a publisher key loads only when that key signed its manifest.</summary>
public sealed class PluginPublisherTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "plugin-sign-" + Guid.NewGuid().ToString("N"));
    private readonly Ed25519PrivateKeyParameters publisher = new(new SecureRandom());

    public void Dispose()
    {
        if (Directory.Exists(temp))
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private DiscoveredPlugin Plugin()
    {
        var root = Path.Combine(temp, "user");
        ZipFile.ExtractToDirectory(Path.Combine(AppContext.BaseDirectory, "compat", "Notes-1.0.0.zip"), Path.Combine(root, "Notes"));
        return Assert.Single(PluginDiscovery.Discover([new PluginRoot(root, PluginSource.User)], safeMode: false).Plugins);
    }

    private static void Sign(DiscoveredPlugin plugin, Ed25519PrivateKeyParameters key)
    {
        var bytes = File.ReadAllBytes(Path.Combine(plugin.Folder, "plugin.xml"));
        var signer = new Ed25519Signer();
        signer.Init(true, key);
        signer.BlockUpdate(bytes, 0, bytes.Length);
        File.WriteAllBytes(Path.Combine(plugin.Folder, "plugin.xml.sig"), signer.GenerateSignature());
    }

    private bool Trusted(DiscoveredPlugin plugin)
    {
        var store = new PluginStoreData(new Dictionary<string, string> { [plugin.Manifest.Id] = plugin.ManifestSha256 }, [])
        {
            PublisherKeys = new Dictionary<string, string> { [plugin.Manifest.Id] = Convert.ToBase64String(publisher.GeneratePublicKey().GetEncoded()) },
        };
        return new HostPluginTrust(_ => true, store).IsTrusted(plugin);
    }

    [Fact]
    public void TheBoundKeysSignatureIsAccepted()
    {
        var plugin = Plugin();
        Sign(plugin, publisher);

        Assert.True(Trusted(plugin));
    }

    [Fact]
    public void AnotherKeysSignatureIsRefused()
    {
        var plugin = Plugin();
        Sign(plugin, new Ed25519PrivateKeyParameters(new SecureRandom()));

        Assert.False(Trusted(plugin));
    }

    [Fact]
    public void ABoundPluginWithNoSignatureIsRefused() => Assert.False(Trusted(Plugin()));

    [Fact]
    public void AManifestChangedAfterSigningIsRefused()
    {
        var plugin = Plugin();
        Sign(plugin, publisher);
        File.AppendAllText(Path.Combine(plugin.Folder, "plugin.xml"), " ");

        Assert.False(Trusted(plugin));
    }
}
