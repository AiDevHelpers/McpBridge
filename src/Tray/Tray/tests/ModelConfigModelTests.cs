using AiDevHelpers.Helpers.ConfigHelper.Settings;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class ModelConfigModelTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "model-config-tests", Guid.NewGuid().ToString("N"));

    private string GlobalPath => Path.Combine(_folder, "config.json");

    public ModelConfigModelTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void Defaults_to_SimpleModelServer_and_failover_when_nothing_is_set()
    {
        var model = new ModelConfigModel(GlobalPath);

        Assert.Equal(ModelBackends.SimpleModelServer, model.Backend);
        Assert.Equal(ModelStrategies.Failover, model.Strategy);
        Assert.Empty(model.Endpoints);
    }

    [Fact]
    public void Backend_round_trips_through_the_global_file()
    {
        var model = new ModelConfigModel(GlobalPath);

        model.SetBackend(ModelBackends.Ollama);

        Assert.Equal(ModelBackends.Ollama, new ModelConfigModel(GlobalPath).Backend);
    }

    [Fact]
    public void Unknown_backend_is_refused_and_nothing_is_written()
    {
        var model = new ModelConfigModel(GlobalPath);

        Assert.Throws<ArgumentException>(() => model.SetBackend("llamacpp"));
        Assert.False(File.Exists(GlobalPath));
    }

    [Fact]
    public void Strategy_change_keeps_the_endpoint_list()
    {
        File.WriteAllText(GlobalPath, """
            {
              "ollama.endpoints": [ { "name": "main", "url": "http://h:11434", "primary": true } ]
            }
            """);
        var model = new ModelConfigModel(GlobalPath);

        model.SetStrategy(ModelStrategies.RoundRobin);

        Assert.Equal(ModelStrategies.RoundRobin, new ModelConfigModel(GlobalPath).Strategy);
        Assert.Single(new ModelConfigModel(GlobalPath).Endpoints);
    }

    [Fact]
    public void Unknown_strategy_is_refused()
    {
        var model = new ModelConfigModel(GlobalPath);

        Assert.Throws<ArgumentException>(() => model.SetStrategy("sideways"));
    }
}
