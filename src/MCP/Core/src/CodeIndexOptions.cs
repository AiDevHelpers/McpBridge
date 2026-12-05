using AiDevHelpers.Helpers.CodeIndexHelper;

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

    /// <summary>Index the unsaved text of files open in Visual Studio or VS Code (pulled through the bridge before a query), so answers match what is being edited. With no IDE open, the index stays on disk content.</summary>
    public bool UseEditorBuffers { get; set; } = true;

    /// <summary>
    /// Local model that may release an ambiguous secret candidate (a value under a name like "token", or a high-entropy string) as not a secret.
    /// An http URL on a literal loopback IP, for example http://127.0.0.1:11434 (Ollama). Empty means no model: every ambiguous candidate stays redacted.
    /// A hostname or a non-loopback address is refused and the model is not used.
    /// </summary>
    public string? TriageEndpoint { get; set; }

    /// <summary>Model name sent to <see cref="TriageEndpoint"/>.</summary>
    public string? TriageModel { get; set; }

    /// <summary>How long one triage question may take before it counts as unknown (and the candidate stays redacted).</summary>
    public int TriageTimeoutMilliseconds { get; set; } = 10000;

    private ISecretTriage? _triage;
    private bool _triageCreated;

    /// <summary>The triage the settings describe, created once so its answers stay cached. Null when none is configured or the endpoint is refused.</summary>
    internal ISecretTriage? Triage()
    {
        lock (this)
        {
            if (!_triageCreated)
            {
                _triage = LocalModelTriage.TryCreate(TriageEndpoint, TriageModel, out _, timeout: TimeSpan.FromMilliseconds(Math.Max(100, TriageTimeoutMilliseconds)));
                _triageCreated = true;
            }

            return _triage;
        }
    }

    /// <summary>The ref a worktree's changes are measured against. Null or empty picks the first that exists of origin/HEAD, main, master, wip.</summary>
    public string? BaseRef { get; set; }

    /// <summary>Per-repository base refs: the repository folder (or any folder under it) to its ref. Wins over <see cref="BaseRef"/>.</summary>
    public Dictionary<string, string> BaseRefs { get; set; } = [];
}
