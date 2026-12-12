using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class ExecutablePinnerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pinner-" + Guid.NewGuid().ToString("N"));
    private readonly WindowsExecutablePinner _pinner = new();

    public ExecutablePinnerTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string name, byte[] content)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static string SignedRuntimeFile() => typeof(object).Assembly.Location;

    [Fact]
    public void AHashPinChangesWithTheContentAndIsStableOtherwise()
    {
        var path = Write("a.exe", [1, 2, 3]);
        var first = _pinner.Pin(path, PinKind.Hash);

        Assert.StartsWith("sha256:", first);
        Assert.Equal(first, _pinner.Pin(path, PinKind.Hash));

        File.WriteAllBytes(path, [1, 2, 4]);
        Assert.NotEqual(first, _pinner.Pin(path, PinKind.Hash));
    }

    [Fact]
    public void AMissingOrRelativeFileCannotBePinned()
    {
        Assert.Null(_pinner.Pin(Path.Combine(_dir, "absent.exe"), PinKind.Hash));
        Assert.Null(_pinner.Pin("relative.exe", PinKind.Hash));
    }

    [Fact]
    public void AnUnsignedFileCannotBeSignerPinned()
    {
        var path = Write("unsigned.exe", [1, 2, 3, 4]);

        Assert.Null(_pinner.Pin(path, PinKind.Signer));
    }

    [Fact]
    public void ASignedFilePinsToItsPathAndPublisher()
    {
        var pin = _pinner.Pin(SignedRuntimeFile(), PinKind.Signer);

        Assert.NotNull(pin);
        Assert.StartsWith("signer:" + SignedRuntimeFile().ToLowerInvariant() + "|", pin);
        Assert.Contains("Microsoft", pin);
    }

    [Fact]
    public void ASignatureCopiedOntoAModifiedFileIsNotTrusted()
    {
        var original = File.ReadAllBytes(SignedRuntimeFile());
        original[original.Length / 3] ^= 0xFF;
        var path = Write("System.Private.CoreLib.dll", original);

        Assert.Null(_pinner.Pin(path, PinKind.Signer));
    }
}
