using System.Diagnostics;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

// A scratch folder for a test. Disposal removes it even when it holds junctions (which it removes as links, never by
// following them) and retries briefly while Windows still holds a handle on an entry.
internal sealed class TempTree : IDisposable
{
    public string Root { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sh-test-" + Guid.NewGuid().ToString("N"));

    public TempTree() => Directory.CreateDirectory(Root);

    public string Path(string rel) => System.IO.Path.Combine(Root, rel.Replace('/', System.IO.Path.DirectorySeparatorChar));

    public void Write(string rel, string text)
    {
        var path = Path(rel);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    // Creates a directory junction at rel that points at target. The target is created first so the link is valid.
    public void Junction(string rel, string target)
    {
        var link = Path(rel);
        var targetPath = Path(target);
        Directory.CreateDirectory(targetPath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(link)!);
        using var made = Process.Start("cmd", $"/c mklink /J \"{link}\" \"{targetPath}\"")!;
        made.WaitForExit();
        if (made.ExitCode != 0) throw new IOException($"mklink /J failed for {link}");
    }

    // Removes a junction's target from the tree, leaving the link dangling (the case the scanners must survive).
    public void RemoveTarget(string target) => Directory.Delete(Path(target));

    public void Dispose() => Remove(Root);

    private static void Remove(string root)
    {
        if (!Directory.Exists(root)) return;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Delete(root, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 40)
            {
                Thread.Sleep(25);
            }
            catch (UnauthorizedAccessException) when (attempt < 40)
            {
                Thread.Sleep(25);
            }
        }
    }
}
