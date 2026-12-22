using System.IO.Compression;
using System.Net;
using System.Text;
using AiDevHelpers.Helpers.PackageHelper;
using Xunit;

namespace AiDevHelpers.Helpers.PackageHelper.Tests;

public sealed class PackageSupportTests
{
    [Fact]
    public async Task FrameworksAsyncReadsGzipBodiesFromAClientThatDoesNotDecompress()
    {
        using var http = new HttpClient(new GzipRegistry());

        var found = await new NuGetPackageSupport(http).FrameworksAsync("Sample", "1.0.0");

        Assert.Equal([".NETStandard2.0"], found);
    }

    // The registration URLs answer with gzip bytes whether or not the client asked for them.
    private sealed class GzipRegistry : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            if (url.EndsWith(".nupkg", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            var json = url.Contains("registration5", StringComparison.Ordinal)
                ? """{"catalogEntry":"https://api.nuget.org/v3/catalog0/sample.json"}"""
                : """{"dependencyGroups":[{"targetFramework":".NETStandard2.0"}]}""";

            var body = new MemoryStream();
            using (var gzip = new GZipStream(body, CompressionMode.Compress, leaveOpen: true))
            {
                gzip.Write(Encoding.UTF8.GetBytes(json));
            }

            return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(body.ToArray()) });
        }
    }
}
