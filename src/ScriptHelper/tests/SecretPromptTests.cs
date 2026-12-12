using System.IO.Pipes;
using System.Text;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class SecretPromptTests
{
    private static SecretUseRequest Use(string secret = "GITHUB_TOKEN", string exe = @"C:\Tools\git.exe", string[]? args = null, string host = "github.com", string delivery = "stdin") =>
        new("proj", @"C:\repo", secret, exe, args ?? ["push", "origin"], host, delivery);

    [Fact]
    public void TheDisplayShowsSecretCommandArgumentsHostAndDelivery()
    {
        var display = SecretPromptText.Display(Use());

        Assert.Equal("GITHUB_TOKEN", display.Secret);
        Assert.Equal(@"C:\Tools\git.exe", display.Executable);
        Assert.Equal("push origin", display.Arguments);
        Assert.Equal("github.com", display.Host);
        Assert.Equal("stdin", display.Delivery);
    }

    [Fact]
    public void ControlAndDirectionCharactersAreMadeVisibleOrDropped()
    {
        var display = SecretPromptText.Display(Use(args: ["a\r\nb", "\u202Eevil", "tab\there"]));

        Assert.DoesNotContain('\r', display.Arguments);
        Assert.DoesNotContain('\n', display.Arguments);
        Assert.DoesNotContain('\u202E', display.Arguments);
        Assert.DoesNotContain('\t', display.Arguments);
    }

    [Fact]
    public void LongTextIsCutAndSaysSo()
    {
        var display = SecretPromptText.Display(Use(args: [new string('x', 5000)]));

        Assert.True(display.Arguments.Length <= SecretPromptText.MaxFieldChars + 1);
        Assert.EndsWith("…", display.Arguments);
    }

    [Fact]
    public void TheDigestChangesWithAnyDisplayedField()
    {
        var baseline = SecretPromptText.Digest(SecretPromptText.Display(Use()));

        Assert.NotEqual(baseline, SecretPromptText.Digest(SecretPromptText.Display(Use(secret: "OTHER"))));
        Assert.NotEqual(baseline, SecretPromptText.Digest(SecretPromptText.Display(Use(exe: @"C:\Tools\curl.exe"))));
        Assert.NotEqual(baseline, SecretPromptText.Digest(SecretPromptText.Display(Use(args: ["push", "--force"]))));
        Assert.NotEqual(baseline, SecretPromptText.Digest(SecretPromptText.Display(Use(host: "evil.example"))));
        Assert.NotEqual(baseline, SecretPromptText.Digest(SecretPromptText.Display(Use(delivery: "env:TOKEN"))));
        Assert.Equal(baseline, SecretPromptText.Digest(SecretPromptText.Display(Use())));
    }

    [Fact]
    public void FieldBoundariesCannotBeShiftedToKeepTheSameDigest()
    {
        var a = SecretPromptText.Digest(SecretPromptText.Display(Use(secret: "AB", exe: @"C:\C.exe")));
        var b = SecretPromptText.Digest(SecretPromptText.Display(Use(secret: "A", exe: @"BC:\C.exe")));

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void RequestAndReplyRoundTripAndGarbageIsRefused()
    {
        var request = new SecretPromptRequest("n1", SecretPromptText.Display(Use()), DateTime.UtcNow.AddSeconds(30));

        var back = SecretPromptWire.DecodeRequest(SecretPromptWire.Encode(request))!;
        Assert.Equal(request.Nonce, back.Nonce);
        Assert.Equal(request.Display, back.Display);

        var reply = SecretPromptWire.DecodeReply(SecretPromptWire.Encode(new SecretPromptReply("n1", "abc", true)))!;
        Assert.True(reply.Approved);

        Assert.Null(SecretPromptWire.DecodeRequest("nope"));
        Assert.Null(SecretPromptWire.DecodeReply("{\"nonce\":1}"));
    }

    private static async Task<(string Pipe, Task Serving)> Serve(Func<string, SecretPromptRequest?, string?> answer)
    {
        var name = "AiDevHelpers.SecretPrompt.test" + Guid.NewGuid().ToString("N");
        var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var serving = Task.Run(async () =>
        {
            try
            {
                await server.WaitForConnectionAsync();
                using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);
                using var writer = new StreamWriter(server, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
                var line = (await reader.ReadLineAsync())!;
                var reply = answer(line, SecretPromptWire.DecodeRequest(line));
                if (reply is not null)
                    await writer.WriteLineAsync(reply);
            }
            catch (IOException)
            {
                // The asker closes its end as soon as it has its reply, so flushing or disposing here can hit a broken pipe.
                // The tests assert on what the asker returned, not on this side of the pipe.
            }
            finally
            {
                server.Dispose();
            }
        });
        await Task.Yield();
        return (name, serving);
    }

    [Fact]
    public async Task AnApprovedReplyThatEchoesTheNonceAndDigestAllowsTheUse()
    {
        var (pipe, serving) = await Serve((_, r) => SecretPromptWire.Encode(new SecretPromptReply(r!.Nonce, SecretPromptText.Digest(r.Display), true)));

        Assert.True(new SecretPromptAsker(pipe, TimeSpan.FromSeconds(5)).Ask(Use()));
        await serving;
    }

    [Fact]
    public async Task ADenialAnUnansweredPromptAndAWrongDigestOrNonceAllDeny()
    {
        var (denied, s1) = await Serve((_, r) => SecretPromptWire.Encode(new SecretPromptReply(r!.Nonce, SecretPromptText.Digest(r.Display), false)));
        Assert.False(new SecretPromptAsker(denied, TimeSpan.FromSeconds(5)).Ask(Use()));
        await s1;

        var (silent, s2) = await Serve((_, _) => null);
        Assert.False(new SecretPromptAsker(silent, TimeSpan.FromSeconds(5)).Ask(Use()));
        await s2;

        var (wrongDigest, s3) = await Serve((_, r) => SecretPromptWire.Encode(new SecretPromptReply(r!.Nonce, "different", true)));
        Assert.False(new SecretPromptAsker(wrongDigest, TimeSpan.FromSeconds(5)).Ask(Use()));
        await s3;

        var (wrongNonce, s4) = await Serve((_, r) => SecretPromptWire.Encode(new SecretPromptReply("other", SecretPromptText.Digest(r!.Display), true)));
        Assert.False(new SecretPromptAsker(wrongNonce, TimeSpan.FromSeconds(5)).Ask(Use()));
        await s4;
    }

    [Fact]
    public void NoTrayMeansDeny()
    {
        Assert.False(new SecretPromptAsker("AiDevHelpers.SecretPrompt.nobody" + Guid.NewGuid().ToString("N"), TimeSpan.FromMilliseconds(300)).Ask(Use()));
    }

    [Fact]
    public async Task ThePromptNeverCarriesTheSecretValueOnlyItsName()
    {
        string? seen = null;
        var (pipe, serving) = await Serve((line, _) =>
        {
            seen = line;
            return null;
        });

        new SecretPromptAsker(pipe, TimeSpan.FromSeconds(2)).Ask(Use(args: ["--user", "x"]));
        await serving;

        Assert.Contains("GITHUB_TOKEN", seen);
        Assert.DoesNotContain("ghp_", seen);
    }
}
