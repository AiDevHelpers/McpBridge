using AiDevHelpers.Bridge;
using AiDevHelpers.Helpers.ProjectHelper;
using ModelContextProtocol.Client;

namespace AiDevHelpers.MCP.Core;

/// <summary>
/// A user-registered backend (global settings only). The .exe is copied to a private folder, the copy is checked against the
/// pinned SHA-256, and only the copy runs, over MCP stdio, calling the tool <c>create_solution</c>. Success requires the solution
/// file on disk afterwards.
/// </summary>
internal sealed class CustomSolutionBackend(CustomBackendEntry entry) : ISolutionBackend
{
    public string Name => entry.Name;

    public async Task<BackendResult> CreateAsync(SolutionCreate create, CancellationToken ct)
    {
        var dir = Path.Combine(Path.GetTempPath(), "aidevhelpers-backend-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var source = CustomBackendVerifier.Verify(entry.Command, entry.Sha256);
            if (!source.Ok)
            {
                return new BackendResult(false, source.Error);
            }

            var copy = Path.Combine(dir, Path.GetFileName(entry.Command));
            File.Copy(entry.Command, copy);
            var verified = CustomBackendVerifier.Verify(copy, entry.Sha256);
            if (!verified.Ok)
            {
                return new BackendResult(false, verified.Error);
            }

            await using var client = await McpClient.CreateAsync(
                new StdioClientTransport(new StdioClientTransportOptions
                {
                    Name = entry.Name,
                    Command = copy,
                    Arguments = entry.Args.ToArray(),
                }),
                cancellationToken: ct);

            var result = await client.CallToolAsync(
                "create_solution",
                new Dictionary<string, object?>
                {
                    ["root"] = create.Root,
                    ["name"] = create.Name,
                    ["folder"] = create.Folder,
                    ["template"] = create.Template,
                    ["format"] = create.Format,
                },
                cancellationToken: ct);

            if (result.IsError == true)
            {
                return new BackendResult(false, Strings.Format("CustomBackendReportedError", entry.Name));
            }

            var ext = string.Equals(create.Format, "sln", StringComparison.OrdinalIgnoreCase) ? "sln" : "slnx";
            var written = string.Equals(create.Template, "sln", StringComparison.OrdinalIgnoreCase)
                ? File.Exists(Path.Combine(create.FolderFull, create.Name + "." + ext))
                : Directory.Exists(create.FolderFull) && Directory.EnumerateFiles(create.FolderFull, "*.sln*", SearchOption.AllDirectories).Any();
            return new BackendResult(written, written ? null : Strings.Format("CustomBackendNoSolutionFile", entry.Name));
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
                // The copy is in a private temp folder; a leftover is harmless.
            }
        }
    }
}
