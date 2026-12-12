using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class SetToolPolicyScriptTests
{
    private static string RepoFile(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(Path.Combine(parts));
    }

    private static readonly TimeSpan ScriptTimeout = TimeSpan.FromSeconds(60);

    private static (int Exit, string Output) Run(string changes, bool validate = true)
    {
        var info = new ProcessStartInfo("pwsh") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-File");
        info.ArgumentList.Add(RepoFile("scripts", "set-tool-policy.ps1"));
        info.ArgumentList.Add("-Changes");
        info.ArgumentList.Add(changes);
        if (validate)
        {
            info.ArgumentList.Add("-Validate");
        }

        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(ScriptTimeout))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"set-tool-policy.ps1 did not exit within {ScriptTimeout}.");
        }

        var output = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
        return (process.ExitCode, output);
    }

    [Fact]
    public void The_script_is_listed_in_the_package_manifest_with_its_pin_and_a_fixed_argument()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(RepoFile("installer", "package.elevated.json")));
        var entry = doc.RootElement.GetProperty("scripts").EnumerateArray().Single(s => s.GetProperty("path").GetString() == PackageScripts.SetToolPolicy);

        Assert.Equal("set-tool-policy.sha256", entry.GetProperty("pins")[0].GetString());
        Assert.Equal(["-Changes", "*"], entry.GetProperty("args").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public void The_installer_copies_the_script_and_its_pin()
    {
        var build = File.ReadAllText(RepoFile("scripts", "build-installer.ps1"));

        Assert.Contains("'set-tool-policy.ps1'", build);
        Assert.Contains("'set-tool-policy.sha256'", build);
    }

    [Fact]
    public void The_pin_matches_the_script()
    {
        var script = File.ReadAllBytes(RepoFile("scripts", "set-tool-policy.ps1"));
        var pin = File.ReadAllText(RepoFile("scripts", "set-tool-policy.sha256")).Trim();

        Assert.Equal(Convert.ToHexString(SHA256.HashData(script)), pin, ignoreCase: true);
    }

    [Fact]
    public void The_scripts_category_list_is_the_servers_list_without_server_control()
    {
        var text = File.ReadAllText(RepoFile("scripts", "set-tool-policy.ps1"));
        var block = Regex.Match(text, @"\$categories = @\((?<body>.*?)\)", RegexOptions.Singleline).Groups["body"].Value;
        var listed = Regex.Matches(block, "'([a-z-]+)'").Select(m => m.Groups[1].Value).ToList();

        Assert.Equal(ToolCatalog.Categories.Where(c => c != ToolCatalog.NotDeniable).Order(), listed.Order());
    }

    [Fact]
    public void The_scripts_folder_ACL_is_the_admin_only_ACL()
    {
        var text = File.ReadAllText(RepoFile("scripts", "set-tool-policy.ps1"));
        var sddl = Regex.Match(text, @"\$sddl = '(?<s>[^']+)'").Groups["s"].Value;
        var fromScript = new DirectorySecurity();
        fromScript.SetSecurityDescriptorSddlForm(sddl);

        static List<string> Rules(DirectorySecurity security) =>
            security.GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Select(r => $"{r.IdentityReference.Value}|{(int)r.FileSystemRights}|{r.InheritanceFlags}|{r.AccessControlType}")
                .Order()
                .ToList();

        Assert.Equal(Rules(AdminOnlyDirectory.BuildSecurity()), Rules(fromScript));
        Assert.True(fromScript.AreAccessRulesProtected);
    }

    [Theory]
    [InlineData("git=deny")]
    [InlineData("git=deny;ide-read=request;files=allow")]
    public void Good_changes_validate(string changes)
    {
        var (exit, output) = Run(changes);

        Assert.True(exit == 0, output);
    }

    [Theory]
    [InlineData("")]
    [InlineData("git")]
    [InlineData("git=permit")]
    [InlineData("nope=deny")]
    [InlineData("server-control=deny")]
    [InlineData("git=deny;nope=deny")]
    [InlineData("git=deny;../x=deny")]
    [InlineData("GIT=deny")]
    [InlineData("git=deny extra")]
    public void Bad_changes_are_refused_with_exit_5(string changes)
    {
        var (exit, output) = Run(changes);

        Assert.True(exit == 5, output);
    }

    [Theory]
    [InlineData("git=request")]
    [InlineData("files=allow;git=request")]
    public void Approval_mode_request_validates(string changes)
    {
        var (exit, output) = Run(changes);

        Assert.True(exit == 0, output);
        Assert.Contains("valid: ", output);
    }

    [Fact]
    public void Allow_mode_validates_as_the_default_that_clears_the_entry()
    {
        var (exit, output) = Run("git=allow");

        Assert.True(exit == 0, output);
    }

    [Fact]
    public void Unelevated_apply_is_refused_with_exit_1_and_writes_nothing()
    {
        var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        if (new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
        {
            // An elevated test host would really apply the change; the refusal path only runs unelevated.
            return;
        }

        var policy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "mcp-http", "policy", "policy.json");
        var before = File.Exists(policy) ? File.GetLastWriteTimeUtc(policy) : (DateTime?)null;

        var (exit, output) = Run("git=deny", validate: false);

        Assert.Equal(1, exit);
        Assert.Contains("elevated", output);
        Assert.Equal(before, File.Exists(policy) ? File.GetLastWriteTimeUtc(policy) : (DateTime?)null);
    }

    [Fact]
    public void A_changed_script_is_refused_by_its_pin()
    {
        var folder = Path.Combine(Path.GetTempPath(), "policy-script-pin", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.Copy(RepoFile("scripts", "set-tool-policy.ps1"), Path.Combine(folder, "set-tool-policy.ps1"));
            File.Copy(RepoFile("scripts", "set-tool-policy.sha256"), Path.Combine(folder, "set-tool-policy.sha256"));
            File.AppendAllText(Path.Combine(folder, "set-tool-policy.ps1"), "\n# changed\n");
            var info = new ProcessStartInfo("pwsh") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            info.ArgumentList.Add("-NoProfile");
            info.ArgumentList.Add("-File");
            info.ArgumentList.Add(Path.Combine(folder, "set-tool-policy.ps1"));
            info.ArgumentList.Add("-Changes");
            info.ArgumentList.Add("git=deny");
            info.ArgumentList.Add("-Validate");

            using var process = Process.Start(info)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(ScriptTimeout))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException($"set-tool-policy.ps1 did not exit within {ScriptTimeout}.");
            }

            stdout.GetAwaiter().GetResult();
            stderr.GetAwaiter().GetResult();

            Assert.Equal(4, process.ExitCode);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
