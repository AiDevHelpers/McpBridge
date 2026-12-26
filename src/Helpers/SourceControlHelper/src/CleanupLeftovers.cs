namespace AiDevHelpers.Helpers.SourceControlHelper;

/// <summary>Reads an <c>git ls-remote --heads origin</c> listing to find a branch left on a remote after cleanup.</summary>
public static class CleanupLeftovers
{
    /// <summary>True when the listing names <c>refs/heads/&lt;branch&gt;</c> exactly, not a longer branch that starts with it.</summary>
    public static bool HasRemoteBranch(string lsRemoteOutput, string branch)
    {
        var head = "refs/heads/" + branch;
        return lsRemoteOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(line => line.Split(['\t', ' '], StringSplitOptions.RemoveEmptyEntries).LastOrDefault() == head);
    }
}
