using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>The plan orchestrator is a chat type for Haiku by default, and both settings bind through Apply.</summary>
public sealed class PlanOrchestratorDefaultTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "plan-orchestrator-default-tests", Guid.NewGuid().ToString("N"));
    private readonly string _path;

    public PlanOrchestratorDefaultTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "config.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Orchestrator_model_type_defaults_to_plan_orchestrator()
    {
        Assert.Equal("plan-orchestrator", new PlanOptions().OrchestratorModelType);
    }

    [Fact]
    public void Plan_orchestrator_is_a_chat_type_for_haiku_by_default()
    {
        var types = new ModelServerOptions().ModelTypes;

        Assert.True(types.TryGetValue("plan-orchestrator", out var setting));
        Assert.Equal("chat", setting!.Target);
        Assert.Equal("haiku", setting.Model);
    }

    [Fact]
    public void Plan_apply_takes_the_key_value_and_keeps_the_default_when_absent()
    {
        File.WriteAllText(_path, "{}");
        var absent = new PlanOptions();

        absent.Apply(new SettingsResolver(_path, null));

        Assert.Equal("plan-orchestrator", absent.OrchestratorModelType);

        File.WriteAllText(_path, """{ "plan.orchestratorModelType": "planner" }""");
        var set = new PlanOptions();

        set.Apply(new SettingsResolver(_path, null));

        Assert.Equal("planner", set.OrchestratorModelType);
    }

    [Fact]
    public void Model_server_apply_lets_a_settings_entry_override_plan_orchestrator_and_leaves_calling_ai_alone()
    {
        File.WriteAllText(_path, """
            {
              "modelServer.modelTypes": {
                "plan-orchestrator": { "target": "chat", "model": "opus" }
              }
            }
            """);
        var options = new ModelServerOptions();

        options.Apply(new SettingsResolver(_path, null));

        Assert.Equal("opus", options.ModelTypes["plan-orchestrator"].Model);
        Assert.Equal("sonnet", options.ModelTypes["calling-ai"].Model);
    }

    [Fact]
    public void Max_concurrent_units_defaults_to_4()
    {
        Assert.Equal(4, new PlanOptions().MaxConcurrentUnits);
    }

    [Fact]
    public void Max_concurrent_units_apply_reads_the_key()
    {
        File.WriteAllText(_path, """{ "plan.maxConcurrentUnits": "2" }""");
        var options = new PlanOptions();

        options.Apply(new SettingsResolver(_path, null));

        Assert.Equal(2, options.MaxConcurrentUnits);
    }

    [Fact]
    public void Max_concurrent_units_apply_keeps_4_for_a_value_outside_1_to_8()
    {
        File.WriteAllText(_path, """{ "plan.maxConcurrentUnits": "12" }""");
        var options = new PlanOptions();

        options.Apply(new SettingsResolver(_path, null));

        Assert.Equal(4, options.MaxConcurrentUnits);
    }
}
