using System.Collections.Concurrent;
using System.Text.Json;
using AiDevHelpers.Bridge;
using AiDevHelpers.Helpers.PackageHelper;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// Plans NuGet updates and applies a plan: through Visual Studio (opening it when no instance has the solution), or with
/// <c>dotnet</c> for VS Code. Keeps each token's target between the two calls.
/// </summary>
internal sealed class PackageUpdateCoordinator(
    PackageApplyService service,
    IIdeBridge bridge,
    Func<string, CancellationToken, Task<string>> openSolution)
{
    private const string VisualStudio = "VisualStudio";
    private const string VsCode = "VsCode";
    private static readonly string[] Ides = [VisualStudio, VsCode];

    private readonly ConcurrentDictionary<string, string> _targets = new();

    public async Task<string> PlanAsync(string root, PackagePlanOptions options, string? ide, CancellationToken ct)
    {
        if (!Directory.Exists(root))
        {
            return Error(Strings.Format("FolderNotFound", root));
        }

        var named = string.IsNullOrWhiteSpace(ide) ? PreferredIdeFile.Read(Path.Combine(root, ".claude", "aidevhelpers.json")) ?? VisualStudio : ide;
        var target = Ides.FirstOrDefault(k => string.Equals(k, named.Trim(), StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return Error(Strings.Format("UnknownIde", named));
        }

        try
        {
            var plan = await service.PlanAsync(Path.GetFullPath(root), options, ct);
            _targets[plan.Token] = target;
            return Json(new
            {
                ok = true,
                token = plan.Token,
                ide = target,
                changes = plan.Changes.Select(c => new { project = c.Project, package = c.Package, current = c.Current, version = c.Version, note = c.Note }),
                skipped = plan.Skipped.Select(s => new { project = s.Project, package = s.Package, current = s.Current, note = s.Note }),
            });
        }
        catch (InvalidOperationException ex)
        {
            // dotnet list needs a restored solution.
            return Error(Strings.Format("PackagePlanFailed", ex.Message));
        }
    }

    public async Task<string> ConfirmAsync(string token, CancellationToken ct)
    {
        IPackageIde? ide = null;
        if (_targets.TryGetValue(token, out var target) && target == VisualStudio && service.RootOf(token) is { } root)
        {
            var (pid, error) = await InstanceAsync(root, ct);
            if (error is not null)
            {
                return Error(error);
            }

            ide = new BridgePackageIde(bridge, pid);
        }

        try
        {
            var outcome = await service.ConfirmAsync(token, ide, ct);
            _targets.TryRemove(token, out _);
            return Json(new
            {
                ok = outcome.Ok,
                error = outcome.Error,
                results = outcome.Results.Select(r => new { project = r.Project, package = r.Package, version = r.Version, ok = r.Ok, error = r.Error }),
            });
        }
        catch (InvalidOperationException ex)
        {
            return Error(ex.Message);
        }
    }

    // The one Visual Studio instance that has the root's solution open, opening it when none does.
    private async Task<(int Pid, string? Error)> InstanceAsync(string root, CancellationToken ct)
    {
        var solution = Directory.EnumerateFiles(root, "*.slnx").Concat(Directory.EnumerateFiles(root, "*.sln")).FirstOrDefault();
        if (solution is null)
        {
            return (0, Strings.Format("NoSolutionIn", root));
        }

        var found = Matching(solution);
        if (found.Count == 0)
        {
            var reply = JsonDocument.Parse(await openSolution(solution, ct)).RootElement;
            if (!reply.GetProperty("ok").GetBoolean())
            {
                return (0, reply.TryGetProperty("error", out var why) ? why.GetString() : Strings.Get("OpenBridgeNotReady"));
            }

            found = Matching(solution);
        }

        return found.Count == 1
            ? (found[0].Pid, null)
            : (0, found.Count == 0 ? Strings.Get("OpenBridgeNotReady") : Strings.Format("PackageSeveralInstances", string.Join(", ", found.Select(i => i.Pid))));
    }

    private List<VsInstance> Matching(string solution) => bridge.ListRunning()
        .Where(i => string.Equals(i.Ide, VisualStudio, StringComparison.OrdinalIgnoreCase)
            && i.SolutionPath is not null
            && string.Equals(Path.GetFullPath(i.SolutionPath), Path.GetFullPath(solution), StringComparison.OrdinalIgnoreCase))
        .ToList();

    private static string Error(string? message) => Json(new { ok = false, error = message });

    private static string Json(object value) => JsonSerializer.Serialize(value);

    // One package per bridge call, so a slow restore cannot exceed the bridge's action limit for the whole plan.
    private sealed class BridgePackageIde(IIdeBridge bridge, int pid) : IPackageIde
    {
        public async Task<IReadOnlyList<PackageApplyResult>> UpdateAsync(IReadOnlyList<PackageChange> changes, CancellationToken ct)
        {
            var results = new List<PackageApplyResult>();
            foreach (var change in changes)
            {
                var args = new { items = new[] { new { project = change.Project, package = change.Package, version = change.Version } } };
                var reply = BridgeReply.FromJson(await bridge.CallRawAsync("packageUpdate", args, null, ct, VisualStudio, pid));
                var ok = false;
                var error = reply.Error;
                if (reply.Result is { } result && result.TryGetProperty("results", out var items) && items.GetArrayLength() == 1)
                {
                    ok = items[0].GetProperty("ok").GetBoolean();
                    error = items[0].TryGetProperty("error", out var why) ? why.GetString() : null;
                }

                results.Add(new PackageApplyResult(change.Project, change.Package, change.Version, ok, ok ? null : error));
            }

            return results;
        }
    }
}
