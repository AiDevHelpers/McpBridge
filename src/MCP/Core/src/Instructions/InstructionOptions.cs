namespace AiDevHelpers.MCP.Core.Instructions;

/// <summary>Per-workspace switches for the instruction store. Defaults match AiDevHelpers's shipped defaults.</summary>
public sealed record InstructionOptions(
    bool OptimizeInstructions = true,
    bool AutoSplitOversized = true,
    bool CombineForClaudeCode = false);

/// <summary>Supplies the switches for a workspace. The default source returns the defaults until a settings source exists.</summary>
public interface IInstructionOptionsSource
{
    InstructionOptions Get(string workspaceRoot);
}

/// <summary>Returns the defaults for every workspace.</summary>
public sealed class DefaultInstructionOptionsSource : IInstructionOptionsSource
{
    public InstructionOptions Get(string workspaceRoot) => new();
}
