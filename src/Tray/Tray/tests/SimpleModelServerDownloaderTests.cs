using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class SimpleModelServerDownloaderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sms-download-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class Handler(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(respond(request.RequestUri!));
    }

    private static HttpResponseMessage Text(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Bytes(byte[] body) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    private const string ApiUrl = "https://api.github.com/repos/AiDevHelpers/SimpleModelServer/releases/latest";
    private const string InstallerUrl = "https://example.test/SimpleModelServer-Setup-0.1.0.exe";
    private const string SumsUrl = "https://example.test/SHA256SUMS.txt";

    private static string ReleaseJson(string tag = "v0.1.0", bool draft = false) => $$"""
        {
          "tag_name": "{{tag}}",
          "draft": {{(draft ? "true" : "false")}},
          "prerelease": false,
          "assets": [
            { "name": "SimpleModelServer-Setup-0.1.0.exe", "browser_download_url": "{{InstallerUrl}}" },
            { "name": "SHA256SUMS.txt", "browser_download_url": "{{SumsUrl}}" }
          ]
        }
        """;

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    [Fact]
    public void Checksums_parse_name_to_lower_case_hash_and_skip_blank_lines()
    {
        var sums = SimpleModelServerDownloader.ParseChecksums("ABCDEF  one.exe\n\n123456  two.exe\r\n");

        Assert.Equal("abcdef", sums["one.exe"]);
        Assert.Equal("123456", sums["two.exe"]);
        Assert.Equal(2, sums.Count);
    }

    [Fact]
    public async Task Latest_release_gives_the_version_and_both_asset_urls()
    {
        var http = new HttpClient(new Handler(url => url == new Uri(ApiUrl) ? Text(ReleaseJson()) : throw new InvalidOperationException(url.ToString())));

        var release = await new SimpleModelServerDownloader(http).GetLatestAsync(CancellationToken.None);

        Assert.NotNull(release);
        Assert.Equal("0.1.0", release!.Version);
        Assert.Equal(new Uri(InstallerUrl), release.InstallerUrl);
        Assert.Equal(new Uri(SumsUrl), release.ChecksumsUrl);
    }

    [Fact]
    public async Task A_draft_release_is_not_used()
    {
        var http = new HttpClient(new Handler(_ => Text(ReleaseJson(draft: true))));

        Assert.Null(await new SimpleModelServerDownloader(http).GetLatestAsync(CancellationToken.None));
    }

    [Fact]
    public async Task No_release_published_gives_null()
    {
        var http = new HttpClient(new Handler(_ => Text("{}", HttpStatusCode.NotFound)));

        Assert.Null(await new SimpleModelServerDownloader(http).GetLatestAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_matching_installer_is_kept()
    {
        var installer = Encoding.UTF8.GetBytes("setup-bytes");
        var sums = $"{Sha(installer)}  SimpleModelServer-Setup-0.1.0.exe\n";
        var http = new HttpClient(new Handler(url => url.ToString() == SumsUrl ? Text(sums) : Bytes(installer)));
        var release = new SimpleModelServerRelease("0.1.0", new Uri(InstallerUrl), new Uri(SumsUrl));

        var path = await new SimpleModelServerDownloader(http).DownloadVerifiedAsync(release, _folder, CancellationToken.None);

        Assert.Equal(installer, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task A_mismatched_installer_is_deleted_and_throws()
    {
        var installer = Encoding.UTF8.GetBytes("tampered");
        var sums = $"{Sha(Encoding.UTF8.GetBytes("original"))}  SimpleModelServer-Setup-0.1.0.exe\n";
        var http = new HttpClient(new Handler(url => url.ToString() == SumsUrl ? Text(sums) : Bytes(installer)));
        var release = new SimpleModelServerRelease("0.1.0", new Uri(InstallerUrl), new Uri(SumsUrl));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new SimpleModelServerDownloader(http).DownloadVerifiedAsync(release, _folder, CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(_folder, "SimpleModelServer-Setup-0.1.0.exe")));
    }

    [Fact]
    public async Task An_installer_missing_from_the_checksum_list_throws()
    {
        var http = new HttpClient(new Handler(url => url.ToString() == SumsUrl ? Text("abc  other.exe\n") : Bytes([])));
        var release = new SimpleModelServerRelease("0.1.0", new Uri(InstallerUrl), new Uri(SumsUrl));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new SimpleModelServerDownloader(http).DownloadVerifiedAsync(release, _folder, CancellationToken.None));
    }
}
