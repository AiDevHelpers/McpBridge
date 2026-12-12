using AiDevHelpers.Data.Core;
using AiDevHelpers.Data.Database.Sqlite;

namespace AiDevHelpers.MCP.Core.Semantic;

/// <summary>
/// Holds the semantic index for the MCP host: creates the database on first use (so a bad path fails the tool
/// call, not the server start) and carries the pause flag that index_pause sets.
/// </summary>
public sealed class SemanticIndexRuntime(DatabaseInitializer initializer, SemanticIndexService service)
{
    private readonly Lazy<Task> _ready = new(() => initializer.InitializeAsync(), LazyThreadSafetyMode.ExecutionAndPublication);

    private volatile bool _paused;

    public SemanticIndexService Service => service;

    public bool Paused => _paused;

    public void SetPaused(bool paused) => _paused = paused;

    public Task EnsureReadyAsync() => _ready.Value;
}
