using System.Globalization;

namespace AiDevHelpers.Tray.Contracts;

public enum TrayVerb
{
    Quit,
    Started,
}

/// <summary>One message from the tray to the service: the verb, the user's SID, and the logon session id.</summary>
public sealed record TrayMessage(TrayVerb Verb, string Sid, int SessionId)
{
    /// <summary>The pipe name the Host listens on.</summary>
    public const string PipeName = "AiDevHelpers.Tray";

    /// <summary>One line: "verb sid sessionId".</summary>
    public static string Format(TrayVerb verb, string sid, int sessionId) =>
        $"{Word(verb)} {sid} {sessionId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The message, or null when the line is not a known verb with a SID and a session id.</summary>
    public static TrayMessage? Parse(string line)
    {
        var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !TryVerb(parts[0], out var verb) || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var session))
        {
            return null;
        }

        return new TrayMessage(verb, parts[1], session);
    }

    private static string Word(TrayVerb verb) => verb switch
    {
        TrayVerb.Quit => "quit",
        TrayVerb.Started => "started",
        _ => throw new ArgumentOutOfRangeException(nameof(verb)),
    };

    private static bool TryVerb(string word, out TrayVerb verb)
    {
        switch (word)
        {
            case "quit": verb = TrayVerb.Quit; return true;
            case "started": verb = TrayVerb.Started; return true;
            default: verb = default; return false;
        }
    }
}
