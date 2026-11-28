using System.Text.Json;
using AiDevHelpers.Tray.Contracts;

namespace AiDevHelpers.Host;

/// <summary>
/// Records that a user quit the tray in a session, so the watchdog does not relaunch it there. One record per user SID:
/// <c>{"session": n}</c> in a file named for the SID. The service writes these; a standard user never does.
/// A record ends when its user starts the tray again, or when its session is no longer logged on.
/// </summary>
public sealed class TrayQuitStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };
    private readonly string _dir;

    public TrayQuitStore(string dir) => _dir = dir;

    /// <summary>Records a quit for this user in this session.</summary>
    public void Quit(string sid, uint session)
    {
        Directory.CreateDirectory(_dir);
        var path = PathFor(sid);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new Record(session), Options));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>True when this user quit the tray in this session and has not started it since.</summary>
    public bool IsQuit(string sid, uint session)
    {
        var record = Read(sid);
        return record is not null && record.Session == session;
    }

    /// <summary>Ends a user's quit: they started the tray again.</summary>
    public void Clear(string sid)
    {
        var path = PathFor(sid);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>Ends every quit in a session that is no longer logged on.</summary>
    public void ForgetSessionsNotIn(IEnumerable<uint> loggedOn)
    {
        if (!Directory.Exists(_dir))
        {
            return;
        }

        var keep = loggedOn.ToHashSet();
        foreach (var file in Directory.EnumerateFiles(_dir, "*.json"))
        {
            var record = ReadFile(file);
            if (record is null || !keep.Contains(record.Session))
            {
                File.Delete(file);
            }
        }
    }

    private Record? Read(string sid) => ReadFile(PathFor(sid));

    private static Record? ReadFile(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Record>(File.ReadAllText(path), Options) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string PathFor(string sid) => Path.Combine(_dir, SafeName(sid) + ".json");

    // A SID is only letters, digits and dashes; anything else would be a path trick, so it is refused.
    private static string SafeName(string sid)
    {
        if (sid.Length == 0 || !sid.All(c => char.IsLetterOrDigit(c) || c == '-'))
        {
            throw new ArgumentException("Not a SID.", nameof(sid));
        }

        return sid;
    }

    internal sealed record Record(uint Session);
}

/// <summary>Applies one pipe message from the tray. The caller's SID and session come from the pipe, never from the message.</summary>
public static class TrayPipeHandler
{
    public static void Handle(TrayQuitStore store, string line, string callerSid, uint callerSession)
    {
        var message = TrayMessage.Parse(line);
        if (message is null)
        {
            return;
        }

        switch (message.Verb)
        {
            case TrayVerb.Quit:
                store.Quit(callerSid, callerSession);
                break;
            case TrayVerb.Started:
                store.Clear(callerSid);
                break;
        }
    }
}
