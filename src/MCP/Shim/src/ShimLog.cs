using System.Security.Cryptography;
using System.Text;

namespace AiDevHelpers.MCP.Shim;

/// <summary>
/// The shim's own log: which parent, client name and vault it chose, and when a token was loaded, refreshed or refused. Tokens are never
/// written. A token appears only as a fingerprint (the first 8 hex digits of its SHA-256), enough to tell two tokens apart.
/// The file is kept under the shim folder and rolled to shim.log.old past 1 MB. Logging never throws.
/// </summary>
public static class ShimLog
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly object Gate = new();

    public static string DefaultPath =>
        System.IO.Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? System.IO.Path.GetTempPath(), "AiDevHelpers", "shim", "shim.log");

    /// <summary>The path written to. Tests point it at a temp file.</summary>
    public static string Path { get; set; } = DefaultPath;

    public static string Fingerprint(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))[..8];

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var file = Path;
                var folder = System.IO.Path.GetDirectoryName(file);
                if (folder is not null)
                {
                    Directory.CreateDirectory(folder);
                }

                if (File.Exists(file) && new FileInfo(file).Length > MaxBytes)
                {
                    File.Move(file, file + ".old", overwrite: true);
                }

                File.AppendAllText(file, $"{DateTime.UtcNow:O} pid={Environment.ProcessId} {message}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Logging must never stop the shim from relaying.
        }
    }
}
