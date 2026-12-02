namespace AiDevHelpers.MCP.Core;

/// <summary>Settings for the code context index (configuration section "CodeIndex").</summary>
public sealed class CodeIndexOptions
{
    /// <summary>Where index databases live. Null or empty means %ProgramData%\AiDevHelpers\index.</summary>
    public string? IndexDirectory { get; set; }

    /// <summary>Files parsed on the first query of a solution that is not fully indexed yet, so the answer is quick; the rest follows on later calls.</summary>
    public int FirstQueryMaxFiles { get; set; } = 500;
}
