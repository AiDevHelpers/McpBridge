using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace AiDevHelpers.MCP.Core.Services;
/// <summary>One test project's outcome counts in a run.</summary>
public sealed record TrxProjectResult(string Project, int Passed, int Failed, int Skipped);

/// <summary>
/// Per-project test outcomes read from TRX files. A test belongs to the test assembly its TestMethod runs from, so each
/// project's counts come from the test assembly name. Derived at the end of a dotnet test run; no VS API is used.
/// </summary>
public static class TrxProjects
{
    private static readonly XNamespace Trx = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    /// <summary>Counts per project across the given TRX files, sorted by project name.</summary>
    public static IReadOnlyList<TrxProjectResult> From(IEnumerable<string> trxPaths)
    {
        var counts = new Dictionary<string, (int Passed, int Failed, int Skipped)>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in trxPaths)
        {
            var doc = XDocument.Load(path);
            var projectOfTest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var unit in doc.Descendants(Trx + "UnitTest"))
            {
                var id = (string?)unit.Attribute("id");
                var project = ProjectName((string?)unit.Descendants(Trx + "TestMethod").FirstOrDefault()?.Attribute("codeBase"));
                if (id is not null && project is not null)
                {
                    projectOfTest.TryAdd(id, project);
                }
            }

            foreach (var result in doc.Descendants(Trx + "UnitTestResult"))
            {
                var outcome = (string?)result.Attribute("outcome") ?? string.Empty;
                var id = (string?)result.Attribute("testId");
                var project = id is not null && projectOfTest.TryGetValue(id, out var known) ? known : "(unknown)";
                var current = counts.TryGetValue(project, out var found) ? found : (Passed: 0, Failed: 0, Skipped: 0);
                if (outcome.Equals("Passed", StringComparison.OrdinalIgnoreCase))
                {
                    current.Passed++;
                }
                else if (outcome.Equals("Failed", StringComparison.OrdinalIgnoreCase))
                {
                    current.Failed++;
                }
                else if (outcome.Equals("NotExecuted", StringComparison.OrdinalIgnoreCase))
                {
                    current.Skipped++;
                }
                else
                {
                    continue;
                }

                counts[project] = current;
            }
        }

        return counts
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new TrxProjectResult(kv.Key, kv.Value.Passed, kv.Value.Failed, kv.Value.Skipped))
            .ToList();
    }

    /// <summary>The test assembly's name without its path or extension, e.g. ProjA from C:\src\ProjA\bin\Debug\net8.0\ProjA.dll.</summary>
    private static string? ProjectName(string? codeBase) =>
        string.IsNullOrWhiteSpace(codeBase) ? null : Path.GetFileNameWithoutExtension(codeBase);
}

