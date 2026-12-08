using System.Text.RegularExpressions;

namespace AiDevHelpers.MCP.Core.Accuracy;

/// <summary>
/// Builds accuracy cases from real workspace code: C# methods (.cs) and TypeScript functions (.ts). Each method yields a
/// completion case (body stripped), a review case, and for non-void C# methods a docstring case.
/// </summary>
internal static partial class WorkspaceTestCaseScanner
{
    private static readonly string[] SkipDirs =
        ["bin", "obj", "node_modules", ".git", ".aidevhelpers", ".tokensaver", "dist", "out", ".vscode"];

    private static readonly string[] CodeExtensions = [".cs", ".ts"];

    /// <summary>Scans the workspace and returns at most <paramref name="maxCases"/> cases in file order.</summary>
    public static async Task<List<AccuracyTestCase>> ScanAsync(string workspaceRoot, int maxCases, CancellationToken ct)
    {
        var all = new List<AccuracyTestCase>();
        foreach (string file in EnumerateCodeFiles(workspaceRoot))
        {
            ct.ThrowIfCancellationRequested();
            if (all.Count >= maxCases)
            {
                break;
            }

            try
            {
                string text = await File.ReadAllTextAsync(file, ct);
                string rel = Path.GetRelativePath(workspaceRoot, file).Replace('\\', '/');
                all.AddRange(ExtractCases(rel, text));
            }
            catch (IOException)
            {
                // Unreadable file: skip it and keep scanning.
            }
        }

        return all.Take(maxCases).ToList();
    }

    /// <summary>Builds the cases for one source file. Exposed for tests.</summary>
    internal static List<AccuracyTestCase> ExtractCases(string relPath, string source)
    {
        return Path.GetExtension(relPath).ToLowerInvariant() switch
        {
            ".cs" => ExtractCSharpCases(source, relPath),
            ".ts" => ExtractTypeScriptCases(source, relPath),
            _ => [],
        };
    }

    private static IEnumerable<string> EnumerateCodeFiles(string root)
    {
        if (!Directory.Exists(root))
        {
            yield break;
        }

        var queue = new Queue<string>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            string dir = queue.Dequeue();
            if (SkipDirs.Contains(Path.GetFileName(dir), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir))
            {
                if (CodeExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }

            foreach (string sub in Directory.EnumerateDirectories(dir))
            {
                queue.Enqueue(sub);
            }
        }
    }

    [GeneratedRegex(
        @"^\s{4,}((?:(?:public|private|protected|internal|static|async|override|virtual|abstract|sealed|new)\s+)+)" +
        @"(Task(?:<[^>]+>)?|ValueTask(?:<[^>]+>)?|(?:string|int|bool|void|double|float|long|object|[A-Z]\w*)(?:<[^>]+>)?(?:\[\])?)\s+" +
        @"(\w+)\s*(\([^)]*\))",
        RegexOptions.Multiline)]
    private static partial Regex CSharpMethodRegex();

    private static List<AccuracyTestCase> ExtractCSharpCases(string source, string relPath)
    {
        var cases = new List<AccuracyTestCase>();
        foreach (Match m in CSharpMethodRegex().Matches(source))
        {
            string returnType = m.Groups[2].Value.Trim();
            string methodName = m.Groups[3].Value;
            string parameters = m.Groups[4].Value;
            if (methodName is "Main" or "Dispose" or "ToString" or "GetHashCode" or "Equals")
            {
                continue;
            }

            string? body = BraceBlock(source, m.Index + m.Length);
            if (body is null || body.Length < 20 || body.Length > 2000)
            {
                continue;
            }

            string signature = $"{m.Groups[1].Value.Trim()} {returnType} {methodName}{parameters}";
            cases.Add(CompletionCase(signature, body, relPath, "cs"));
            cases.Add(ReviewCase(signature, relPath, "cs"));
            if (returnType != "void" && !returnType.StartsWith("Task", StringComparison.Ordinal)
                && !returnType.StartsWith("ValueTask", StringComparison.Ordinal))
            {
                cases.Add(DocstringCase(signature, relPath, "cs"));
            }
        }

        return cases;
    }

    [GeneratedRegex(
        @"^\s{0,4}(?:export\s+)?(?:public\s+)?(?:private\s+)?(?:async\s+)?(?:function\s+)?(\w+)\s*(\([^)]{0,200}\))\s*(?::\s*[\w<>\[\]|]+)?\s*\{",
        RegexOptions.Multiline)]
    private static partial Regex TypeScriptFunctionRegex();

    private static List<AccuracyTestCase> ExtractTypeScriptCases(string source, string relPath)
    {
        var cases = new List<AccuracyTestCase>();
        foreach (Match m in TypeScriptFunctionRegex().Matches(source))
        {
            string funcName = m.Groups[1].Value;
            if (funcName is "constructor" or "ngOnInit" or "ngOnDestroy" or "render")
            {
                continue;
            }

            string? body = BraceBlock(source, m.Index + m.Length - 1);
            if (body is null || body.Length < 15 || body.Length > 1500)
            {
                continue;
            }

            string signature = m.Value.TrimEnd('{').Trim();
            cases.Add(CompletionCase(signature, body, relPath, "ts"));
            cases.Add(ReviewCase(signature, relPath, "ts"));
        }

        return cases;
    }

    /// <summary>Returns the text between the first '{' at or after <paramref name="start"/> and its matching '}', or null.</summary>
    private static string? BraceBlock(string source, int start, int maxChars = 5000)
    {
        int depth = 0;
        int open = -1;
        int end = Math.Min(source.Length, start + maxChars);
        for (int i = start; i < end; i++)
        {
            if (source[i] == '{')
            {
                open = open < 0 ? i : open;
                depth++;
            }
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0 && open >= 0)
                {
                    return source[(open + 1)..i].Trim();
                }
            }
        }

        return null;
    }

    private static string LanguageName(string lang) => Strings.Get(lang == "cs" ? "AccuracyLanguageCs" : "AccuracyLanguageTs");

    private static AccuracyTestCase CompletionCase(string signature, string body, string relPath, string lang)
    {
        string name = lang == "cs"
            ? signature.Split(' ').Last().Split('(')[0]
            : signature.Split('(')[0].Trim().Split(' ').Last();
        string stripped = lang == "cs"
            ? Strings.Format("AccuracyStubCs", signature)
            : Strings.Format("AccuracyStubTs", signature);

        return new AccuracyTestCase
        {
            Category = "completion",
            Language = lang,
            SourceFile = relPath,
            Prompt = Strings.Format("AccuracyPromptCompletion", LanguageName(lang), lang, stripped),
            ExpectedPatterns = [$@"\b{Regex.Escape(name)}\b", @"\{", @"\}"],
            ForbiddenPatterns = [@"I cannot", @"I don't know", @"```\s*```"],
        };
    }

    private static AccuracyTestCase ReviewCase(string signature, string relPath, string lang)
    {
        return new AccuracyTestCase
        {
            Category = "review",
            Language = lang,
            SourceFile = relPath,
            Prompt = Strings.Format("AccuracyPromptReview", LanguageName(lang), lang, signature),
            ExpectedPatterns = [@"(?i)(issue|problem|bug|error|warning|null|exception|No issues)", @"\w{10,}"],
            ForbiddenPatterns = [@"I cannot", @"I don't understand"],
        };
    }

    private static AccuracyTestCase DocstringCase(string signature, string relPath, string lang)
    {
        return new AccuracyTestCase
        {
            Category = "docstring",
            Language = lang,
            SourceFile = relPath,
            Prompt = Strings.Format("AccuracyPromptDocstring", signature),
            ExpectedPatterns = [@"<summary>", @"</summary>"],
            ForbiddenPatterns = [@"I cannot", @"```\s*```"],
        };
    }
}
