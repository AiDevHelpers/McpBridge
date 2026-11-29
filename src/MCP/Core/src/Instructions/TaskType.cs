namespace AiDevHelpers.MCP.Core.Instructions;

/// <summary>The kind of work a request is for. Copied from TokenSaver's ContextHelper models, unchanged in value.</summary>
public enum TaskType
{
    Code,
    Debug,
    Planning,
    Review,
    Explain,
    Refactor,
    Test,
    General
}
