using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace AiDevHelpers.Tray;

/// <summary>The latest published SimpleModelServer release: its version, installer, and the checksum list for it.</summary>
public sealed record SimpleModelServerRelease(string Version, Uri InstallerUrl, Uri ChecksumsUrl);

/// <summary>
/// Gets the latest SimpleModelServer release from GitHub, downloads its installer and checks the SHA-256 against
/// SHA256SUMS.txt from the same release. An installer that does not match is deleted and never run.
/// </summary>
public sealed class SimpleModelServerDownloader(HttpClient http, string owner = "AiDevHelpers", string repo = "SimpleModelServer")
{
    private const string ChecksumsName = "SHA256SUMS.txt";
    private static readonly Regex TagPattern = new(@"^v(\d+\.\d+\.\d+)$", RegexOptions.CultureInvariant);

    /// <summary>The installer's file name for a version.</summary>
    public static string InstallerName(string version) => $"SimpleModelServer-Setup-{version}.exe";

    /// <summary>The latest release, or null when none is published or its tag or assets are not usable.</summary>
    public async Task<SimpleModelServerRelease?> GetLatestAsync(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{owner}/{repo}/releases/latest");
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("AiDevHelpers-Tray", "1.0"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var dto = await JsonSerializer.DeserializeAsync<ReleaseDto>(stream, cancellationToken: ct).ConfigureAwait(false);
        if (dto is null || dto.Draft || dto.Prerelease || dto.TagName is null)
        {
            return null;
        }

        var match = TagPattern.Match(dto.TagName);
        if (!match.Success)
        {
            return null;
        }

        var version = match.Groups[1].Value;
        var installer = dto.Assets?.FirstOrDefault(a => a.Name == InstallerName(version));
        var sums = dto.Assets?.FirstOrDefault(a => a.Name == ChecksumsName);
        if (installer?.BrowserDownloadUrl is null || sums?.BrowserDownloadUrl is null
            || !Uri.TryCreate(installer.BrowserDownloadUrl, UriKind.Absolute, out var installerUrl)
            || !Uri.TryCreate(sums.BrowserDownloadUrl, UriKind.Absolute, out var sumsUrl))
        {
            throw new InvalidDataException(Strings.Format("SmsNoAsset", dto.TagName));
        }

        return new SimpleModelServerRelease(version, installerUrl, sumsUrl);
    }

    /// <summary>Downloads the installer into <paramref name="folder"/> and returns its path. Throws, and deletes the file, when its SHA-256 is not the one listed.</summary>
    public async Task<string> DownloadVerifiedAsync(SimpleModelServerRelease release, string folder, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        var sums = ParseChecksums(await http.GetStringAsync(release.ChecksumsUrl, ct).ConfigureAwait(false));
        var name = InstallerName(release.Version);
        if (!sums.TryGetValue(name, out var expected))
        {
            throw new InvalidDataException(Strings.Format("SmsChecksumMissing", name));
        }

        var path = Path.Combine(folder, name);
        using (var response = await http.GetAsync(release.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var target = File.Create(path);
            await source.CopyToAsync(target, ct).ConfigureAwait(false);
        }

        if (!string.Equals(Sha256(path), expected, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(path);
            throw new InvalidDataException(Strings.Format("SmsChecksumMismatch", name));
        }

        return path;
    }

    /// <summary>Parses SHA256SUMS.txt ("hash  name" per line) into name to lower-case hash.</summary>
    public static Dictionary<string, string> ParseChecksums(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2)
            {
                result[parts[1].Trim()] = parts[0].ToLowerInvariant();
            }
        }

        return result;
    }

    /// <summary>The lower-case SHA-256 of a file.</summary>
    public static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return AiDevHelpers.Common.Sha256Hex.OfStream(stream).ToLowerInvariant();
    }

    /// <summary>Runs the installer silently with administrator rights (one UAC prompt) and returns its exit code.</summary>
    public static async Task<int> RunInstallerAsync(string installerPath, CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo(installerPath, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART")
        {
            UseShellExecute = true,
            Verb = "runas",
        };
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException(Strings.Get("ScNotStarted"));
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        return process.ExitCode;
    }

    /// <summary>The router's port, as SimpleModelServer documents it.</summary>
    public const string RouterVersionUrl = "http://127.0.0.1:11435/api/version";

    /// <summary>The version the running SimpleModelServer reports from GET /api/version, or null when it is not running or does not answer.</summary>
    public static async Task<string?> ReportedVersionAsync(HttpClient http, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(RouterVersionUrl, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            return document.RootElement.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.String
                ? version.GetString()
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The SimpleModelServer service's state, or null when the service is not installed.</summary>
    public static ServiceControllerStatus? ServiceStatus()
    {
        try
        {
            using var controller = new ServiceController("SimpleModelServer");
            return controller.Status;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private sealed class ReleaseDto
    {
        [JsonPropertyName("tag_name")] public string? TagName { get; init; }
        [JsonPropertyName("draft")] public bool Draft { get; init; }
        [JsonPropertyName("prerelease")] public bool Prerelease { get; init; }
        [JsonPropertyName("assets")] public List<AssetDto>? Assets { get; init; }
    }

    private sealed class AssetDto
    {
        [JsonPropertyName("name")] public string? Name { get; init; }
        [JsonPropertyName("browser_download_url")] public string? BrowserDownloadUrl { get; init; }
    }
}
