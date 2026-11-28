using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class RunAtLoginTests
{
    private const string TrayPath = @"C:\Program Files\AiDevHelpers\AiDevHelpers.Tray.exe";

    private sealed class FakeRunKey : IRunKey
    {
        public string? Value { get; private set; }

        public int DeleteCalls { get; private set; }

        public string? Get() => Value;

        public void Set(string value) => Value = value;

        public void Delete()
        {
            DeleteCalls++;
            Value = null;
        }
    }

    [Fact]
    public void EnableWritesQuotedTrayPath()
    {
        var key = new FakeRunKey();

        new RunAtLogin(key, TrayPath).Enable();

        Assert.Equal("\"" + TrayPath + "\"", key.Value);
    }

    [Fact]
    public void DisableRemovesValue()
    {
        var key = new FakeRunKey();
        var runAtLogin = new RunAtLogin(key, TrayPath);
        runAtLogin.Enable();

        runAtLogin.Disable();

        Assert.Null(key.Value);
    }

    [Fact]
    public void StateReflectsValue()
    {
        var key = new FakeRunKey();
        var runAtLogin = new RunAtLogin(key, TrayPath);
        Assert.False(runAtLogin.IsEnabled);

        runAtLogin.Enable();
        Assert.True(runAtLogin.IsEnabled);

        // A stale or different path is not "on".
        key.Set("\"C:\\old\\AiDevHelpers.Tray.exe\"");
        Assert.False(runAtLogin.IsEnabled);
    }

    [Fact]
    public void EnableOverwritesStaleValue()
    {
        var key = new FakeRunKey();
        key.Set("\"C:\\old\\AiDevHelpers.Tray.exe\"");

        new RunAtLogin(key, TrayPath).Enable();

        Assert.Equal("\"" + TrayPath + "\"", key.Value);
    }

    [Fact]
    public void DisableWhenAbsentIsNoOp()
    {
        var key = new FakeRunKey();

        new RunAtLogin(key, TrayPath).Disable();

        Assert.Null(key.Value);
        Assert.Equal(0, key.DeleteCalls);
    }
}
