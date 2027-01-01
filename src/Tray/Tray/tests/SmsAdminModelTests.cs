using System.Text.Json.Nodes;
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

    private const string ModelsJson = """
        {
          "global": { "ollamaPort": 11434, "trustedNetworks": ["10.0.0.0/8", "192.168.1.0/24"], "routerHost": "localhost" },
          "agents": { "code": { "systemPrompt": "Be brief.", "temperature": 0.2 } },
          "models": {
            "main": { "name": "gemma3:1b", "base": "gemma3:1b", "num_ctx": 4096, "num_gpu": 99,
                      "keep_alive": "30m", "stop": ["```json", "{\"name\":"] }
          }
        }
        """;

    [Fact]
    public void ParseConfig_reads_model_fields_agent_prompts_and_lists_as_setting_paths()
    {
        SmsGlobalSettings? settings = SmsAdminParser.ParseConfig(ModelsJson);

        Assert.NotNull(settings);
        Assert.Equal("11434", settings!.Extra["ollamaPort"]);
        Assert.Equal("10.0.0.0/8\n192.168.1.0/24", settings.Extra["trustedNetworks"]);
        Assert.Equal("Be brief.", settings.Extra["agents.code.systemPrompt"]);
        Assert.Equal("4096", settings.Extra["models.main.num_ctx"]);
        Assert.Equal("```json\n{\"name\":", settings.Extra["models.main.stop"]);
        Assert.Equal("", settings.Extra["models.main.top_p"]);
    }

    [Fact]
    public void ParseConfig_adds_no_model_rows_when_the_server_reports_no_models()
    {
        const string olderServer = """{ "global": { "routerHost": "localhost" }, "agents": {} }""";

        SmsGlobalSettings? settings = SmsAdminParser.ParseConfig(olderServer);

        Assert.DoesNotContain(settings!.Extra.Keys, key => key.StartsWith("models.", StringComparison.Ordinal));
    }

    [Fact]
    public void Changed_reports_an_edited_model_field_with_its_setting_path()
    {
        SmsGlobalSettings before = SmsAdminParser.ParseConfig(ModelsJson)!;
        SmsGlobalSettings after = before with
        {
            Extra = new Dictionary<string, string>(before.Extra) { ["models.main.num_ctx"] = "8192" },
        };

        var changes = SmsAdminParser.Changed(before, after);

        var change = Assert.Single(changes);
        Assert.Equal("models.main.num_ctx", change.Setting);
        Assert.Equal("8192", change.Value);
    }

    [Fact]
    public void SettingBody_sends_trusted_networks_as_a_json_array()
    {
        string body = SmsAdminParser.SettingBody("trustedNetworks", "10.0.0.0/8\n\n192.168.1.0/24");

        JsonObject parsed = JsonNode.Parse(body)!.AsObject();
        Assert.Equal(["10.0.0.0/8", "192.168.1.0/24"], parsed["value"]!.AsArray().Select(n => n!.GetValue<string>()));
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
