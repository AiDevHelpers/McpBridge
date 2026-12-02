using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AiDevHelpers.Bridge;

/// <summary>
/// Lists running IDE instances from the manifests each one writes to
/// %ProgramData%\AiDevHelpers\vs-instances\&lt;pid&gt;.json (see <see cref="InstanceRegistry"/>).
/// Manifests for processes that have exited are removed.
/// </summary>
public static class VsInstanceRegistry
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The folder that holds one manifest per running instance: %ProgramData%\AiDevHelpers\vs-instances.</summary>
    public static string Directory =>
        Path.Combine(Environment.GetEnvironmentVariable("ProgramData") ?? @"C:\ProgramData", "AiDevHelpers", "vs-instances");

    /// <summary>The instances whose manifests exist and whose processes still run. Manifests for exited processes are deleted.</summary>
    public static IReadOnlyList<VsInstance> ListRunning() => ListRunning(Directory, IsRunning);

    /// <summary>
    /// The same listing over a given folder and process check. The tray and the tests use this to run without the real
    /// %ProgramData% folder or live processes.
    /// </summary>
    public static IReadOnlyList<VsInstance> ListRunning(string directory, Func<int, bool> isRunning)
    {
        var instances = new List<VsInstance>();
        if (!System.IO.Directory.Exists(directory))
        {
            return instances;
        }

        foreach (var file in System.IO.Directory.EnumerateFiles(directory, "*.json"))
        {
            var instance = TryRead(file);
            if (instance is null)
            {
                continue;
            }

            if (isRunning(instance.Pid))
            {
                instances.Add(instance);
            }
            else
            {
                TryDelete(file);
            }
        }

        return instances;
    }

    private static VsInstance? TryRead(string file)
    {
        try
        {
            return Parse(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Parses one manifest. Returns null when the JSON is malformed or a required field is missing.</summary>
    public static VsInstance? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<VsInstance>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The running instance whose solution is the given .sln, or null.</summary>
    public static VsInstance? FindBySolution(string solutionPath) =>
        ListRunning().FirstOrDefault(i => PathCompare.Same(i.SolutionPath, solutionPath));

    private static bool IsRunning(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (IOException)
        {
            // Locked by another reader; it will be removed on a later listing.
        }
    }
}

/// <summary>
/// One running IDE window, and the manifest it writes. Every field is required in the JSON.
/// <c>Ide</c> is "VisualStudio" or "VsCode"; SolutionPath is the .sln or, for VS Code, the workspace folder.
/// <c>LogRoots</c> lists the exthost folders a VS Code window reports; empty for Visual Studio.
/// </summary>
public sealed record VsInstance(
    [property: JsonRequired] int Pid,
    [property: JsonRequired] string PipeName,
    [property: JsonRequired] string? SolutionPath,
    [property: JsonRequired] DateTime UpdatedUtc,
    [property: JsonRequired] string Ide,
    [property: JsonRequired] IReadOnlyList<string> LogRoots,
    string? ExtensionVersion = null);
