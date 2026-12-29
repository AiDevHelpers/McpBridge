namespace AiDevHelpers.Common;

/// <summary>Appends timestamped lines to an audit log, creating its folder if needed.</summary>
public static class AuditLog
{
    public static void Append(string path, DateTime utcNow, string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // A logged field may come from a request; without its control characters it cannot start a line of its own.
        var clean = string.Concat(line.Select(c => char.IsControl(c) ? ' ' : c));
        File.AppendAllText(path, $"{utcNow.ToUniversalTime():O} {clean}\n");
    }
}
