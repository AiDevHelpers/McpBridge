using AiDevHelpers.Common.Processes;
using AiDevHelpers.Helpers.ProjectHelper;
using Xunit;

namespace AiDevHelpers.Helpers.ProjectHelper.Tests;

public sealed class TemplateSourceInstallTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tsrc-" + Guid.NewGuid().ToString("N"));
    private readonly List<CommandRequest> _runs = [];

    public TemplateSourceInstallTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private Task<CommandResult> Run(CommandRequest request, CancellationToken ct)
    {
        _runs.Add(request);
        return Task.FromResult(new CommandResult { StdOut = "Success: installed." });
    }

    [Theory]
    [InlineData("Contoso.Templates")]
    [InlineData("Contoso.Templates::1.2.0")]
    public void APackageIdIsPlanned(string source)
    {
        var outcome = TemplateSourceInstall.Plan(source);

        Assert.True(outcome.Ok, outcome.Error);
        Assert.Equal(TemplateSourceForm.Package, outcome.Plan!.Form);
        Assert.Equal($"dotnet new install {source}", outcome.Plan.Command);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("a b")]
    [InlineData("x;rm")]
    [InlineData("Foo&Bar")]
    [InlineData("")]
    [InlineData("templates/mine")]
    public void UnsafeOrUnrecognisedSourcesAreRefused(string source)
    {
        var outcome = TemplateSourceInstall.Plan(source);

        Assert.False(outcome.Ok);
        Assert.Null(outcome.Plan);
        Assert.NotNull(outcome.Error);
    }

    [Fact]
    public void PlainHttpIsRefusedAndHttpsGitIsPlanned()
    {
        Assert.False(TemplateSourceInstall.Plan("http://example.com/templates.git").Ok);

        var outcome = TemplateSourceInstall.Plan("https://example.com/templates.git");

        Assert.True(outcome.Ok, outcome.Error);
        Assert.Equal(TemplateSourceForm.Git, outcome.Plan!.Form);
    }

    [Fact]
    public void ALocalFolderIsPlannedAsLocal()
    {
        var outcome = TemplateSourceInstall.Plan(_folder);

        Assert.True(outcome.Ok, outcome.Error);
        Assert.Equal(TemplateSourceForm.Local, outcome.Plan!.Form);
    }

    [Fact]
    public async Task ConfirmRefusesAFolderThatChangedAfterThePlanAndRunsNothing()
    {
        var plan = TemplateSourceInstall.Plan(_folder).Plan!;
        File.WriteAllText(Path.Combine(_folder, "added.txt"), "new");

        var outcome = await TemplateSourceInstall.ConfirmAsync(plan.Token, Run, CancellationToken.None);

        Assert.False(outcome.Ok);
        Assert.Empty(_runs);
    }

    [Fact]
    public async Task ConfirmRunsTheInstallOnceAndTheTokenIsSingleUse()
    {
        var plan = TemplateSourceInstall.Plan("Contoso.Templates").Plan!;

        var first = await TemplateSourceInstall.ConfirmAsync(plan.Token, Run, CancellationToken.None);
        var second = await TemplateSourceInstall.ConfirmAsync(plan.Token, Run, CancellationToken.None);

        Assert.True(first.Ok, first.Error);
        Assert.False(second.Ok);
        var run = Assert.Single(_runs);
        Assert.Equal("dotnet", run.FileName);
        Assert.Equal(new[] { "new", "install", "Contoso.Templates" }, run.Arguments);
    }

    [Fact]
    public async Task ConfirmRefusesAnUnknownToken()
    {
        var outcome = await TemplateSourceInstall.ConfirmAsync("no-such-token", Run, CancellationToken.None);

        Assert.False(outcome.Ok);
        Assert.Empty(_runs);
    }
}
