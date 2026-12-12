using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AiDevHelpers.Common;
using AiDevHelpers.Common.Processes;

namespace AiDevHelpers.Helpers.ProjectHelper;

/// <summary>Where a template source comes from: a NuGet package id, a local folder or .nupkg, or an https git URL.</summary>
public enum TemplateSourceForm
{
    Package,
    Local,
    Git,
}

/// <summary>A <c>dotnet new install</c> waiting for the user's yes. <see cref="Fingerprint"/> covers a local source, so a change after the plan is refused.</summary>
public sealed record TemplateSourcePlan(string Token, string Source, TemplateSourceForm Form, string Command, string Fingerprint, DateTime ExpiresUtc);

/// <summary>The result of a plan or confirm. Error means nothing was planned or run.</summary>
public sealed record TemplateSourceOutcome(bool Ok, string? Error, TemplateSourcePlan? Plan = null, string? Output = null);

/// <summary>
/// Plans and runs <c>dotnet new install</c> for a template source the user gave. The source is validated before it is planned and
/// passed to dotnet as one argument, never through a shell. Template packages can run code, so the caller shows the plan and waits
/// for a yes before confirm runs it. Plan writes nothing.
/// </summary>
public static class TemplateSourceInstall
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);
    private static readonly Regex PackageId = new(@"^[A-Za-z0-9][A-Za-z0-9._-]*(::[A-Za-z0-9._+-]+)?$", RegexOptions.CultureInvariant);
    private static readonly ConcurrentDictionary<string, TemplateSourcePlan> Tokens = new();

    public static TemplateSourceOutcome Plan(string? source)
    {
        var value = source?.Trim() ?? string.Empty;
        if (value.Length == 0 || value.StartsWith('-'))
        {
            return Refused("TemplateSourceInvalid");
        }

        if (value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && !value.Any(char.IsWhiteSpace)
                ? Store(value, TemplateSourceForm.Git, string.Empty)
                : Refused("TemplateSourceInvalid");
        }

        if (Path.IsPathFullyQualified(value))
        {
            return Directory.Exists(value) || File.Exists(value)
                ? Store(value, TemplateSourceForm.Local, Fingerprint(value))
                : Refused("TemplateSourceMissing");
        }

        return PackageId.IsMatch(value)
            ? Store(value, TemplateSourceForm.Package, string.Empty)
            : Refused("TemplateSourceInvalid");
    }

    /// <summary>Runs a planned install once. An unknown, used or expired token is refused, and a changed local source is refused.</summary>
    public static async Task<TemplateSourceOutcome> ConfirmAsync(string token, RunCommand run, CancellationToken ct)
    {
        if (!Tokens.TryRemove(token, out var plan) || DateTime.UtcNow > plan.ExpiresUtc)
        {
            return new TemplateSourceOutcome(false, Strings.Get("TemplateSourceUnknownToken"));
        }

        var current = plan.Form == TemplateSourceForm.Local ? Fingerprint(plan.Source) : string.Empty;
        if (!string.Equals(current, plan.Fingerprint, StringComparison.Ordinal))
        {
            return new TemplateSourceOutcome(false, Strings.Get("TemplateSourceChanged"));
        }

        var result = await run(new CommandRequest
        {
            FileName = "dotnet",
            Arguments = ["new", "install", plan.Source],
            Timeout = TimeSpan.FromMinutes(5),
        }, ct);
        var output = Tail(string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr);
        return result.Success
            ? new TemplateSourceOutcome(true, null, plan, output)
            : new TemplateSourceOutcome(false, Strings.Format("TemplateSourceFailed", output), plan, output);
    }

    private static TemplateSourceOutcome Store(string value, TemplateSourceForm form, string fingerprint)
    {
        var plan = new TemplateSourcePlan(
            Guid.NewGuid().ToString("N"),
            value,
            form,
            $"dotnet new install {value}",
            fingerprint,
            DateTime.UtcNow + Lifetime);
        Tokens[plan.Token] = plan;
        return new TemplateSourceOutcome(true, null, plan);
    }

    private static TemplateSourceOutcome Refused(string key) => new(false, Strings.Get(key));

    /// <summary>A hash of the local source's file names, sizes and write times; "missing" when it is gone.</summary>
    private static string Fingerprint(string path)
    {
        if (!Directory.Exists(path) && !File.Exists(path))
        {
            return "missing";
        }

        var entries = Directory.Exists(path)
            ? Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList()
            : [path];
        var text = string.Join("\n", entries.Select(e =>
        {
            var info = new FileInfo(e);
            return $"{Path.GetRelativePath(path, e)}|{(info.Exists ? info.Length : -1)}|{(info.Exists ? info.LastWriteTimeUtc.Ticks : 0)}";
        }));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static string Tail(string text) => text.Length <= 2000 ? text : text[^2000..];
}
