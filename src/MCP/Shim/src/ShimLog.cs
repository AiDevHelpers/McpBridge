using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using SperryDev.Logger.Configuration;

namespace AiDevHelpers.MCP.Shim;

/// <summary>
/// The shim's own log, written through SperryDev.Logger: which parent, client name and vault it chose, and when a token was loaded,
/// refreshed or refused. Tokens are never written. A token appears only as a fingerprint (the first 8 hex digits of its SHA-256).
/// Logging never throws, and the shim runs without it if the logger cannot start.
/// </summary>
public static class ShimLog
{
    private static ILogger? _logger;

    /// <summary>Starts the shim's log. Call once at startup; until then, and if it fails, messages are dropped.</summary>
    public static void Initialize()
    {
        try
        {
            _logger = AppLoggerFactory.Create("shim").CreateLogger("AiDevHelpers.MCP.Shim");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger = null;
        }
    }

    public static string Fingerprint(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))[..8];

    public static void Write(string message)
    {
        try
        {
            _logger?.LogInformation("{Message}", message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Logging must never stop the shim from relaying.
        }
    }
}
