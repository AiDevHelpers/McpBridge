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
public sealed partial class SecretUseRunner(SecretUseAuthorizer authorizer, SecretResolver resolver, IChildLauncher launcher, Func<SecretUseRequest, bool> ask, Action<string>? audit = null, Func<string, string>? redact = null)
{
    [GeneratedRegex("\\{\\{secret:([A-Za-z0-9._-]+)\\}\\}")]
    private static partial Regex Placeholder();

    /// <param name="stdinTemplate">Text for the child's stdin, where <c>{{secret:NAME}}</c> is replaced by the value. Defaults to the value alone for stdin delivery; must be null or free of placeholders for environment delivery.</param>
    public SecretRunResult Run(SecretUseRequest request, string? stdinTemplate, TimeSpan timeout, string? workingDirectory = null)
    {
        // Held from before the pin is checked until the program has run, so the file that was checked is the file that starts.
        using var held = Hold(request.ExecutablePath);
        var decision = authorizer.Authorize(request);
        if (decision.Kind == SecretUseKind.Deny)
            return Refused(request, decision, "denied", SecretRunOutcome.Denied, decision.Reason);

        var decisionWord = "allowed";
        if (decision.Kind == SecretUseKind.Ask)
        {
            if (!AskOnce(request))
                return Refused(request, decision, "ask-denied", SecretRunOutcome.Denied, "the use was not approved");

            decisionWord = "ask-allowed-once";
        }

        var isStdin = request.Delivery == "stdin";
        var template = isStdin ? stdinTemplate ?? "{{secret:" + request.Secret + "}}" : stdinTemplate;
        if (template is not null && Placeholder().Matches(template).Any(m => !string.Equals(m.Groups[1].Value, request.Secret, StringComparison.Ordinal) || !isStdin))
            return Refused(request, decision, "denied", SecretRunOutcome.Denied, "the input may only name the one secret of this use, and only for stdin delivery");

        ResolvedSecret? secret;
        try
        {
            secret = resolver.Resolve(request.Secret);
        }
        catch (Exception ex) when (ex is VaultException or IOException or UnauthorizedAccessException)
        {
            return Refused(request, decision, "not-found", SecretRunOutcome.NotFound, ex.Message);
        }

        if (secret is null)
            return Refused(request, decision, "not-found", SecretRunOutcome.NotFound, $"no secret named '{request.Secret}' in user secrets or the vault");

        var scrubber = new SecretScrubber([secret.Value]);
        try
        {
            var stdin = template is null ? null : Placeholder().Replace(template, _ => secret.Value);
            var environment = isStdin ? null : new Dictionary<string, string> { [request.Delivery[4..]] = secret.Value };
            var child = launcher.Run(request.ExecutablePath, request.Args, workingDirectory, stdin, timeout, environment);
            Log(request, decision, decisionWord, scrubber, $"source={secret.Source} exit={child.ExitCode}{(child.TimedOut ? " timed-out" : string.Empty)}");
            return new SecretRunResult(SecretRunOutcome.Ran, "ran", child.ExitCode, Cut(Clean(scrubber, child.StdOut)), Cut(Clean(scrubber, child.StdErr)), child.TimedOut, secret.Source);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            var reason = scrubber.Scrub(ex.Message);
            Log(request, decision, "failed", scrubber, $"source={secret.Source} reason={reason}");
            return new SecretRunResult(SecretRunOutcome.Failed, reason, -1, string.Empty, string.Empty, false, secret.Source);
        }
    }

    /// <summary>
    /// One audit line: what was asked and decided, with the manifest's argument template (the arguments as asked when no entry covered it),
    /// never a value. The line is scrubbed when the value was read, and line breaks are removed so an argument cannot forge another line.
    /// </summary>
    private void Log(SecretUseRequest request, SecretUseDecision decision, string word, SecretScrubber? scrubber, string tail)
    {
        if (audit is null)
            return;

        var args = string.Join(' ', decision.Entry?.Args ?? request.Args);
        var line = $"secret-use {word} secret={request.Secret} exe={Path.GetFileName(request.ExecutablePath)} args={args} host={request.Host} delivery={request.Delivery} {tail}".TrimEnd();
        line = string.Concat((scrubber?.Scrub(line) ?? line).Select(c => char.IsControl(c) ? ' ' : c));
        audit(line);
    }

    private SecretRunResult Refused(SecretUseRequest request, SecretUseDecision decision, string word, SecretRunOutcome outcome, string reason)
    {
        Log(request, decision, word, null, $"reason={reason}");
        return new SecretRunResult(outcome, reason, -1, string.Empty, string.Empty, false, null);
    }

    private string Clean(SecretScrubber scrubber, string output)
    {
        var scrubbed = scrubber.Scrub(output);
        return redact is null ? scrubbed : redact(scrubbed);
    }

    private static FileStream? Hold(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Nothing to hold: the pin check or the start fails on its own.
            return null;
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
}
