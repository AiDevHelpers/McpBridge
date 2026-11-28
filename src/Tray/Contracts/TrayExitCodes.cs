namespace AiDevHelpers.Tray.Contracts;

/// <summary>Exit codes the tray returns that the Host service reads.</summary>
public static class TrayExitCodes
{
    /// <summary>The tray exited because the crash guard tripped. The watchdog must not relaunch it.</summary>
    public const int CrashGuardTripped = 3;
}
