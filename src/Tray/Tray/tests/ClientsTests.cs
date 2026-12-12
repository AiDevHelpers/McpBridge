using System.Globalization;
using System.IO.Pipes;
using System.Text;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

// The Clients list: the tray asks the MCP server over the client admin pipe, and shows each client with its last use.
public sealed class ClientsTests
{
    private static readonly DateTime Registered = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Used = new(2026, 12, 1, 10, 30, 0, DateTimeKind.Utc);

    private static string UniquePipe() => ClientAdminWire.PipeNamePrefix + "test." + Guid.NewGuid().ToString("N");

    /// <summary>Serves one request on the pipe with the given reply. The server exists before this returns, so the client can connect.</summary>
    private static async Task ServeOnceAsync(string pipeName, string reply)
    {
        await using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using var connect = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await server.WaitForConnectionAsync(connect.Token);
        using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);
        using var writer = new StreamWriter(server, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        await reader.ReadLineAsync();
        await writer.WriteLineAsync(reply);
    }

    [Fact]
    public void ListShowsLastUsed()
    {
        var rows = ClientRows.From(
            new[] { new ClientSummary("a", "Used", Registered, Used), new ClientSummary("b", "Unused", Registered, null) },
            neverText: "Never",
            revokeText: "Revoke");

        Assert.Equal(Used.ToLocalTime().ToString("g", CultureInfo.CurrentCulture), rows[0].LastUsedText);
        Assert.Equal("Never", rows[1].LastUsedText);
        Assert.Equal("Revoke", rows[0].RevokeText);
        Assert.Equal("Used", rows[0].Name);
    }

    [Fact]
    public async Task ListComesBackThroughThePipe()
    {
        var pipe = UniquePipe();
        var serving = ServeOnceAsync(pipe, ClientAdminWire.EncodeListReply(new[] { new ClientSummary("a", "Used", Registered, Used) }));

        var listed = await ClientAdminPipe.ListAsync(pipe, CancellationToken.None);
        await serving;

        Assert.NotNull(listed);
        Assert.Equal(Used, listed!.Single().LastUsedUtc);
    }

    [Fact]
    public async Task RevokeIsAnsweredThroughThePipe()
    {
        var pipe = UniquePipe();
        var serving = ServeOnceAsync(pipe, ClientAdminWire.EncodeRevokeReply(true));

        Assert.True(await ClientAdminPipe.RevokeAsync(pipe, "a", CancellationToken.None));
        await serving;
    }

    [Fact]
    public async Task NoServerMeansUnavailable()
    {
        var pipe = UniquePipe();

        Assert.Null(await ClientAdminPipe.ListAsync(pipe, CancellationToken.None));
        Assert.False(await ClientAdminPipe.RevokeAsync(pipe, "a", CancellationToken.None));
    }
}
