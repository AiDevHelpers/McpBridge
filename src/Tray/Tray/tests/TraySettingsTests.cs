using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class RepoEditionChoiceTests
{
    [Fact]
    public void FollowGlobalSavesNoOverride()
    {
        Assert.Null(RepoEditionChoice.ToSaved("Follow"));
    }

    [Fact]
    public void InsidersSavesTheOverride()
    {
        Assert.Equal("Insiders", RepoEditionChoice.ToSaved("Insiders"));
    }

    [Fact]
    public void NoSavedOverrideShowsFollowGlobal()
    {
        Assert.Equal("Follow", RepoEditionChoice.FromSaved(null));
    }

    [Fact]
    public void A_saved_override_shows_itself()
    {
        Assert.Equal("Normal", RepoEditionChoice.FromSaved("Normal"));
    }
}

public sealed class GlobalEditionReplyTests
{
    [Fact]
    public void OkIsSuccess()
    {
        var result = GlobalEditionReply.Parse("ok");

        Assert.True(result.Ok);
        Assert.Equal(string.Empty, result.Message);
    }

    [Fact]
    public void A_refusal_gives_the_service_message()
    {
        var result = GlobalEditionReply.Parse("refused edition must be Normal or Insiders.");

        Assert.False(result.Ok);
        Assert.Equal("edition must be Normal or Insiders.", result.Message);
    }

    [Fact]
    public void AnUnexpectedReplyIsAFailure()
    {
        Assert.False(GlobalEditionReply.Parse("what").Ok);
    }
}

public sealed class TraySettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "AiDevHelpers.Tests", Guid.NewGuid().ToString("N"));

    public TraySettingsTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Path_() => Path.Combine(_dir, "tray-settings.json");

    [Fact]
    public void AMissingFileOpensTheWindowOnStart()
    {
        Assert.Equal(StartupMode.Open, TraySettings.Read(Path_()).Startup);
    }

    [Fact]
    public void TheChosenModeIsSavedAndRead()
    {
        TraySettings.Write(Path_(), StartupMode.Tray);

        Assert.Equal(StartupMode.Tray, TraySettings.Read(Path_()).Startup);
    }

    [Fact]
    public void SignInIsSavedAsTheLiteralSignin()
    {
        TraySettings.Write(Path_(), StartupMode.SignIn);

        Assert.Contains("\"startup\":\"signin\"", File.ReadAllText(Path_()));
    }

    [Fact]
    public void AHandWrittenSigninReadsAsSignIn()
    {
        File.WriteAllText(Path_(), """{"startup":"signin"}""");

        Assert.Equal(StartupMode.SignIn, TraySettings.Read(Path_()).Startup);
    }

    [Fact]
    public void AnUnknownModeFallsBackToOpen()
    {
        File.WriteAllText(Path_(), """{"startup":"sideways"}""");

        Assert.Equal(StartupMode.Open, TraySettings.Read(Path_()).Startup);
    }

    [Fact]
    public void SavingTheModeKeepsOtherKeys()
    {
        File.WriteAllText(Path_(), """{"startup":"open","visualStudioEdition":"Insiders"}""");

        TraySettings.Write(Path_(), StartupMode.Tray);

        Assert.Contains("\"visualStudioEdition\":\"Insiders\"", File.ReadAllText(Path_()));
        Assert.Equal(StartupMode.Tray, TraySettings.Read(Path_()).Startup);
    }

    [Fact]
    public void TheEditionIsSavedAndRead()
    {
        TraySettings.WriteEdition(Path_(), "Insiders");

        Assert.Equal("Insiders", TraySettings.ReadEdition(Path_()));
    }

    [Fact]
    public void SavingTheEditionKeepsTheStartupMode()
    {
        TraySettings.Write(Path_(), StartupMode.Minimized);

        TraySettings.WriteEdition(Path_(), "Insiders");

        Assert.Equal(StartupMode.Minimized, TraySettings.Read(Path_()).Startup);
    }

    [Fact]
    public void NoEditionSavedReadsAsNull()
    {
        Assert.Null(TraySettings.ReadEdition(Path_()));
    }

    [Fact]
    public void AnUnreadableFileFallsBackToOpen()
    {
        File.WriteAllText(Path_(), "not json");

        Assert.Equal(StartupMode.Open, TraySettings.Read(Path_()).Startup);
    }
}
