namespace AiDevHelpers.MCP.Core.ProviderConfig;

/// <summary>Why a config edit did not happen. Stable codes, returned to the caller.</summary>
internal static class ConfigFailure
{
    public const string InvalidJson = "invalid-json";
    public const string CommentsOrTrailingCommas = "comments-or-trailing-commas";
    public const string UnexpectedStructure = "unexpected-structure";
    public const string ChangedConcurrently = "changed-concurrently";
    public const string Locked = "locked";
    public const string VerifyFailed = "verify-failed";
    public const string NotInstalled = "not-installed";
    public const string Unsupported = "unsupported";
}

/// <summary>Outcome of one <see cref="JsonConfigEditor.Upsert"/> call.</summary>
internal sealed record EditOutcome(bool Ok, bool AlreadyConfigured, bool Created, string Message, string? FailureReason = null, string? BackupPath = null);

/// <summary>An AI client as found on this machine.</summary>
internal sealed record DetectedProvider(ProviderType Type, string DisplayName, string ConfigPath, bool IsInstalled);

/// <summary>Result of writing this server's entry into one client.</summary>
internal sealed record ConfigUpdateResult(
    ProviderType Provider,
    bool Success,
    bool WasAlreadyConfigured,
    string Message,
    string? ConfigPath,
    string? FailureReason);
