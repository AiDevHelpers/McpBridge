using System.IO.Compression;
using System.Text.Json;

namespace AiDevHelpers.Helpers.PackageHelper;

/// <summary>Which target frameworks a package version supports. The planner asks this before it offers a version to a .NET Framework project.</summary>
public interface IPackageSupport
{
    Task<IReadOnlyList<string>> FrameworksAsync(string id, string version, CancellationToken ct = default);
}

/// <summary>
/// Reads support from NuGet. The registration catalog entry lists the dependency groups; the .nupkg lists its lib and ref folders.
/// A version supports a framework when either source names a compatible target.
/// </summary>
public sealed class NuGetPackageSupport(HttpClient http) : IPackageSupport
{
    public async Task<IReadOnlyList<string>> FrameworksAsync(string id, string version, CancellationToken ct = default)
    {
        var found = new List<string>();
        var lowerId = id.ToLowerInvariant();
        var lowerVersion = version.ToLowerInvariant();

        var leaf = await GetJsonAsync($"https://api.nuget.org/v3/registration5-gz-semver2/{lowerId}/{lowerVersion}.json", ct);
        if (leaf is not null && leaf.Value.TryGetProperty("catalogEntry", out var catalog) && catalog.ValueKind == JsonValueKind.String)
        {
            var entry = await GetJsonAsync(catalog.GetString()!, ct);
            if (entry is not null && entry.Value.TryGetProperty("dependencyGroups", out var groups))
            {
                foreach (var group in groups.EnumerateArray())
                {
                    if (group.TryGetProperty("targetFramework", out var tfm) && tfm.GetString() is { Length: > 0 } name)
                    {
                        found.Add(name);
                    }
                }
            }
        }

        found.AddRange(await LibFoldersAsync(lowerId, lowerVersion, ct));
        return found;
    }

    private async Task<IEnumerable<string>> LibFoldersAsync(string lowerId, string lowerVersion, CancellationToken ct)
    {
        using var response = await http.GetAsync($"https://api.nuget.org/v3-flatcontainer/{lowerId}/{lowerVersion}/{lowerId}.{lowerVersion}.nupkg", ct);
        if (!response.IsSuccessStatusCode)
        {
            return [];
        }

        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        return zip.Entries
            .Select(e => e.FullName.Replace('\\', '/').Split('/'))
            .Where(parts => parts.Length > 2 && (parts[0] == "lib" || parts[0] == "ref"))
            .Select(parts => parts[1])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task<JsonElement?> GetJsonAsync(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var body = await response.Content.ReadAsByteArrayAsync(ct);
        using var source = new MemoryStream(body);
        // The registration URLs send gzip even to a client that did not ask for it and will not decompress it.
        await using Stream json = body is [0x1F, 0x8B, ..] ? new GZipStream(source, CompressionMode.Decompress) : source;
        using var doc = await JsonDocument.ParseAsync(json, cancellationToken: ct);
        return doc.RootElement.Clone();
    }
}

/// <summary>Framework compatibility for the .NET Framework targets the planner restricts.</summary>
public static class FrameworkCompatibility
{
    /// <summary>True when a package target (lib folder or dependency group name) works for a project framework such as net48.</summary>
    public static bool Supports(IEnumerable<string> packageTargets, string projectFramework)
    {
        var want = Normalize(projectFramework);
        return want is not null && packageTargets.Select(Normalize).Any(have => have is { } h && Covers(h, want.Value));
    }

    // A target covers a project when it is the same family and not newer, or netstandard2.0 or older for .NET Framework.
    private static bool Covers((string Family, Version Version) have, (string Family, Version Version) want)
    {
        if (want.Family == "netframework")
        {
            return (have.Family == "netframework" && have.Version <= want.Version)
                || (have.Family == "netstandard" && have.Version <= new Version(2, 0));
        }

        return have.Family == want.Family && have.Version <= want.Version;
    }

    /// <summary>Maps net48, net8.0, .NETFramework4.8, .NETStandard2.0 and similar names to a family and version.</summary>
    public static (string Family, Version Version)? Normalize(string name)
    {
        var s = name.Trim().ToLowerInvariant();
        if (s.StartsWith(".netframework", StringComparison.Ordinal))
        {
            var v = s[".netframework".Length..];
            var at = v.IndexOf("version=v", StringComparison.Ordinal);
            v = at >= 0 ? v[(at + "version=v".Length)..] : v.TrimStart('v');
            return Version.TryParse(v, out var fx) ? ("netframework", fx) : null;
        }

        if (s.StartsWith("net", StringComparison.Ordinal) && s.Length > 3 && char.IsDigit(s[3]))
        {
            var digits = s[3..];
            if (digits.Contains('.'))
            {
                return Version.TryParse(digits, out var core) ? ("netcoreapp", core) : null;
            }

            return digits.Length >= 2 && int.TryParse(digits, out _) ? ("netframework", NetFrameworkVersion(digits)) : null;
        }

        if (s.StartsWith(".netstandard", StringComparison.Ordinal) || s.StartsWith("netstandard", StringComparison.Ordinal))
        {
            var start = s.IndexOf("netstandard", StringComparison.Ordinal) + "netstandard".Length;
            var v = s[start..].TrimStart('.');
            return Version.TryParse(v, out var ns) ? ("netstandard", ns) : null;
        }

        return null;
    }

    // net48 is 4.8; the digits run together, so net472 is 4.7.2.
    private static Version NetFrameworkVersion(string digits) => digits.Length switch
    {
        2 => new Version(int.Parse(digits[0..1]), int.Parse(digits[1..2])),
        3 => new Version(int.Parse(digits[0..1]), int.Parse(digits[1..2]), int.Parse(digits[2..3])),
        _ => new Version(0, 0),
    };

}
