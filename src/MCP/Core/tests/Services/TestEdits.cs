using AiDevHelpers.Helpers.FileEditHelper;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Core.Tests.Services;

/// <summary>A file edit service over a fake IDE bridge, so a test never reaches a live IDE.</summary>
internal static class TestEdits
{
    public static FileEditService Service(IIdeBridge bridge) =>
        new(new FileEditEngine(), new IdeEditRouter(bridge), new IdeEditApplier(bridge));

    /// <summary>A bridge that reports no IDE instance, which is the state the tests expect.</summary>
    public static FakeIdeBridge NoIde() => new((_, _) => "{\"ok\":false,\"error\":\"No IDE instance has this solution open.\"}");
}
