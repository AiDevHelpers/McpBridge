using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace AiDevHelpers.Helpers.ExtensionsHelper;

/// <summary>
/// Lists, describes and adds extensions. Adds are two-step: PlanAddAsync returns the exact command and a token,
/// and nothing runs until ConfirmAddAsync is called with that token (D6, D9, D13).
/// </summary>
public sealed class ExtensionsService
{
    private const string VsixDirName = "aidevhelpers-ext";

    private readonly ICommandRunner _runner;
    private readonly IMarketplaceClient _market;
    private readonly string _vsCodeExtensionsRoot;
    private readonly ConcurrentDictionary<string, PendingAdd> _pending = new();

    public ExtensionsService(
        ICommandRunner runner,
        IMarketplaceClient market,
        string vsCodeExtensionsRoot)
    {
        _runner = runner;
        _market = market;
        _vsCodeExtensionsRoot = vsCodeExtensionsRoot;
    }

    /// <summary>Lists VS Code extensions from the code CLI (id@version lines).</summary>
    public async Task<IReadOnlyList<ExtensionInfo>> ListVsCodeAsync(CancellationToken ct = default)
    {
        var result = await _runner.RunAsync("code", ["--list-extensions", "--show-versions"], ct);
        var list = new List<ExtensionInfo>();
        foreach (var line in result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = line.LastIndexOf('@');
            if (at <= 0)
            {
                continue;
            }

            list.Add(new ExtensionInfo(ExtensionIde.VsCode, line[..at], line[(at + 1)..], null, null, null));
        }

        return list;
    }

    /// <summary>Reads package.json of the newest installed copy of a VS Code extension. Null when not installed.</summary>
    public ExtensionInfo? GetVsCodeInfo(string id)
    {
        if (!Directory.Exists(_vsCodeExtensionsRoot))
        {
            return null;
        }

        var folder = Directory.EnumerateDirectories(_vsCodeExtensionsRoot, id + "-*")
            .Where(d => Path.GetFileName(d).StartsWith(id + "-", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (folder is null)
        {
            return null;
        }

        var manifest = Path.Combine(folder, "package.json");
        if (!File.Exists(manifest))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
        var root = doc.RootElement;
        return new ExtensionInfo(
            ExtensionIde.VsCode,
            id,
            Str(root, "version") ?? string.Empty,
            Str(root, "displayName"),
            Str(root, "publisher"),
            Str(root, "description"));
    }

    /// <summary>Describes a Visual Studio extension from the Marketplace. Null when not found.</summary>
    public Task<ExtensionInfo?> GetVisualStudioInfoAsync(string id, CancellationToken ct = default) =>
        Map(_market.FindAsync(id, ct));

    /// <summary>The IDE of a planned add that has not run yet, or null.</summary>
    public ExtensionIde? IdeOf(string token) => _pending.TryGetValue(token, out var pending) ? pending.Ide : null;

    /// <summary>
    /// Plans an add. Runs nothing. For Visual Studio the id is a Marketplace id, or the path of a local .vsix whose content is
    /// recorded so a changed file is refused later.
    /// </summary>
    public async Task<PendingAdd> PlanAddAsync(ExtensionIde ide, string id, CancellationToken ct = default)
    {
        if (ide == ExtensionIde.VsCode)
        {
            // --force also updates an extension that is already installed.
            var installed = GetVsCodeInfo(id);
            return Store(new PendingAdd(string.Empty, ide, id, $"code --install-extension {id} --force", null)
            {
                ExtensionId = id,
                DisplayName = installed?.DisplayName,
                Description = installed?.Description,
            });
        }

        if (id.EndsWith(".vsix", StringComparison.OrdinalIgnoreCase))
        {
            if (!File.Exists(id))
            {
                throw new ArgumentException(Strings.Format("VsixFileMissing", id), nameof(id));
            }

            var full = Path.GetFullPath(id);
            return Store(Described(new PendingAdd(string.Empty, ide, full, Strings.Format("VsixBridgeInstallStep", full), null, Hash(full)), full));
        }

        var ext = await _market.FindAsync(id, ct)
            ?? throw new ArgumentException(Strings.Format("VisualStudioExtensionNotFound", id), nameof(id));
        return Store(new PendingAdd(string.Empty, ide, id, Strings.Format("VsixBridgeInstallStep", ext.VsixUrl), ext)
        {
            ExtensionId = ext.Id,
            DisplayName = ext.DisplayName,
            Description = ext.Description,
            Version = ext.Version,
        });
    }

    /// <summary>A planned add that has not run yet, or null.</summary>
    public PendingAdd? Planned(string token) => _pending.TryGetValue(token, out var pending) ? pending : null;

    // What the .vsix manifest says about itself. Nothing is filled in when the file is not a readable VSIX.
    private static PendingAdd Described(PendingAdd plan, string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var entry = zip.GetEntry("extension.vsixmanifest");
            if (entry is null)
            {
                return plan;
            }

            using var stream = entry.Open();
            var manifest = XDocument.Load(stream);
            XElement? Element(string name) => manifest.Descendants().FirstOrDefault(e => e.Name.LocalName == name);
            return plan with
            {
                ExtensionId = Element("Identity")?.Attribute("Id")?.Value,
                Version = Element("Identity")?.Attribute("Version")?.Value,
                DisplayName = Element("DisplayName")?.Value,
                Description = Element("Description")?.Value,
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or XmlException)
        {
            return plan;
        }
    }

    /// <summary>Runs a planned add once. An unknown or reused token is refused. A Visual Studio add needs <paramref name="visualStudio"/>.</summary>
    public async Task<AddResult> ConfirmAddAsync(string token, IExtensionIde? visualStudio = null, CancellationToken ct = default)
    {
        if (!_pending.TryRemove(token, out var pending))
        {
            return new AddResult(false, -1, Strings.Get("UnknownOrUsedToken"));
        }

        if (pending.Ide == ExtensionIde.VsCode)
        {
            var run = await _runner.RunAsync("code", ["--install-extension", pending.Id, "--force"], ct);
            return new AddResult(run.ExitCode == 0, run.ExitCode, run.Stdout + run.Stderr);
        }

        if (visualStudio is null)
        {
            return new AddResult(false, -1, Strings.Get("VisualStudioNeeded"));
        }

        var path = pending.Id;
        if (pending.Extension is { } extension)
        {
            path = Path.Combine(Path.GetTempPath(), VsixDirName, pending.Id + ".vsix");
            await _market.DownloadAsync(extension.VsixUrl, path, ct);
        }
        else if (!File.Exists(path) || Hash(path) != pending.Hash)
        {
            return new AddResult(false, -1, Strings.Format("VsixChanged", path));
        }

        var reply = await visualStudio.InstallAsync(path, ct);
        return new AddResult(reply.Ok, reply.Ok ? 0 : -1, reply.Error ?? string.Empty, reply.Pending, reply.RestartRequired);
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private PendingAdd Store(PendingAdd plan)
    {
        var token = Guid.NewGuid().ToString("N");
        var stored = plan with { Token = token };
        _pending[token] = stored;
        return stored;
    }

    private static async Task<ExtensionInfo?> Map(Task<MarketplaceExtension?> task)
    {
        var ext = await task;
        return ext is null
            ? null
            : new ExtensionInfo(ExtensionIde.VisualStudio, ext.Id, ext.Version, ext.DisplayName, ext.Publisher, ext.Description);
    }

    private static string? Str(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
