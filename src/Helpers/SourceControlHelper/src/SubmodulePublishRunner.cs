namespace AiDevHelpers.Helpers.SourceControlHelper;

/// <summary>What a publish chain did: the steps that completed, the step that failed (if any), and its output.</summary>
public sealed record PublishReport(IReadOnlyList<PublishStep> Completed, PublishStep? Failed, string? FailureOutput)
{
    public bool Succeeded => Failed is null;
}

/// <summary>Runs a publish chain in order. The first failing step stops the chain; earlier steps stay done and are reported.</summary>
public static class SubmodulePublishRunner
{
    public static async Task<PublishReport> RunAsync(IGitRunner git, IReadOnlyList<PublishStep> steps, CancellationToken ct = default)
    {
        var completed = new List<PublishStep>();
        foreach (var step in steps)
        {
            var result = await git.RunAsync(step.Folder, step.Arguments, ct);
            if (!result.Ok)
            {
                return new PublishReport(completed, step, result.Output);
            }

            completed.Add(step);
        }

        return new PublishReport(completed, null, null);
    }
}
