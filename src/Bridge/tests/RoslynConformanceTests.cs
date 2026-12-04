using System.Text.Json;
using AiDevHelpers.Bridge;
using Xunit;

namespace AiDevHelpers.Bridge.Tests;

// The McpBridge side of the routing contract: IdeHelpers.Core routes by the shared edit-action list in conformance/.
public sealed class RoslynConformanceTests
{
    [Fact]
    public void the_routed_action_set_matches_the_shared_edit_actions()
    {
        // conformance/roslyn-actions.json is the list the helpers, the Bridge and the VS Code client all match.
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "conformance", "roslyn-actions.json")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        Assert.NotNull(dir);
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!, "conformance", "roslyn-actions.json")));
        var shared = json.RootElement.GetProperty("editActions").EnumerateArray().Select(e => e.GetString()!).OrderBy(x => x, StringComparer.Ordinal).ToList();

        Assert.Equal(shared, RoslynRouting.Actions.OrderBy(x => x, StringComparer.Ordinal).ToList());
    }
}
