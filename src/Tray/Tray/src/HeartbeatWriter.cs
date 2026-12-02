using System.IO;

namespace AiDevHelpers.Tray;

/// <summary>
/// Writes the heartbeat file the service reads: <c>%ProgramData%\AiDevHelpers\tray\&lt;sid&gt;\heartbeat</c>. The file's
/// timestamp is the beat. Call <see cref="Beat"/> from the UI thread, so a wedged UI stops the beat.
/// </summary>
public sealed class HeartbeatWriter(string root, string sid)
{
    public string Folder => Path.Combine(root, sid);

    public void Beat()
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, "heartbeat");
        File.WriteAllText(path, DateTime.UtcNow.ToString("O"));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
    }
}
