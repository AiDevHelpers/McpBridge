using System.IO;
using System.IO.Pipes;
using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class SecretPromptHostTests
{
    private static SecretUseRequest Use(string[]? args = null) => new("p", @"C:\repo", "TOKEN", @"C:\Tools\git.exe", args ?? ["push"], "github.com", "stdin");

    private static (string Name, NamedPipeServerStream Server) NewPipe()
    {
        var name = "AiDevHelpers.SecretPrompt.test" + Guid.NewGuid().ToString("N");
        return (name, new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous));
    }

    [Fact]
    public async Task AnAnswerOfYesReachesTheAskerAndTheDecisionSeesCleanedText()
    {
        var (name, server) = NewPipe();
        SecretPromptDisplay? shown = null;
        using (server)
        {
            var serving = SecretPromptHost.ServeOnceAsync(server, (display, _) =>
            {
                shown = display;
                return Task.FromResult(true);
            }, TimeSpan.FromSeconds(5), () => DateTime.UtcNow, CancellationToken.None);

            var allowed = await Task.Run(() => new SecretPromptAsker(name, TimeSpan.FromSeconds(5)).Ask(Use(["a\nb"])));
            await serving;

            Assert.True(allowed);
            Assert.DoesNotContain('\n', shown!.Arguments);
        }
    }

    [Fact]
    public async Task AnUnansweredPromptDeniesWhenItsTimeRunsOut()
    {
        var (name, server) = NewPipe();
        using (server)
        {
            var serving = SecretPromptHost.ServeOnceAsync(server, (_, _) => new TaskCompletionSource<bool>().Task, TimeSpan.FromMilliseconds(300), () => DateTime.UtcNow, CancellationToken.None);

            var allowed = await Task.Run(() => new SecretPromptAsker(name, TimeSpan.FromSeconds(5)).Ask(Use()));
            await serving;

            Assert.False(allowed);
        }
    }

    [Fact]
    public async Task AFailingDecisionDenies()
    {
        var (name, server) = NewPipe();
        using (server)
        {
            var serving = SecretPromptHost.ServeOnceAsync(server, (_, _) => throw new InvalidOperationException("window failed"), TimeSpan.FromSeconds(5), () => DateTime.UtcNow, CancellationToken.None);

            var allowed = await Task.Run(() => new SecretPromptAsker(name, TimeSpan.FromSeconds(5)).Ask(Use()));
            await serving;

            Assert.False(allowed);
        }
    }

    [Fact]
    public async Task AnExpiredRequestIsDeniedWithoutAsking()
    {
        var (name, server) = NewPipe();
        var asked = false;
        using (server)
        {
            var serving = SecretPromptHost.ServeOnceAsync(server, (_, _) =>
            {
                asked = true;
                return Task.FromResult(true);
            }, TimeSpan.FromSeconds(5), () => DateTime.UtcNow.AddMinutes(10), CancellationToken.None);

            var allowed = await Task.Run(() => new SecretPromptAsker(name, TimeSpan.FromSeconds(5)).Ask(Use()));
            await serving;

            Assert.False(allowed);
            Assert.False(asked);
        }
    }

    [Fact]
    public async Task ALineThatIsNotAPromptGetsNoReply()
    {
        var (name, server) = NewPipe();
        using (server)
        {
            var serving = SecretPromptHost.ServeOnceAsync(server, (_, _) => Task.FromResult(true), TimeSpan.FromSeconds(5), () => DateTime.UtcNow, CancellationToken.None);

            await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(5000);
            using var writer = new StreamWriter(client, new System.Text.UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, System.Text.Encoding.UTF8, false, 1024, leaveOpen: true);
            await writer.WriteLineAsync("{\"kind\":\"something-else\"}");
            var reply = await reader.ReadLineAsync();
            await serving;

            Assert.Null(reply);
        }
    }
}
