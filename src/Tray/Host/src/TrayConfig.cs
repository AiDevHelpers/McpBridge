using Microsoft.Extensions.Configuration;

namespace AiDevHelpers.Host;

/// <summary>Where the watchdog finds the tray exe: the <c>Tray:Exe</c> setting, else the tray beside the Host exe.</summary>
public static class TrayConfig
{
    public const string TrayExeName = "AiDevHelpers.Tray.exe";

    public static string ResolveTrayExe(IConfiguration configuration, string hostFolder)
    {
        var setting = configuration["Tray:Exe"];
        return string.IsNullOrWhiteSpace(setting) ? Path.Combine(hostFolder, TrayExeName) : setting.Trim();
    }
}
