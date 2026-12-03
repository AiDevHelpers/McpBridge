using System.Text.Json;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>
/// Builds a concise, token-budgeted context for a task: ranked seeds from the full-text search, then the
/// code linked to them (members of a matched type, the type of a matched member, the declaration holding a
/// matched literal). Score is seed relevance times a decay per hop. Each entry says why it is in the pack.
/// </summary>
public static class CodeContextBuilder
{
    public const int DefaultBudgetTokens = 2000;
    public const int MaxBudgetTokens = 20000;

    private const int SeedCount = 10;
    private const int ExpandedSeeds = 5;
    private const int MembersPerType = 8;
    private const double HopDecay = 0.6;
    private const int CharsPerToken = 4;


    private static readonly HashSet<string> TypeKinds = new(StringComparer.Ordinal)
    {
        "class", "interface", "struct", "enum", "record", "record-struct", "delegate",
    };

    private sealed class Candidate(SymbolHit hit, double score, string why)
    {
        public SymbolHit Hit { get; } = hit;

        public double Score { get; set; } = score;

        public List<string> Why { get; } = [why];

        public bool IsSeed { get; init; }
    }

    private const double ChangedSymbolBoost = 1.5;
    private const double ChangedFileBoost = 1.15;

    public static ContextPack Build(CodeIndex index, string solutionPath, string query, int budgetTokens, ChangeContext? changes = null)
    {
        var budget = budgetTokens <= 0 ? DefaultBudgetTokens : Math.Min(budgetTokens, MaxBudgetTokens);
        var seeds = index.QueryRaw(solutionPath, query, SeedCount);
        var terms = string.Join(' ', NameTokenizer.QueryWords(query));
        var candidates = new Dictionary<string, Candidate>(StringComparer.Ordinal);

        var top = seeds.Hits.Count > 0 ? seeds.Hits.Max(h => h.Score) : 1.0;
        for (var rank = 0; rank < seeds.Hits.Count; rank++)
        {
            var hit = seeds.Hits[rank];
            Merge(candidates, hit, top > 0 ? hit.Score / top : 1.0, Strings.Format("WhySeed", terms, rank + 1), isSeed: true);
        }

        foreach (var (seed, seedScore) in seeds.Hits.Take(ExpandedSeeds).Select(h => (h, candidates[h.Key].Score)))
            Expand(index, solutionPath, seed, seedScore, candidates);

        if (changes is not null)
            Boost(candidates.Values, changes);

        var folder = Path.GetDirectoryName(Path.GetFullPath(solutionPath)) ?? string.Empty;
        var ranked = candidates.Values
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.IsSeed ? 0 : 1)
            .ThenBy(c => c.Hit.Name, StringComparer.Ordinal)
            .Select(c => ToEntry(index.Scanner, c.Hit, c.Score, c.Why, folder))
            .ToList();

        var packed = new List<ContextEntry>();
        var used = 0;
        var truncated = false;
        foreach (var entry in ranked)
        {
            var cost = EstimateTokens(entry);
            if (used + cost > budget)
            {
                truncated = true;
                continue;
            }

            packed.Add(entry);
            used += cost;
        }

        return new ContextPack(packed, seeds.Completeness, budget, used, truncated);
    }

    /// <summary>Work in progress is more likely to be what the task is about: changed symbols rank up, then symbols in changed files.</summary>
    private static void Boost(IEnumerable<Candidate> candidates, ChangeContext changes)
    {
        foreach (var candidate in candidates)
        {
            if (changes.ChangedKeys.TryGetValue(candidate.Hit.Key, out var kind))
            {
                candidate.Score *= ChangedSymbolBoost;
                candidate.Why.Add(Strings.Format("WhyChangedSymbol", kind.ToString().ToLowerInvariant(), changes.BaseRef));
            }
            else if (changes.ChangedFiles.Contains(candidate.Hit.FilePath))
            {
                candidate.Score *= ChangedFileBoost;
                candidate.Why.Add(Strings.Format("WhyChangedFile", changes.BaseRef));
            }
        }
    }

    /// <summary>One symbol by its key, with its members when it is a type; null when the key is unknown.</summary>
    public static SymbolDetail? GetSymbol(CodeIndex index, string solutionPath, string key)
    {
        var found = index.FindByKeysRaw(solutionPath, [key]);
        if (found.Count == 0)
            return null;

        var folder = Path.GetDirectoryName(Path.GetFullPath(solutionPath)) ?? string.Empty;
        var hit = found[0];
        var members = TypeKinds.Contains(hit.Kind)
            ? index.MembersOfRaw(solutionPath, hit.Key).Select(m => ToEntry(index.Scanner, m, 0, [Strings.Format("WhyMemberOf", hit.Name)], folder)).ToList()
            : [];
        return new SymbolDetail(ToEntry(index.Scanner, hit, 1, [Strings.Get("WhyRequested")], folder), members, index.QueryRaw(solutionPath, string.Empty, 0).Completeness);
    }

    private static void Expand(CodeIndex index, string solutionPath, SymbolHit seed, double seedScore, Dictionary<string, Candidate> candidates)
    {
        var linked = seedScore * HopDecay;
        if (seed.Kind is "literal")
        {
            var owner = index.NearestDeclarationRaw(solutionPath, seed.FilePath, seed.Line);
            if (owner is not null)
                Merge(candidates, owner, linked, Strings.Format("WhyHoldsLiteral", seed.Line), isSeed: false);
        }
        else if (TypeKinds.Contains(seed.Kind))
        {
            foreach (var member in index.MembersOfRaw(solutionPath, seed.Key).Take(MembersPerType))
                Merge(candidates, member, linked, Strings.Format("WhyMemberOf", seed.Name), isSeed: false);

            foreach (var related in index.RelatedRaw(solutionPath, seed.Key, seed.Name))
                Merge(candidates, related.Hit, linked, RelationWhy(related.Relation, seed.Name), isSeed: false);
        }
        else if (seed.Kind != "config")
        {
            var container = ContainerKey(seed.Key);
            if (container is not null)
            {
                foreach (var type in index.FindByKeysRaw(solutionPath, [container]))
                    Merge(candidates, type, linked, Strings.Format("WhyContains", seed.Name), isSeed: false);
            }
        }
    }

    private static string RelationWhy(string relation, string seedName) => relation switch
    {
        "BaseOf" => Strings.Format("WhyRelationBaseOf", seedName),
        "Derives" => Strings.Format("WhyRelationDerives", seedName),
        "Implementation" => Strings.Format("WhyRelationImplementation", seedName),
        "Service" => Strings.Format("WhyRelationService", seedName),
        "Tests" => Strings.Format("WhyRelationTests", seedName),
        _ => Strings.Format("WhyRelationTestedBy", seedName),
    };

    private static void Merge(Dictionary<string, Candidate> candidates, SymbolHit hit, double score, string why, bool isSeed)
    {
        if (candidates.TryGetValue(hit.Key, out var existing))
        {
            existing.Score = Math.Max(existing.Score, score);
            if (!existing.Why.Contains(why))
                existing.Why.Add(why);
        }
        else
        {
            candidates[hit.Key] = new Candidate(hit, score, why) { IsSeed = isSeed };
        }
    }

    /// <summary>The "T:" key of the type that declares a member, from the member's documentation comment ID.</summary>
    private static string? ContainerKey(string key)
    {
        if (key.Length < 3 || key[0] == 'T' || key[1] != ':')
            return null;

        var rest = key[2..];
        var open = rest.IndexOf('(');
        if (open >= 0)
            rest = rest[..open];

        var dot = rest.LastIndexOf('.');
        return dot > 0 ? "T:" + rest[..dot] : null;
    }

    private static ContextEntry ToEntry(SecretScanner scanner, SymbolHit hit, double score, IReadOnlyList<string> why, string solutionFolder)
    {
        var path = hit.FilePath;
        if (Path.IsPathRooted(path) && solutionFolder.Length > 0)
            path = Path.GetRelativePath(solutionFolder, path);

        // Egress: every entry is scanned after the lookups are done, so nothing secret-like leaves in a response.
        return scanner.Redact(new ContextEntry(hit.Key, hit.Name, hit.Kind, hit.Signature, hit.Summary, path, hit.Line, Math.Round(score, 3), why));
    }

    private static int EstimateTokens(ContextEntry entry) => (JsonSerializer.Serialize(entry).Length / CharsPerToken) + 1;
}
