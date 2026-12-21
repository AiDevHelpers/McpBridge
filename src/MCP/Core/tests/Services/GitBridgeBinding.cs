using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using AiDevHelpers.MCP.Core.Tools;

namespace AiDevHelpers.MCP.Core.Tests.Services;

/// <summary>The static git tools need a bridge; tests give them one that reports no IDE, so no test reaches a live VS Code.</summary>
internal static class GitBridgeBinding
{
    // CA2255: a module initializer is the only hook that runs before every test in this assembly; xUnit 2 has no assembly fixture.
    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255", Justification = "Test-only binding; xUnit 2 has no assembly-level fixture to run it before every test.")]
    internal static void Bind() => SourceControlTools.BindBridge(new FakeIdeBridge((_, _) => "{\"ok\":false,\"error\":\"No IDE instance.\"}"));
}
