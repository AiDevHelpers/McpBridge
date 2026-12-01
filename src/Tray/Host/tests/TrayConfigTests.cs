using Microsoft.Extensions.Configuration;
using Xunit;

namespace AiDevHelpers.Host.Tests;

public sealed class TrayConfigTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value)).Build();

    [Fact]
    public void TrayExe_DefaultsBesideHostExe()
    {
        var exe = TrayConfig.ResolveTrayExe(Config(), @"C:\Program Files\AiDevHelpers\");

        Assert.Equal(Path.Combine(@"C:\Program Files\AiDevHelpers\", "AiDevHelpers.Tray.exe"), exe);
    }

    [Fact]
    public void TrayExe_SettingOverrides()
    {
        var exe = TrayConfig.ResolveTrayExe(Config(("Tray:Exe", @"D:\tray\AiDevHelpers.Tray.exe")), @"C:\Program Files\AiDevHelpers\");

        Assert.Equal(@"D:\tray\AiDevHelpers.Tray.exe", exe);
    }

    [Fact]
    public void TrayExe_BlankSettingFallsBackToDefault()
    {
        var exe = TrayConfig.ResolveTrayExe(Config(("Tray:Exe", "  ")), @"C:\Program Files\AiDevHelpers\");

        Assert.Equal(Path.Combine(@"C:\Program Files\AiDevHelpers\", "AiDevHelpers.Tray.exe"), exe);
    }
}
