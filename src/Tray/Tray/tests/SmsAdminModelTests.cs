using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class SmsAdminModelTests
{
    [Fact]
    public void AgentNames_lists_the_agent_keys_in_order()
    {
        const string json = """{"global":{},"agents":{"code":{},"debug":{},"planning":{}}}""";

        Assert.Equal(["code", "debug", "planning"], SmsAdminParser.AgentNames(json));
    }

    [Fact]
    public void DraftModes_are_the_server_draft_modes()
    {
        Assert.Equal(["Preview", "Cleanup", "Both", "None", "Verify"], SmsAdminParser.DraftModes);
    }

    [Fact]
    public void NumberFor_reads_a_setting_text_as_a_number_and_blank_as_none()
    {
        Assert.Equal(11435.0, SmsAdminParser.NumberFor("11435"));
        Assert.Null(SmsAdminParser.NumberFor(""));
        Assert.Null(SmsAdminParser.NumberFor("auto"));
    }

    [Fact]
    public void AgentNames_is_empty_for_a_response_without_agents()
    {
        Assert.Empty(SmsAdminParser.AgentNames("not json"));
    }

    private const string ConfigJson = """
        {
          "global": {
            "routerPort": 11435, "routerHost": "localhost", "routerModelName": "HelperModel",
            "draftModel": "d", "mainModel": "m", "embedModel": "e", "configurationId": 2,
            "contextSize": 8192, "defaultAgentType": "code", "draftMode": "Preview",
            "gpuLayers": "auto", "cpuThreads": "4", "trustedApiKeys": []
          },
          "profiles": [ { "id": 1, "nickname": "Small", "isDefault": false, "mainModel": "s" },
                        { "id": 2, "nickname": "Big", "isDefault": true, "mainModel": "b" } ],
          "modelCount": 3
        }
        """;

    [Fact]
    public void ParseConfig_reads_global_values_and_profiles()
    {
        SmsGlobalSettings? settings = SmsAdminParser.ParseConfig(ConfigJson);

        Assert.NotNull(settings);
        Assert.Equal("localhost", settings!.RouterHost);
        Assert.Equal("11435", settings.RouterPort);
        Assert.Equal("m", settings.MainModel);
        Assert.Equal("2", settings.ConfigurationId);
        Assert.Equal("auto", settings.GpuLayers);
        Assert.Equal("4", settings.CpuThreads);
        Assert.Equal(2, settings.Profiles.Count);
        Assert.Equal("Big", settings.Profiles[1].Nickname);
        Assert.True(settings.Profiles[1].IsDefault);
    }

    [Fact]
    public void ParseConfig_returns_null_when_there_is_no_global_section()
    {
        Assert.Null(SmsAdminParser.ParseConfig("{ \"agents\": {} }"));
        Assert.Null(SmsAdminParser.ParseConfig("not json"));
    }

    [Fact]
    public void Changed_lists_only_the_edited_settings()
    {
        SmsGlobalSettings before = SmsAdminParser.ParseConfig(ConfigJson)!;
        SmsGlobalSettings after = before with { RouterPort = "11436", ContextSize = "8192" };

        var changes = SmsAdminParser.Changed(before, after);

        Assert.Single(changes);
        Assert.Equal(("routerPort", "11436"), changes[0]);
    }

    [Fact]
    public void Changed_is_empty_when_nothing_was_edited()
    {
        SmsGlobalSettings before = SmsAdminParser.ParseConfig(ConfigJson)!;

        Assert.Empty(SmsAdminParser.Changed(before, before));
    }

    [Fact]
    public void SettingBody_builds_the_admin_post_payload()
    {
        Assert.Equal("{\"setting\":\"routerPort\",\"value\":\"11436\"}", SmsAdminParser.SettingBody("routerPort", "11436"));
    }

    [Theory]
    [InlineData("routerPort", true)]
    [InlineData("mainModel", true)]
    [InlineData("configurationId", true)]
    [InlineData("contextSize", false)]
    [InlineData("draftMode", false)]
    public void RequiresRestart_matches_the_server_registry(string setting, bool expected)
    {
        Assert.Equal(expected, SmsAdminParser.RequiresRestart(setting));
    }

    [Fact]
    public void ParseUpdate_reads_success_and_the_restart_flag()
    {
        var result = SmsAdminParser.ParseUpdate("{\"success\":true,\"requiresRestart\":true,\"message\":\"saved\"}");

        Assert.True(result.Ok);
        Assert.True(result.RequiresRestart);
        Assert.Equal("saved", result.Message);
    }

    [Fact]
    public void ParseUpdate_reads_the_error_message_on_failure()
    {
        var result = SmsAdminParser.ParseUpdate("{\"success\":false,\"error\":\"Port must be a number\"}");

        Assert.False(result.Ok);
        Assert.Equal("Port must be a number", result.Message);
    }
}
