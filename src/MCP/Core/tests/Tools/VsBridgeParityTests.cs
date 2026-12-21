using AiDevHelpers.Bridge;
using AiDevHelpers.Helpers.CodeIndexHelper;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>
/// A fact that runs only when a Visual Studio instance has this repository's solution open and its bridge answers
/// <c>symbolKeys</c>. Otherwise it skips with the reason, so CI and a machine without VS stay green. Run it locally after
/// <c>scripts/update-vs-extension.ps1</c> with the solution open.
/// </summary>
public sealed class RequiresVisualStudioFactAttribute : FactAttribute
{
    public RequiresVisualStudioFactAttribute() => Skip = VsBridgeParityTests.SkipReason();
}

public sealed class VsBridgeParityTests
{
    private const int SampleFiles = 12;

    private static string? RepoSolution()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "AiDevHelpers.slnx");
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    internal static string? SkipReason()
    {
        var solution = RepoSolution();
        if (solution is null)
            return "AiDevHelpers.slnx was not found above the test output folder.";

        var source = new VsBridgeKeySource(new AiDevHelpers.MCP.Core.Services.IdeInstanceBridge());
        var probe = Directory.EnumerateFiles(Path.Combine(Path.GetDirectoryName(solution)!, "src", "Helpers", "CodeIndexHelper", "src"), "*.cs").First();
        try
        {
            return source.GetKeys(solution, probe) is null
                ? "No Visual Studio instance has AiDevHelpers.slnx open, or it does not contain the file."
                : null;
        }
        catch (InvalidOperationException ex)
        {
            return "The installed bridge did not answer symbolKeys (run scripts/update-vs-extension.ps1): " + ex.Message;
        }
    }

    [RequiresVisualStudioFact]
    public void BridgeKeysAgreeWithStandaloneKeysWhereStandaloneIsExact()
    {
        var solution = RepoSolution()!;
        var repo = Path.GetDirectoryName(solution)!;
        var files = Directory.EnumerateFiles(Path.Combine(repo, "src", "Helpers", "CodeIndexHelper", "src"), "*.cs").OrderBy(f => f, StringComparer.Ordinal).Take(SampleFiles).ToList();
        var source = new VsBridgeKeySource(new AiDevHelpers.MCP.Core.Services.IdeInstanceBridge());

        // Each file is indexed alone, without a key source, so its standalone keys can be compared with what the bridge reports for the same lines.
        var compared = 0;
        var exactDisagreements = new List<string>();
        foreach (var file in files)
        {
            var hints = source.GetKeys(solution, file);
            if (hints is null)
                continue;

            using var scratch = new TempSolution(file);
            using var index = CodeIndex.Open(Path.Combine(scratch.Root, "index.db"));
            index.IndexSolution(scratch.Solution);
            foreach (var hint in hints)
            {
                var standalone = index.Query(scratch.Solution, hint.Name, 50).Hits.FirstOrDefault(h => h.Name == hint.Name && h.Line == hint.Line && h.Kind != "literal");
                if (standalone is null)
                    continue;

                compared++;
                if (standalone.KeyExact && standalone.Key != hint.Key)
                    exactDisagreements.Add($"{Path.GetFileName(file)}:{hint.Line} standalone {standalone.Key} bridge {hint.Key}");
            }
        }

        Assert.True(compared > 0, "No declaration could be compared.");
        Assert.True(exactDisagreements.Count == 0, string.Join(Environment.NewLine, exactDisagreements));
    }

    /// <summary>One source file in a throwaway solution, so it can be indexed on its own.</summary>
    private sealed class TempSolution : IDisposable
    {
        public TempSolution(string file)
        {
            Root = Path.Combine(Path.GetTempPath(), "ctx-parity-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            File.WriteAllText(Path.Combine(Root, "P.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
            File.Copy(file, Path.Combine(Root, Path.GetFileName(file)));
            Solution = Path.Combine(Root, "P.sln");
            File.WriteAllText(Solution, "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"P\", \"P.csproj\", \"{" + Guid.NewGuid() + "}\"\nEndProject\n");
        }

        public string Root { get; }

        public string Solution { get; }

        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(Root, true);
        }
    }
}
