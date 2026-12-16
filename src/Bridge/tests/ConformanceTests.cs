using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading.Tasks;
using AiDevHelpers.Bridge;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AiDevHelpers.Bridge.Tests;

/// <summary>
/// Runs the shared fixtures in conformance/fixtures.json against <see cref="BridgeServer"/>. The VS Code bridge
/// is held to the same fixtures on the TypeScript side.
/// </summary>
public sealed class ConformanceTests
{
    private sealed class SilentLogger : IBridgeLogger
    {
        public void LogDebug(string message) { }

        public void LogInfo(string message) { }

        public void LogError(string message) { }

        public void LogException(Exception exception) { }
    }

    public static IEnumerable<object[]> Fixtures()
    {
        var doc = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures.json")));
        foreach (var fixture in doc.Properties())
        {
            // A fixture may name the bridges it applies to ("visualstudio", "vscode"). Without the field it applies to all.
            if (fixture.Value is JObject body && body["bridges"] is JArray bridges && !IsForBridge(bridges, "visualstudio"))
            {
                continue;
            }

            yield return new object[] { fixture.Name };
        }
    }

    private static bool IsForBridge(JArray bridges, string bridge)
    {
        foreach (var name in bridges)
        {
            if ((string?)name == bridge)
            {
                return true;
            }
        }

        return false;
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task Reply_MatchesFixture(string name)
    {
        var doc = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures.json")));
        var fixture = (JObject)doc[name]!;

        var pipe = $"AiDevHelpers.VS.Conformance.{Guid.NewGuid():N}";
        using var server = new BridgeServer(
            pipe,
            (action, _) => Task.FromException<object>(new KeyNotFoundException($"Unknown action {action}")),
            () => null,
            new SilentLogger());
        server.Start();

        var raw = fixture["raw"] is JValue rawProp
            ? (string)rawProp!
            : fixture["request"]!.ToString(Newtonsoft.Json.Formatting.None);
        var reply = await SendLineAsync(pipe, raw);

        var root = JObject.Parse(reply);

        Assert.Equal((bool)fixture["ok"]!, (bool)root["ok"]!);
        foreach (var key in (JArray)fixture["reply_keys"]!)
        {
            Assert.True(root.ContainsKey((string)key!), $"reply is missing '{(string)key!}'");
        }
    }

    private static async Task<string> SendLineAsync(string pipeName, string line)
    {
        // The server listens on a background task; on a loaded CI runner the first connect can outrun it. Retry until it is up.
        NamedPipeClientStream? client = null;
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var attempt = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await attempt.ConnectAsync(500);
                client = attempt;
                break;
            }
            catch (TimeoutException) when (DateTime.UtcNow < deadline)
            {
                attempt.Dispose();
            }
        }

        using var connected = client!;
        using var reader = new StreamReader(connected, Encoding.UTF8, false, 1024, leaveOpen: true);
        using var writer = new StreamWriter(connected, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        await writer.WriteLineAsync(line);
        return await reader.ReadLineAsync() ?? string.Empty;
    }
}
