using System.Runtime.CompilerServices;
using AiDevHelpers.MCP.Core.Tools;

namespace AiDevHelpers.MCP.Core.Tests.Services;

/// <summary>The static git tools need a bridge; tests give them one that reports no IDE, so no test reaches a live VS Code.</summary>
internal static class GitBridgeBinding
{
    [ModuleInitializer]
    internal static void Bind() => SourceControlTools.BindBridge(new FakeIdeBridge((_, _) => "{\"ok\":false,\"error\":\"No IDE instance.\"}"));
}
