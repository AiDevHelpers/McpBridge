using System.IO;
using System.Security;
using System.Text.Json;
using AiDevHelpers.Common.Logon;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class StartupChoiceTests : IDisposable
{
    private const string Sid = "S-1-5-21-1000";
    private static readonly (string Root, string Sub, string Name) TrayKey = ("HKU", $"{Sid}\\{LogonSettings.TrayAppKey}", LogonSettings.TrayValueName);

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "startup-choice-" + Guid.NewGuid().ToString("N"));

    public StartupChoiceTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private string Settings => Path.Combine(_folder, "settings.json");

    private string ReadStartup() =>
        JsonDocument.Parse(File.ReadAllText(Settings)).RootElement.GetProperty("startup").GetString()!;

    private sealed class MemoryRegistry : ILogonRegistry
    {
        public Dictionary<(string Root, string Sub, string Name), int> Values { get; } = [];

        public int Writes { get; private set; }

        public LogonRead Read(string root, string subKey, string valueName) =>
            Values.TryGetValue((root, subKey, valueName), out var v) ? new LogonRead(LogonReadKind.Dword, v) : new LogonRead(LogonReadKind.Absent);

        public void Write(string root, string subKey, string valueName, int value)
        {
            Writes++;
            Values[(root, subKey, valueName)] = value;
        }
    }

    private sealed class ThrowingRegistry(Exception error) : ILogonRegistry
    {
        public LogonRead Read(string root, string subKey, string valueName) => new(LogonReadKind.Absent);

        public void Write(string root, string subKey, string valueName, int value) => throw error;
    }

    private sealed class NoElevated : IElevatedRunner
    {
        public Task<ElevatedResult> RunAsync(string scriptPath, string[] args, CancellationToken ct) =>
            Task.FromResult(new ElevatedResult(0, "done"));
    }

    private static LogonToggles Toggles(ILogonRegistry registry, string? sid) =>
        new(registry, sid, new BrokerAtLogonWriter(new NoElevated()), () => false);

    [Fact]
    public void SignInWritesSignInAndTurnsTrayOn()
    {
        var registry = new MemoryRegistry();
        registry.Values[TrayKey] = 0;

        var result = StartupChoice.Apply(StartupMode.SignIn, Settings, Toggles(registry, Sid));

        Assert.True(result.Ok);
        Assert.Equal(1, registry.Values[TrayKey]);
        Assert.Equal("signin", ReadStartup());
    }

    [Theory]
    [InlineData(StartupMode.Open, "open")]
    [InlineData(StartupMode.Minimized, "minimized")]
    [InlineData(StartupMode.Tray, "tray")]
    public void OtherModesWriteTheirNameAndTurnTrayOff(StartupMode mode, string name)
    {
        var registry = new MemoryRegistry();
        registry.Values[TrayKey] = 1;

        var result = StartupChoice.Apply(mode, Settings, Toggles(registry, Sid));

        Assert.True(result.Ok);
        Assert.Equal(0, registry.Values[TrayKey]);
        Assert.Equal(name, ReadStartup());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void MissingSidSavesTheFileAndReportsFailureWithoutWritingTheRegistry(string? sid)
    {
        var registry = new MemoryRegistry();

        var result = StartupChoice.Apply(StartupMode.SignIn, Settings, Toggles(registry, sid));

        Assert.False(result.Ok);
        Assert.Equal("signin", ReadStartup());
        Assert.Equal(0, registry.Writes);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(SecurityException))]
    public void RegistryFailureIsReportedAndTheFileStillHoldsTheNewMode(Type errorType)
    {
        var error = (Exception)Activator.CreateInstance(errorType, "refused")!;

        var result = StartupChoice.Apply(StartupMode.SignIn, Settings, Toggles(new ThrowingRegistry(error), Sid));

        Assert.False(result.Ok);
        Assert.Equal("refused", result.Message);
        Assert.Equal("signin", ReadStartup());
    }

    [Fact]
    public void UnwritableSettingsPathSkipsTheRegistryWrite()
    {
        var blocker = Path.Combine(_folder, "not-a-folder");
        File.WriteAllText(blocker, "x");
        var registry = new MemoryRegistry();
        registry.Values[TrayKey] = 1;

        var result = StartupChoice.Apply(StartupMode.Open, Path.Combine(blocker, "settings.json"), Toggles(registry, Sid));

        Assert.False(result.Ok);
        Assert.Equal(1, registry.Values[TrayKey]);
        Assert.Equal(0, registry.Writes);
    }
}
