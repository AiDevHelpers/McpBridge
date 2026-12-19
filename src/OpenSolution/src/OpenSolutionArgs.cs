namespace AiDevHelpers.OpenSolution;

/// <summary>The parsed command line: a solution path and an edition (Normal or Insiders). Refused when either is missing or wrong.</summary>
public sealed record OpenSolutionArgs(bool Ok, string Solution, string Edition, string Reason)
{
    /// <summary>Parses <c>&lt;solution&gt; &lt;edition&gt;</c>. The edition is case-insensitive and returned as Normal or Insiders.</summary>
    public static OpenSolutionArgs Parse(IReadOnlyList<string> args)
    {
        if (args.Count != 2)
        {
            return new OpenSolutionArgs(false, string.Empty, string.Empty, AiDevHelpers.MCP.Core.Strings.Get("OpenSolutionUsage"));
        }

        var edition = args[1].Trim();
        if (string.Equals(edition, "Normal", StringComparison.OrdinalIgnoreCase))
        {
            edition = "Normal";
        }
        else if (string.Equals(edition, "Insiders", StringComparison.OrdinalIgnoreCase))
        {
            edition = "Insiders";
        }
        else
        {
            return new OpenSolutionArgs(false, string.Empty, string.Empty, AiDevHelpers.MCP.Core.Strings.Get("OpenSolutionEditionInvalid"));
        }

        return new OpenSolutionArgs(true, Path.GetFullPath(args[0]), edition, string.Empty);
    }
}
