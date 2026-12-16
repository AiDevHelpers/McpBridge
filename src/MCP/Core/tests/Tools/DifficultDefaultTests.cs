using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>The default difficult model is the calling AI (a chat type) with Sonnet as its model.</summary>
public sealed class DifficultDefaultTests
{
    [Fact]
    public void Difficult_model_type_defaults_to_the_calling_ai()
    {
        Assert.Equal("calling-ai", new CodeWorkOptions().DifficultModelType);
    }

    [Fact]
    public void Calling_ai_type_is_a_chat_type_for_sonnet_by_default()
    {
        var types = new ModelServerOptions().ModelTypes;

        Assert.True(types.TryGetValue("calling-ai", out var setting));
        Assert.Equal("chat", setting!.Target);
        Assert.Equal("sonnet", setting.Model);
    }
}
