using System.Diagnostics;
using Newtonsoft.Json;

namespace AiDevHelpers.Helpers.RoslynHelper;

/// <summary>One helper process's entry in the manifest folder: <c>{"pid","pipeName","solutionPath","framework"}</c>.</summary>
public sealed record Manifest(
    [property: JsonProperty("pid")] int Pid,
    [property: JsonProperty("pipeName")] string PipeName,
    [property: JsonProperty("solutionPath")] string SolutionPath,
    [property: JsonProperty("framework")] string? RawFramework = null)
{
    // Newtonsoft passes null for a missing constructor argument (it ignores C# defaults), so the fallback lives here.
    [JsonIgnore]
    public string Framework => RawFramework ?? "net10";
}

/// <summary>Writes, reads and removes <c>&lt;pid&gt;.json</c> manifests in the helper folder.</summary>
public static class ManifestWriter
{
    /// <summary>Writes the manifest atomically: a temp file in the same folder, then a move over the target.</summary>
    public static void Write(string folder, int pid, string pipeName, string solutionPath, string framework = "net10")
    {
        Directory.CreateDirectory(folder);
        var target = PathFor(folder, pid);
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var json = JsonConvert.SerializeObject(new Manifest(pid, pipeName, solutionPath, framework), Formatting.Indented);
        File.WriteAllText(temp, json);
#if NETFRAMEWORK
        // .NET Framework's File.Move has no overwrite flag; the target is removed first.
        if (File.Exists(target))
        {
            File.Delete(target);
        }

        File.Move(temp, target);
#else
        File.Move(temp, target, overwrite: true);
#endif
    }

    /// <summary>Returns the manifest, or null when it is missing, unreadable, or its process is not running.</summary>
    public static Manifest? Read(string folder, int pid)
    {
        var target = PathFor(folder, pid);
        if (!File.Exists(target) || !IsRunning(pid))
        {
            return null;
        }

        try
        {
            return JsonConvert.DeserializeObject<Manifest>(File.ReadAllText(target));
        }
        catch (IOException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Deletes the manifest. A missing file is not an error.</summary>
    public static void Remove(string folder, int pid)
    {
        var target = PathFor(folder, pid);
        if (File.Exists(target))
        {
            File.Delete(target);
        }
    }

    /// <summary>
    /// Deletes every <c>&lt;pid&gt;.json</c> whose process is no longer running. A helper that was killed does not run its
    /// exit handlers, so its manifest is left behind; a new helper calls this at start. Returns how many were removed.
    /// </summary>
    public static int RemoveStale(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        var removed = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(file), out var pid) || IsRunning(pid))
            {
                continue;
            }

            File.Delete(file);
            removed++;
        }

        return removed;
    }

    private static string PathFor(string folder, int pid) => Path.Combine(folder, $"{pid}.json");

    private static bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
