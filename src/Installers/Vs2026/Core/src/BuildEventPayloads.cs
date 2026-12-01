using System.Text.Json.Serialization;

namespace AiDevHelpers.Installers.Vs2026.Core;
/// <summary>One per-project build event as published on the event pipe. <see cref="Ok"/> is set only on the done event.</summary>
public sealed record ProjectBuildEvent(
    [property: JsonPropertyName("project")] string Project,
    [property: JsonPropertyName("configuration")] string Configuration,
    [property: JsonPropertyName("platform")] string Platform,
    [property: JsonPropertyName("ok"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Ok);

/// <summary>Maps the per-project build handler arguments to event payloads. Kept free of EnvDTE types so it can be unit tested.</summary>
public static class BuildEventPayloads
{
    /// <summary>Payload for <c>projectBuildBegin</c>.</summary>
    public static ProjectBuildEvent Begin(string project, string projectConfig, string platform) =>
        new(project, projectConfig, platform, null);

    /// <summary>Payload for <c>projectBuildDone</c>.</summary>
    public static ProjectBuildEvent Done(string project, string projectConfig, string platform, bool success) =>
        new(project, projectConfig, platform, success);
}

