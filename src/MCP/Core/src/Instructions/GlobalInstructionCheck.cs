namespace AiDevHelpers.MCP.Core.Instructions;

/// <summary>
///     Read-only drift checks for the global instruction layers: source (<c>claude_rules</c>),
///     installed (<c>~/.claude</c>) and the instruction store. Never edits any of them.
/// </summary>
internal static class GlobalInstructionCheck
{
    /// <summary>Returns human-readable problems; empty when all layers agree.</summary>
    public static IReadOnlyList<string> Check(string sourceRoot, string installedRoot, string storeRoot)
    {
        var problems = new List<string>();

        string sourceRules = Path.Combine(sourceRoot, "rules");
        if (Directory.Exists(sourceRules))
        {
            foreach (string src in Directory.EnumerateFiles(sourceRules, "*.md"))
            {
                string name = Path.GetFileName(src);
                string installed = Path.Combine(installedRoot, "rules", name);
                if (!File.Exists(installed))
                {
                    problems.Add(Strings.Format("RuleMissingInstalled", name));
                }
                else if (File.ReadAllText(src) != File.ReadAllText(installed))
                {
                    problems.Add(Strings.Format("RuleDiffersFromSource", name));
                }
            }
        }

        if (Directory.Exists(storeRoot))
        {
            foreach (string dir in Directory.EnumerateDirectories(storeRoot))
            {
                string folder = Path.GetFileName(dir);
                string file = Path.Combine(dir, "SKILL.md");
                if (!File.Exists(file))
                {
                    continue;
                }

                (string? name, _) = InstructionStoreService.ParseFrontmatter(File.ReadAllText(file));
                if (name != folder)
                {
                    problems.Add(Strings.Format("SkillNameMismatch", folder, name ?? Strings.Get("NoneLabel")));
                }
            }
        }

        string installedSkills = Path.Combine(installedRoot, "skills");
        if (Directory.Exists(installedSkills))
        {
            foreach (string dir in Directory.EnumerateDirectories(installedSkills))
            {
                string folder = Path.GetFileName(dir);
                string file = Path.Combine(dir, "SKILL.md");
                if (File.Exists(file) && !File.ReadAllText(file).Contains("get_instruction", StringComparison.Ordinal))
                {
                    problems.Add(Strings.Format("SkillStubNotPointing", folder));
                }
            }
        }

        return problems;
    }
}
