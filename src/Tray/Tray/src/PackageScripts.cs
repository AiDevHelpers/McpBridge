namespace AiDevHelpers.Tray;

/// <summary>
/// Script names as the installed package holds them: at its root, next to the manifest (installer/package.elevated.json). scripthelper runs only a
/// script whose path matches the manifest entry, so the names here and there must agree.
/// </summary>
public static class PackageScripts
{
    public const string ServiceInstall = "service-install.ps1";
    public const string ServiceUninstall = "service-uninstall.ps1";
    public const string SmsUninstall = "sms-uninstall.ps1";
    public const string ServiceReinstall = "service-reinstall.ps1";
    public const string StopBroker = "stop-broker.ps1";
    public const string SetBrokerAtLogon = "set-broker-at-logon.ps1";
}
