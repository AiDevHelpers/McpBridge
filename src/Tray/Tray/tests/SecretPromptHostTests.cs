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
            }, TimeSpan.FromSeconds(30), () => DateTime.UtcNow, CancellationToken.None);

            var allowed = await Task.Run(() => new SecretPromptAsker(name, TimeSpan.FromSeconds(30)).Ask(Use(["a\nb"])));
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

            var allowed = await Task.Run(() => new SecretPromptAsker(name, TimeSpan.FromSeconds(30)).Ask(Use()));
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
            var serving = SecretPromptHost.ServeOnceAsync(server, (_, _) => throw new InvalidOperationException("window failed"), TimeSpan.FromSeconds(30), () => DateTime.UtcNow, CancellationToken.None);

            var allowed = await Task.Run(() => new SecretPromptAsker(name, TimeSpan.FromSeconds(30)).Ask(Use()));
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
            }, TimeSpan.FromSeconds(30), () => DateTime.UtcNow.AddMinutes(10), CancellationToken.None);

            var allowed = await Task.Run(() => new SecretPromptAsker(name, TimeSpan.FromSeconds(30)).Ask(Use()));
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
            var serving = SecretPromptHost.ServeOnceAsync(server, (_, _) => Task.FromResult(true), TimeSpan.FromSeconds(30), () => DateTime.UtcNow, CancellationToken.None);

            await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(5000);
            var line = System.Text.Encoding.UTF8.GetBytes("{\"kind\":\"something-else\"}\n");
            await client.WriteAsync(line);
            await client.FlushAsync();
            await serving;

            // The tray disposes the pipe once it has served a request (RunAsync does this). With no reply written, the asker reads
            // nothing. Disposing here stands in for that, so the read does not wait on a pipe nothing will write to.
            server.Dispose();
            var buffer = new byte[64];
            int read;
            try
            {
                read = await client.ReadAsync(buffer);
            }
            catch (IOException)
            {
                read = 0;
            }

            Assert.Equal(0, read);
        }
    }
}
