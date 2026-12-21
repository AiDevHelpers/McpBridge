namespace AiDevHelpers.Helpers.TerminalControl.Tests;

using AiDevHelpers.Helpers.TerminalControl.Core;

using Xunit;

public sealed class PwshLocatorTests
{
    [Fact]
    public void A_pwsh_on_the_path_is_found_before_the_fallback_folders()
    {
        var found = PwshLocator.Find(
            pathValue: "C:\\onpath",
            fallbackDirs: new[] { "C:\\fallback" },
            exists: p => p == "C:\\onpath\\pwsh.exe" || p == "C:\\fallback\\pwsh.exe");

        Assert.Equal("C:\\onpath\\pwsh.exe", found);
    }

    [Fact]
    public void Without_a_path_entry_the_fallback_folder_is_used()
    {
        var found = PwshLocator.Find(
            pathValue: "",
            fallbackDirs: new[] { "C:\\fallback" },
            exists: p => p == "C:\\fallback\\pwsh.exe");

        Assert.Equal("C:\\fallback\\pwsh.exe", found);
    }

    [Fact]
    public void When_pwsh_is_nowhere_the_error_names_the_places_it_looked()
    {
        var ex = Assert.Throws<FileNotFoundException>(() =>
            PwshLocator.Find(pathValue: "C:\\a;C:\\b", fallbackDirs: new[] { "C:\\c" }, exists: _ => false));

        Assert.Contains("C:\\a", ex.Message);
        Assert.Contains("C:\\c", ex.Message);
    }
}
