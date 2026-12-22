namespace AiDevHelpers.Helpers.ExtensionsHelper;

/// <summary>
/// What the IDE did with a .vsix. <see cref="Pending"/>: it applies only after Visual Studio closes.
/// </summary>
public sealed record ExtensionInstallReply(bool Ok, bool Pending, bool RestartRequired, string? Error);

/// <summary>Installs or updates a .vsix inside a running Visual Studio.</summary>
public interface IExtensionIde
{
    Task<ExtensionInstallReply> InstallAsync(string vsixPath, CancellationToken ct);
}
