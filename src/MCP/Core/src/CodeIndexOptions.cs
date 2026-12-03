namespace AiDevHelpers.MCP.Core;

/// <summary>Settings for the code context index (configuration section "CodeIndex").</summary>
public sealed class CodeIndexOptions
{
    /// <summary>Where index databases live. Null or empty means %ProgramData%\AiDevHelpers\index.</summary>
    public string? IndexDirectory { get; set; }

    /// <summary>Folders scanned for .sln and .slnx files, indexed in the background and watched for changes. Empty means no background indexing: a solution is indexed on its first query.</summary>
    public string[] Roots { get; set; } = [];

    /// <summary>Quiet time after the last file change before re-indexing starts.</summary>
    public int DebounceMilliseconds { get; set; } = 1000;

    /// <summary>Files parsed on the first query of a solution that is not fully indexed yet, so the answer is quick; the rest follows on later calls.</summary>
    public int FirstQueryMaxFiles { get; set; } = 500;

    /// <summary>Use the compiler's documentation comment IDs from a Visual Studio instance that has the solution open, instead of keys built from syntax. Falls back by itself when no instance has it open.</summary>
    public bool UseBridgeKeys { get; set; } = true;

    /// <summary>The ref a worktree's changes are measured against. Null or empty picks the first that exists of origin/HEAD, main, master, wip.</summary>
    public string? BaseRef { get; set; }

    /// <summary>Per-repository base refs: the repository folder (or any folder under it) to its ref. Wins over <see cref="BaseRef"/>.</summary>
    public Dictionary<string, string> BaseRefs { get; set; } = [];
}
