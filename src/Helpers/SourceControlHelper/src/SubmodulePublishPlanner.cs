namespace AiDevHelpers.Helpers.SourceControlHelper;

/// <summary>One git call in a publish chain: the folder it runs in and its arguments.</summary>
public sealed record PublishStep(string Folder, IReadOnlyList<string> Arguments);

/// <summary>Builds the ordered steps that publish one submodule's work: commit it, merge its work branch into its local wip, push wip, then commit the new pointer in the parent. Builds only; runs nothing.</summary>
public static class SubmodulePublishPlanner
{
    private static readonly string[] ForbiddenBranches = ["main", "dev"];

    public static IReadOnlyList<PublishStep> Plan(string submodulePath, string parentPath, string workBranch, string submoduleRelativePath, string message)
    {
        if (ForbiddenBranches.Contains(workBranch, StringComparer.Ordinal))
        {
            throw new ArgumentException($"Refusing to publish from '{workBranch}': the helper pushes wip only.", nameof(workBranch));
        }

        var steps = new List<PublishStep>
        {
            new(submodulePath, ["add", "-A"]),
            new(submodulePath, ["commit", "-m", message]),
        };

        if (!string.Equals(workBranch, "wip", StringComparison.Ordinal))
        {
            steps.Add(new(submodulePath, ["switch", "wip"]));
            steps.Add(new(submodulePath, ["merge", "--no-ff", "--no-edit", workBranch]));
        }

        steps.Add(new(submodulePath, ["push", "origin", "wip"]));
        steps.Add(new(parentPath, ["add", submoduleRelativePath]));
        steps.Add(new(parentPath, ["commit", "-m", $"Bump {submoduleRelativePath} to its pushed wip"]));
        return steps;
    }
}
