using AiDevHelpers.ScriptHelper.Core;

namespace AiDevHelpers.Tray;

/// <summary>
/// The one broker session the tray uses. The logon check and the Services page share its gate and its decline, so a prompt
/// that is open is never asked twice at once.
/// </summary>
public static class TrayBroker
{
    private static readonly Lazy<BrokerSession> Shared = new(() => BrokerSession.ForInstall(AiDevHelpers.Core.ConfigRepository.FromEnvironment().ScriptHelper));

    public static BrokerSession Session => Shared.Value;
}
