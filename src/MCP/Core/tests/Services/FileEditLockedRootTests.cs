using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class FileEditLockedRootTests
{
    private static Dictionary<string, JsonElement> Args(params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => JsonSerializer.SerializeToElement(p.Value));

    [Fact]
    public void A_file_edit_without_a_root_takes_the_locked_repo_root()
    {
        var root = FileEditLockedRoot.RootToInject("file_edit", Args(("filePath", "a.cs")), @"F:\source\McpBridge");

        Assert.Equal(@"F:\source\McpBridge", root);
    }

    [Fact]
    public void An_explicit_root_is_left_alone()
    {
        var root = FileEditLockedRoot.RootToInject("file_edit", Args(("root", @"F:\other")), @"F:\source\McpBridge");

        Assert.Null(root);
    }

    [Fact]
    public void Without_a_lock_nothing_is_injected()
    {
        Assert.Null(FileEditLockedRoot.RootToInject("file_edit", Args(("filePath", "a.cs")), null));
    }

    [Fact]
    public void Other_tools_are_not_touched()
    {
        Assert.Null(FileEditLockedRoot.RootToInject("code_work_confirm", Args(("filePath", "a.cs")), @"F:\source\McpBridge"));
    }
}
