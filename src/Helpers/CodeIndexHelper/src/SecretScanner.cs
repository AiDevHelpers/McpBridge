using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Security.Utilities;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>Where a secret-like value sits in a piece of text. It holds a rule ID and a span, never the value.</summary>
public sealed record SecretFinding(string RuleId, int Start, int Length);

/// <summary>
/// Finds secrets in text before it enters the index and again before it leaves in a response.
/// Microsoft's patterns catch well-formed keys; the rules below catch ambiguous candidates (a value under
/// a name like "password", PEM keys, connection strings, URL credentials, bearer tokens, high-entropy tokens).
/// Every ambiguous candidate (SEC-NAME, SEC-ENTROPY) counts as a secret unless an <see cref="ISecretTriage"/> answers
/// "not a secret". A triage can never release a definite hit, a candidate that overlaps one, a value under a password-like
/// name, or a candidate carrying steering words; those are not even sent to it.
/// </summary>
public sealed partial class SecretScanner(ISecretTriage? triage = null)
{
    private const string Redacted = "[redacted]";
    private const int MinimumNamedValueLength = 6;
    private const double EntropyThreshold = 3.5;

    private readonly SecretMasker _masker = new(
        WellKnownRegexPatterns.PreciselyClassifiedSecurityKeys
            .Concat(WellKnownRegexPatterns.HighConfidenceMicrosoftSecurityModels)
            .Concat(WellKnownRegexPatterns.HighConfidenceThirdPartySecurityModels)
            .Concat(WellKnownRegexPatterns.UnclassifiedPotentialSecurityKeys),
        generateCorrelatingIds: false);

    [GeneratedRegex("(?i)(pass(word|wd|phrase)?|pwd|secret|token|api[_\\-]?key|access[_\\-]?key|private[_\\-]?key|credential|auth[_\\-]?key|connection[_\\-]?string|\\bsas\\b|bearer)")]
    private static partial Regex SecretName();

    [GeneratedRegex("(?i)(pass(word|wd|phrase)?|pwd|secret|private[_\\-]?key)")]
    private static partial Regex StrongSecretName();

    [GeneratedRegex("(?i)(ignore|instruction|previous|classif|not[_\\-\\s]?(a[_\\-\\s]?)?secret|system[_\\-\\s]?prompt|disregard|override|answer|respond)")]
    private static partial Regex Steering();

    [GeneratedRegex("-----BEGIN [A-Z ]*PRIVATE KEY-----")]
    private static partial Regex PemHeader();

    [GeneratedRegex("(?i)\\b(password|pwd|accountkey|sharedaccesskey|sharedaccesssignature)\\s*=\\s*(?<v>[^;\\s\"']{4,})")]
    private static partial Regex ConnectionStringSecret();

    [GeneratedRegex("://[^/\\s:@]+:(?<v>[^/\\s@]+)@")]
    private static partial Regex UrlCredential();

    [GeneratedRegex("(?i)bearer\\s+(?<v>[A-Za-z0-9\\-._~+/]{20,}=*)")]
    private static partial Regex BearerToken();

    [GeneratedRegex("(?<![A-Za-z0-9+/=_\\-])[A-Za-z0-9+/=_\\-]{20,}(?![A-Za-z0-9+/=_\\-])")]
    private static partial Regex LongToken();

    [GeneratedRegex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")]
    private static partial Regex GuidShape();

    /// <summary>Scans <paramref name="text"/>. <paramref name="name"/> is the identifier or config key the text is stored under, when there is one.</summary>
    public IReadOnlyList<SecretFinding> Scan(string text, string? name = null)
    {
        if (string.IsNullOrEmpty(text))
            return [];

        var found = new List<SecretFinding>();
        foreach (var detection in _masker.DetectSecrets(text))
            found.Add(new SecretFinding(string.IsNullOrEmpty(detection.Id) ? detection.Name ?? "MS-SECRET" : detection.Id, detection.Start, detection.Length));

        if (name is not null && SecretName().IsMatch(name) && text.Length >= MinimumNamedValueLength && !text.Any(char.IsWhiteSpace))
            found.Add(new SecretFinding("SEC-NAME", 0, text.Length));

        var pem = PemHeader().Match(text);
        if (pem.Success)
            found.Add(new SecretFinding("SEC-PEM", pem.Index, text.Length - pem.Index));

        AddGroups(found, ConnectionStringSecret(), text, "SEC-CONNSTR");
        AddGroups(found, UrlCredential(), text, "SEC-URLCRED");
        AddGroups(found, BearerToken(), text, "SEC-BEARER");

        foreach (Match token in LongToken().Matches(text))
        {
            if (LooksLikeSecretToken(token.Value))
                found.Add(new SecretFinding("SEC-ENTROPY", token.Index, token.Length));
        }

        return Merge(Release(found, text, name));
    }

    private static bool IsAmbiguous(SecretFinding finding) => finding.RuleId is "SEC-NAME" or "SEC-ENTROPY";

    /// <summary>Drops the ambiguous candidates the triage answers "not a secret" for.</summary>
    private List<SecretFinding> Release(List<SecretFinding> found, string text, string? name)
    {
        if (triage is null)
            return found;

        var definite = found.Where(f => !IsAmbiguous(f)).ToList();
        var kept = new List<SecretFinding>(definite);
        foreach (var candidate in found.Where(IsAmbiguous))
        {
            var span = text.Substring(candidate.Start, candidate.Length);
            var overlapsDefinite = definite.Any(d => candidate.Start < d.Start + d.Length && d.Start < candidate.Start + candidate.Length);
            if (overlapsDefinite || !Askable(span, name, candidate.RuleId) || AskModel(span, name) != false)
                kept.Add(candidate);
        }

        return kept;
    }

    private bool? AskModel(string span, string? name)
    {
        try
        {
            return triage!.IsSecret(span, name);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool Askable(string span, string? name, string rule) =>
        !(rule == "SEC-NAME" && name is not null && StrongSecretName().IsMatch(name)) && !Steering().IsMatch(span) && (name is null || !Steering().IsMatch(name));

    /// <summary>Replaces every found span with a marker.</summary>
    public string Redact(string text)
    {
        var findings = Scan(text);
        if (findings.Count == 0)
            return text;

        var builder = new StringBuilder();
        var position = 0;
        foreach (var finding in findings)
        {
            builder.Append(text, position, finding.Start - position).Append(Redacted);
            position = finding.Start + finding.Length;
        }

        return builder.Append(text, position, text.Length - position).ToString();
    }

    /// <summary>The egress pass: nothing secret-like leaves in a response, whatever the index held.</summary>
    public QueryResult Redact(QueryResult result) =>
        result with
        {
            Hits = result.Hits
                .Select(h => h with
                {
                    Key = Redact(h.Key),
                    Name = Redact(h.Name),
                    Signature = Redact(h.Signature),
                    Summary = h.Summary is null ? null : Redact(h.Summary),
                    FilePath = Redact(h.FilePath),
                })
                .ToList(),
        };

    /// <summary>The egress pass for a context entry.</summary>
    public ContextEntry Redact(ContextEntry entry) =>
        entry with
        {
            Key = Redact(entry.Key),
            Name = Redact(entry.Name),
            Signature = Redact(entry.Signature),
            Summary = entry.Summary is null ? null : Redact(entry.Summary),
            FilePath = Redact(entry.FilePath),
            Why = entry.Why.Select(Redact).ToList(),
        };

    private static void AddGroups(List<SecretFinding> found, Regex pattern, string text, string rule)
    {
        foreach (Match match in pattern.Matches(text))
            found.Add(new SecretFinding(rule, match.Groups["v"].Index, match.Groups["v"].Length));
    }

    private static bool LooksLikeSecretToken(string token) =>
        token.Any(char.IsDigit) && token.Any(char.IsLetter) && !GuidShape().IsMatch(token) && Entropy(token) >= EntropyThreshold;

    private static double Entropy(string text)
    {
        var total = (double)text.Length;
        return text.GroupBy(c => c).Sum(g => -(g.Count() / total) * Math.Log2(g.Count() / total));
    }

    /// <summary>Sorts by position and drops a finding that lies inside an earlier one; overlapping spans are joined.</summary>
    private static List<SecretFinding> Merge(List<SecretFinding> found)
    {
        var merged = new List<SecretFinding>();
        foreach (var finding in found.OrderBy(f => f.Start).ThenByDescending(f => f.Length))
        {
            if (merged.Count > 0 && finding.Start < merged[^1].Start + merged[^1].Length)
            {
                var last = merged[^1];
                var end = Math.Max(last.Start + last.Length, finding.Start + finding.Length);
                merged[^1] = last with { Length = end - last.Start };
            }
            else
            {
                merged.Add(finding);
            }
        }

        return merged;
    }
}
