using System.Text.RegularExpressions;

namespace AiDevHelpers.ScriptHelper.Core;

public enum SecretRunOutcome
{
    Ran,
    Denied,
    NotFound,
    Failed,
}

/// <param name="Source">Where the value came from, or null if it was never read.</param>
public sealed record SecretRunResult(SecretRunOutcome Outcome, string Reason, int ExitCode, string StdOut, string StdErr, bool TimedOut, string? Source);

/// <summary>
/// Runs one approved use of a secret: authorize, read the value, hand it to the child by stdin or an environment variable (never an
/// argument), then scrub everything that comes back before it is cut or returned, including on the timeout and failure paths.
/// A use that is not covered by an approval asks <paramref name="ask"/>; no answer or "no" is a denial, and a "yes" is for this run only.
/// </summary>
public sealed partial class SecretUseRunner(SecretUseAuthorizer authorizer, SecretResolver resolver, IChildLauncher launcher, Func<SecretUseRequest, bool> ask)
{
    [GeneratedRegex("\\{\\{secret:([A-Za-z0-9._-]+)\\}\\}")]
    private static partial Regex Placeholder();

    /// <param name="stdinTemplate">Text for the child's stdin, where <c>{{secret:NAME}}</c> is replaced by the value. Defaults to the value alone for stdin delivery; must be null or free of placeholders for environment delivery.</param>
    public SecretRunResult Run(SecretUseRequest request, string? stdinTemplate, TimeSpan timeout, string? workingDirectory = null)
    {
        var decision = authorizer.Authorize(request);
        if (decision.Kind == SecretUseKind.Deny)
            return Refused(SecretRunOutcome.Denied, decision.Reason);

        if (decision.Kind == SecretUseKind.Ask && !AskOnce(request))
            return Refused(SecretRunOutcome.Denied, "the use was not approved");

        var isStdin = request.Delivery == "stdin";
        var template = isStdin ? stdinTemplate ?? "{{secret:" + request.Secret + "}}" : stdinTemplate;
        if (template is not null && Placeholder().Matches(template).Any(m => !string.Equals(m.Groups[1].Value, request.Secret, StringComparison.Ordinal) || !isStdin))
            return Refused(SecretRunOutcome.Denied, "the input may only name the one secret of this use, and only for stdin delivery");

        ResolvedSecret? secret;
        try
        {
            secret = resolver.Resolve(request.Secret);
        }
        catch (VaultException ex)
        {
            return Refused(SecretRunOutcome.NotFound, ex.Message);
        }

        if (secret is null)
            return Refused(SecretRunOutcome.NotFound, $"no secret named '{request.Secret}' in user secrets or the vault");

        var scrubber = new SecretScrubber([secret.Value]);
        try
        {
            var stdin = template is null ? null : Placeholder().Replace(template, _ => secret.Value);
            var environment = isStdin ? null : new Dictionary<string, string> { [request.Delivery[4..]] = secret.Value };
            var child = launcher.Run(request.ExecutablePath, request.Args, workingDirectory, stdin, timeout, environment);
            return new SecretRunResult(SecretRunOutcome.Ran, "ran", child.ExitCode, Cut(scrubber.Scrub(child.StdOut)), Cut(scrubber.Scrub(child.StdErr)), child.TimedOut, secret.Source);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException)
        {
            return new SecretRunResult(SecretRunOutcome.Failed, scrubber.Scrub(ex.Message), -1, string.Empty, string.Empty, false, secret.Source);
        }
    }

    private bool AskOnce(SecretUseRequest request)
    {
        try
        {
            return ask(request);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string Cut(string text) => text.Length <= DeElevatedLauncher.MaxOutputChars ? text : text[..DeElevatedLauncher.MaxOutputChars];

    private static SecretRunResult Refused(SecretRunOutcome outcome, string reason) => new(outcome, reason, -1, string.Empty, string.Empty, false, null);
}
