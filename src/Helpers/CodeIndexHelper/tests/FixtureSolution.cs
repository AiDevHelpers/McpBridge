namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

/// <summary>A throwaway folder holding solutions and C# files, deleted on dispose.</summary>
internal sealed class FixtureSolution : IDisposable
{
    public FixtureSolution()
    {
        Root = Path.Combine(Path.GetTempPath(), "ctx-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string DbPath => Path.Combine(Root, "index.db");

    public string Write(string relativePath, string content)
    {
        var full = Path.GetFullPath(Path.Combine(Root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    /// <summary>Writes a classic .sln that lists the given project files (paths relative to the root).</summary>
    public string WriteSln(string name, params string[] projects)
    {
        var lines = new List<string> { "Microsoft Visual Studio Solution File, Format Version 12.00" };
        foreach (var project in projects)
        {
            var projectName = Path.GetFileNameWithoutExtension(project);
            lines.Add($"Project(\"{{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}}\") = \"{projectName}\", \"{project.Replace('/', '\\')}\", \"{{{Guid.NewGuid()}}}\"");
            lines.Add("EndProject");
        }

        return Write(name, string.Join("\n", lines) + "\n");
    }

    public string WriteSlnx(string name, params string[] projects) =>
        Write(name, "<Solution>\n" + string.Concat(projects.Select(p => $"  <Project Path=\"{p}\" />\n")) + "</Solution>\n");

    public string WriteProject(string relativePath) =>
        Write(relativePath, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");

    public void Dispose()
    {
        // SQLite pools connections; clear them so the file can be deleted.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(Root, true);
    }
}
