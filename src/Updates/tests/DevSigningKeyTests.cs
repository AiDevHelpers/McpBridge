using AiDevHelpers.Updates;
using Xunit;

namespace AiDevHelpers.Updates.Tests;

public sealed class DevSigningKeyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "adh-devkey-" + Guid.NewGuid().ToString("N"));

    public DevSigningKeyTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void MissingFileGivesNoKey()
    {
        Assert.Null(DevSigningKey.Load(Path.Combine(_dir, "dev-public.key")));
    }

    [Fact]
    public void LoadsTheBase64RawPublicKey()
    {
        byte[] raw = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        string path = Path.Combine(_dir, "dev-public.key");
        File.WriteAllText(path, Convert.ToBase64String(raw) + "\n");

        PackageSigningKey? key = DevSigningKey.Load(path);

        Assert.NotNull(key);
        Assert.True(key!.Active);
        Assert.Equal(raw, key.PublicKey);
    }

    [Fact]
    public void RejectsAKeyThatIsNotThirtyTwoBytes()
    {
        string path = Path.Combine(_dir, "dev-public.key");
        File.WriteAllText(path, Convert.ToBase64String(new byte[16]));

        Assert.Throws<InvalidDataException>(() => DevSigningKey.Load(path));
    }
}
