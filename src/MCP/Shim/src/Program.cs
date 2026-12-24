using System.Text;
using AiDevHelpers.MCP.Shim;

// The stdio MCP server a client starts. It relays each request to the single AiDevHelpers HTTP server, with this shim's approved token.
var serverUrl = new Uri(Environment.GetEnvironmentVariable("AIDEVHELPERS_MCP_URL") ?? "http://127.0.0.1:5058");
var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? Path.GetTempPath();
// Stdout carries only the JSON-RPC replies (written below through its own stream): the logger's console sink writes to Console.Out, so send that to stderr.
Console.SetOut(Console.Error);
// One vault per calling client (its parent program plus its initialize name): another client never reuses these tokens.
ShimLog.Initialize();
var parentExe = ParentProcess.ExePath();
var vaults = new ClientVaults(Path.Combine(localAppData, "AiDevHelpers", "shim"), new DpapiVaultProtector(), parentExe);
ShimLog.Write($"start pid={Environment.ProcessId} parent={parentExe} server={serverUrl}");
using var http = new HttpClient();
var authorizer = new ShimAuthorizer(http, serverUrl, vaults);
var chatSession = Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID");
var chatFolder = Environment.GetEnvironmentVariable("CLAUDE_PROJECT_DIR") ?? Environment.CurrentDirectory;
ShimLog.Write($"chat id {(chatSession is null ? "not given by the client" : "given")}");
var relay = new McpRelay(http, new Uri(serverUrl, "/mcp"), authorizer, chatSession, chatFolder);

var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
using var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
string? line;
while ((line = await stdin.ReadLineAsync()) is not null)
{
    if (line.Trim().Length == 0)
    {
        continue;
    }

    await relay.ForwardAsync(line, reply => stdout.WriteLineAsync(reply), CancellationToken.None);
}

using var closing = new CancellationTokenSource(TimeSpan.FromSeconds(3));
await relay.EndSessionAsync(closing.Token);

/// <summary>The vault's protection: DPAPI for this Windows user, so only this user's logon can read the tokens.</summary>
public sealed class DpapiVaultProtector : IVaultProtector
{
    public byte[] Protect(byte[] data) => System.Security.Cryptography.ProtectedData.Protect(data, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] data) => System.Security.Cryptography.ProtectedData.Unprotect(data, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
}
