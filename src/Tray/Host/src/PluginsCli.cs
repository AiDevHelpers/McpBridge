using System.Security.Principal;
using System.Text.Json;
using AiDevHelpers.Common;
using AiDevHelpers.Plugins;
using AiDevHelpers.Plugins.Loader;
using AiDevHelpers.Plugins.Manifest;
using AiDevHelpers.Updates;

namespace AiDevHelpers.Host;

/// <summary>What the plugins command works on. Tests give temporary folders and their own console.</summary>
public sealed record PluginsCliContext(
    string StoreFolder,
    string PolicyFolder,
    string BuiltInFolder,
    Func<bool> IsAdmin,
    Action<string> Protect,
    TextReader Input,
    TextWriter Output,
    TextWriter Error)
{
    /// <summary>Where setting changes are recorded. Without elevation the machine log cannot be appended to, so the user's is used.</summary>
    public string SettingsAudit { get; init; } = Path.Combine(
        Environment.GetFolderPath(IsAdmin() ? Environment.SpecialFolder.CommonApplicationData : Environment.SpecialFolder.LocalApplicationData),
        "AiDevHelpers", "logs", "settings-audit.log");

    public static PluginsCliContext Installed() => new(
        PluginStore.DefaultFolder,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "mcp-http", "policy"),
        Path.Combine(AppContext.BaseDirectory, "Plugins"),
        () =>
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        },
        UpdatesFolderAcl.Apply,
        Console.In,
        Console.Out,
        Console.Error);
}

/// <summary>
/// <c>AiDevHelpers.Host plugins …</c>: list, enable, disable, trust, remove and the dev folders. It reads manifests only and never loads a
/// plugin's code. Every change needs an elevated terminal, except a repo's plugin settings.
/// </summary>
public static class PluginsCli
{
    private const int Ok = 0;
    private const int Refused = 1;
    private const int BadUsage = 2;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static int Run(string[] args, PluginsCliContext context)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            return args switch
            {
                ["list"] => List(context, json: false),
                ["list", "--json"] => List(context, json: true),
                ["enable", var id] => Enable(context, id, "request"),
                ["enable", var id, "--mode", "request" or "allow"] => Enable(context, id, args[3]),
                ["disable", var id] => Write(context, () => SetPolicy(context, id, "deny")),
                ["trust", var id] => Trust(context, id, approved: false, hash: null),
                ["trust", var id, "--approved-in-chat", "--hash", var hash] => Trust(context, id, approved: true, hash),
                ["publisher", var id, var key] => BindPublisher(context, id, key),
                ["bind", var contract, var id] => Bind(context, contract, id),
                ["remove", var id] => Remove(context, id),
                ["dev", "list"] => DevList(context),
                ["dev", "add", var folder] => DevAdd(context, folder),
                ["dev", "remove", var folder] => DevRemove(context, folder),
                ["config", .. var rest] => PluginsConfigCli.Run(rest, context, id => Find(context, id)),
                ["log-level", var id, var level] => PluginsConfigCli.LogLevel(context, id, level, Find(context, id)),
                _ => Fail(context, Strings.Get("Usage"), BadUsage),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail(context, ex.Message, Refused);
        }
    }

    private static DiscoveryResult Discover(PluginsCliContext context)
    {
        var roots = new List<PluginRoot>
        {
            new(context.BuiltInFolder, PluginSource.BuiltIn),
            new(PluginStore.UserPluginsIn(context.StoreFolder), PluginSource.User),
        };
        roots.AddRange(PluginStore.Load(context.StoreFolder).DevFolders.Select(f => new PluginRoot(f, PluginSource.Dev)));
        return PluginDiscovery.Discover(roots, safeMode: false);
    }

    private static DiscoveredPlugin? Find(PluginsCliContext context, string id) =>
        Discover(context).Plugins.FirstOrDefault(p => string.Equals(p.Manifest.Id, id, StringComparison.Ordinal));

    private static int List(PluginsCliContext context, bool json)
    {
        var found = Discover(context);
        var store = PluginStore.Load(context.StoreFolder);
        var modes = PolicyWriter.Read(context.PolicyFolder);
        var plugins = found.Plugins.Select(p => new
        {
            p.Manifest.Id,
            p.Manifest.Name,
            Version = p.Manifest.Version.ToString(),
            Source = p.Source.ToString(),
            p.Folder,
            Hash = p.ManifestSha256,
            Mode = modes.GetValueOrDefault(p.Manifest.Id, "deny"),
            Trusted = p.Source != PluginSource.User || IsTrusted(store, p),
            SchemaVersion = p.Manifest.SchemaVersion,
            Provides = p.Manifest.Provides.Select(c => c.Id).ToList(),
            Requires = p.Manifest.Requires.Select(c => c.Id).ToList(),
            HostContracts = p.Manifest.Requires.Where(c => HostContracts.IsReserved(c.Id)).Select(c => c.Id).ToList(),
        }).ToList();

        // What the server would do with the contracts of the plugins that may load, with the same host offers the server uses.
        var allowed = found.Plugins.Where(p => modes.GetValueOrDefault(p.Manifest.Id, "deny") != "deny" && (p.Source != PluginSource.User || IsTrusted(store, p)));
        var refused = ContractResolver.Resolve([.. allowed.Select(p => new ContractCandidate(p.Manifest, p.Source))], store.ContractBindings, HostOffers.Current).Refused;
        var skipped = found.Skipped.Select(s => new { s.Folder, Reason = s.Reason.ToString(), s.Message })
            .Concat(refused.Select(x => new { found.Plugins.First(p => p.Manifest.Id == x.Candidate.Manifest.Id).Folder, Reason = x.Reason.ToString(), Message = (string?)x.Message ?? string.Empty }))
            .ToList();
        if (json)
        {
            context.Output.WriteLine(JsonSerializer.Serialize(new { plugins, skipped }, Json));
            return Ok;
        }

        foreach (var p in plugins)
        {
            context.Output.WriteLine($"{p.Id} {p.Version} {p.Source} mode={p.Mode} trusted={p.Trusted}");
            if (p.Provides.Count + p.Requires.Count > 0)
            {
                context.Output.WriteLine($"  provides={string.Join(',', p.Provides)} requires={string.Join(',', p.Requires)}");
            }
        }

        foreach (var s in skipped)
        {
            context.Output.WriteLine($"skipped {s.Folder}: {s.Reason} {s.Message}");
        }

        return Ok;
    }

    private static bool IsTrusted(PluginStoreData store, DiscoveredPlugin plugin) =>
        store.Trusted.TryGetValue(plugin.Manifest.Id, out var hash) && string.Equals(hash, plugin.ManifestSha256, StringComparison.OrdinalIgnoreCase)
        && (!store.PublisherKeys.TryGetValue(plugin.Manifest.Id, out var key) || PluginSignature.IsSignedBy(plugin.Folder, plugin.ManifestSha256, key));

    // Enabling is never trusting: an untrusted user plugin still does not load.
    private static int Enable(PluginsCliContext context, string id, string mode) => Write(context, () =>
    {
        var plugin = Find(context, id);
        if (plugin is null)
        {
            context.Error.WriteLine(Strings.Format("NoPlugin", id));
        }
        else if (plugin.Source == PluginSource.User && !IsTrusted(PluginStore.Load(context.StoreFolder), plugin))
        {
            context.Error.WriteLine(Strings.Format("NotTrustedYet", id));
        }

        var result = SetPolicy(context, id, mode);
        if (result == Ok && plugin is not null)
        {
            BindFirst(context, plugin);
        }

        return result;
    });

    // A contract belongs to the first plugin enabled for it, until an administrator says otherwise.
    private static void BindFirst(PluginsCliContext context, DiscoveredPlugin plugin)
    {
        var store = PluginStore.Load(context.StoreFolder);
        var bindings = new Dictionary<string, string>(store.ContractBindings, StringComparer.Ordinal);
        foreach (var provided in plugin.Manifest.Provides)
        {
            if (bindings.TryAdd(provided.Id, plugin.Manifest.Id))
            {
                context.Output.WriteLine(Strings.Format("ContractBound", provided.Id, plugin.Manifest.Id));
            }
            else if (bindings[provided.Id] != plugin.Manifest.Id)
            {
                context.Error.WriteLine(Strings.Format("ContractTaken", provided.Id, bindings[provided.Id], plugin.Manifest.Id));
            }
        }

        PluginStore.Save(context.StoreFolder, store with { ContractBindings = bindings });
    }

    private static int Bind(PluginsCliContext context, string contract, string id) => Write(context, () =>
    {
        if (Find(context, id) is not { } plugin || !plugin.Manifest.Provides.Any(p => p.Id == contract))
        {
            return Fail(context, Strings.Format("NotAProvider", id, contract), Refused);
        }

        var store = PluginStore.Load(context.StoreFolder);
        var bindings = new Dictionary<string, string>(store.ContractBindings, StringComparer.Ordinal) { [contract] = id };
        PluginStore.Save(context.StoreFolder, store with { ContractBindings = bindings });
        context.Output.WriteLine(Strings.Format("ContractBound", contract, id));
        return Ok;
    });

    private static int Trust(PluginsCliContext context, string id, bool approved, string? hash) => Write(context, () =>
    {
        var plugin = Find(context, id);
        if (plugin is not { Source: PluginSource.User })
        {
            return Fail(context, Strings.Format("NotUserPlugin", id), Refused);
        }

        var manifest = plugin.Manifest;
        context.Output.WriteLine($"Name: {manifest.Name}");
        context.Output.WriteLine($"Id: {manifest.Id}");
        context.Output.WriteLine($"Version: {manifest.Version}");
        context.Output.WriteLine($"Folder: {plugin.Folder}");
        context.Output.WriteLine(Strings.Format("ManifestHash", plugin.ManifestSha256));
        context.Output.WriteLine($"Tools: {string.Join(", ", manifest.Tools)}");
        foreach (var provided in manifest.Provides)
        {
            context.Output.WriteLine($"Provides: {provided.Id} {provided.Version}");
        }

        foreach (var required in manifest.Requires)
        {
            context.Output.WriteLine($"Requires: {required.Id} {required.Range}{(required.Optional ? " optional" : string.Empty)} MaxLevel={required.MaxLevel?.ToString() ?? "None"}");
        }

        context.Output.WriteLine(Strings.Get("NoCapabilities"));

        if (approved)
        {
            if (!string.Equals(hash, plugin.ManifestSha256, StringComparison.OrdinalIgnoreCase))
            {
                return Fail(context, Strings.Get("WrongHash"), Refused);
            }
        }
        else
        {
            context.Output.Write(Strings.Get("TrustQuestion"));
            if (!string.Equals(context.Input.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase))
            {
                return Fail(context, Strings.Get("Declined"), Refused);
            }
        }

        var store = PluginStore.Load(context.StoreFolder);
        var trusted = new Dictionary<string, string>(store.Trusted, StringComparer.Ordinal) { [id] = plugin.ManifestSha256 };
        PluginStore.Save(context.StoreFolder, store with { Trusted = trusted });
        context.Output.WriteLine($"trusted {id}");
        return Ok;
    });

    // An id keeps the first key it is bound to; only removing the plugin clears it.
    private static int BindPublisher(PluginsCliContext context, string id, string key) => Write(context, () =>
    {
        if (!PluginSignature.IsPublicKey(key))
        {
            return Fail(context, Strings.Get("BadPublisherKey"), Refused);
        }

        var store = PluginStore.Load(context.StoreFolder);
        if (store.PublisherKeys.TryGetValue(id, out var bound) && !string.Equals(bound, key, StringComparison.Ordinal))
        {
            return Fail(context, Strings.Format("PublisherBound", id), Refused);
        }

        var keys = new Dictionary<string, string>(store.PublisherKeys, StringComparer.Ordinal) { [id] = key };
        PluginStore.Save(context.StoreFolder, store with { PublisherKeys = keys });
        context.Output.WriteLine(Strings.Format("PublisherSet", id));
        return Ok;
    });

    private static int Remove(PluginsCliContext context, string id) => Write(context, () =>
    {
        if (Find(context, id) is { Source: PluginSource.BuiltIn })
        {
            return Fail(context, Strings.Format("BuiltInKept", id), Refused);
        }

        var store = PluginStore.Load(context.StoreFolder);
        var trusted = store.Trusted.Where(t => t.Key != id).ToDictionary(StringComparer.Ordinal);
        var keys = store.PublisherKeys.Where(k => k.Key != id).ToDictionary(StringComparer.Ordinal);
        var bindings = store.ContractBindings.Where(b => b.Value != id).ToDictionary(StringComparer.Ordinal);
        PluginStore.Save(context.StoreFolder, store with { Trusted = trusted, PublisherKeys = keys, ContractBindings = bindings });
        return SetPolicy(context, id, null);
    });

    private static int DevList(PluginsCliContext context)
    {
        foreach (var folder in PluginStore.Load(context.StoreFolder).DevFolders)
        {
            context.Output.WriteLine(folder);
        }

        return Ok;
    }

    private static int DevAdd(PluginsCliContext context, string folder) => Write(context, () =>
    {
        if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return Fail(context, Strings.Get("NotLocalPath"), Refused);
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(full))
        {
            context.Error.WriteLine(Strings.Format("DevFolderMissing", full));
        }

        context.Error.WriteLine(Strings.Get("DevWarning"));
        var store = PluginStore.Load(context.StoreFolder);
        PluginStore.Save(context.StoreFolder, store with { DevFolders = [.. store.DevFolders.Append(full).Distinct(StringComparer.OrdinalIgnoreCase)] });
        context.Output.WriteLine(Strings.Format("DevAdded", full));
        return Ok;
    });

    private static int DevRemove(PluginsCliContext context, string folder) => Write(context, () =>
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var store = PluginStore.Load(context.StoreFolder);
        PluginStore.Save(context.StoreFolder, store with { DevFolders = [.. store.DevFolders.Where(f => !string.Equals(f, full, StringComparison.OrdinalIgnoreCase))] });
        context.Output.WriteLine($"removed {full}");
        return Ok;
    });

    private static int SetPolicy(PluginsCliContext context, string id, string? mode)
    {
        var result = PolicyWriter.SetPlugin(context.PolicyFolder, id, mode);
        if (!result.Ok)
        {
            return Fail(context, result.Message, Refused);
        }

        context.Output.WriteLine(Strings.Format("PolicySet", id, mode ?? "-"));
        return Ok;
    }

    // Changes need an elevated terminal, and the folders they write are locked to administrators first.
    private static int Write(PluginsCliContext context, Func<int> change)
    {
        if (!context.IsAdmin())
        {
            return Fail(context, Strings.Get("NeedsElevation"), Refused);
        }

        context.Protect(context.StoreFolder);
        context.Protect(PluginStore.UserPluginsIn(context.StoreFolder));
        return change();
    }

    private static int Fail(PluginsCliContext context, string message, int code)
    {
        context.Error.WriteLine(message);
        return code;
    }
}
