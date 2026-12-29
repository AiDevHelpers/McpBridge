using System.Diagnostics;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using AiDevHelpers.Common;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.Updates;
using AiDevHelpers.Plugins.Loader;
using AiDevHelpers.Plugins.Manifest;
using AiDevHelpers.Plugins.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>What <see cref="PluginHosting.Add"/> needs.</summary>
public sealed record PluginHostingOptions(
    string PluginsFolder,
    string DataRoot,
    ToolPolicyStore Policy,
    IPluginTrustStore Trust,
    ToolRegistry Registry,
    ILoggerFactory LoggerFactory)
{
    /// <summary>Where plugin setting values come from; without one every setting has its default.</summary>
    public IPluginValueSource? Values { get; init; }

    /// <summary>Where the settings declarations are written for the tray and IDEs; null writes none.</summary>
    public string? SchemaPath { get; init; }

    /// <summary>Loads no plugin at all.</summary>
    public bool SafeMode { get; init; }

    /// <summary>The folder of plugins the person added, or null.</summary>
    public string? UserFolder { get; init; }

    /// <summary>Folders plugins are being developed in. Their tools always ask.</summary>
    public IReadOnlyList<string> DevFolders { get; init; } = [];

    /// <summary>How long a plugin's tool call may run, the wait for a free slot included.</summary>
    public TimeSpan CallTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>The most text one plugin tool result may hold.</summary>
    public int MaxResultCharacters { get; init; } = 200_000;

    /// <summary>How many calls into one plugin may run at once.</summary>
    public int MaxConcurrentCalls { get; init; } = 4;

    /// <summary>False when the policy file could have been written by a non-administrator: no plugin loads then.</summary>
    public Func<bool> PolicyIsProtected { get; init; } = () => true;

    /// <summary>Contract id to the plugin it is bound to, from the administrators' store.</summary>
    public IReadOnlyDictionary<string, string> ContractBindings { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>A problem of a loaded plugin: an ignored setting (the item is its key) or a failed service (the item is its class).</summary>
public sealed record PluginError(string Code, string PluginId, string Item);

/// <summary>One plugin folder's outcome, for the log and <c>/healthz</c>.</summary>
public sealed record PluginStatus(string Name, string State, string? Reason, string? Message, bool Slow, IReadOnlyList<string> Tools)
{
    /// <summary>True for a plugin from a dev folder: every one of its tools asks.</summary>
    public bool DevMode { get; init; }

    /// <summary>The contracts the plugin provides.</summary>
    public IReadOnlyList<string> Provides { get; init; } = [];

    /// <summary>The contracts the plugin requires.</summary>
    public IReadOnlyList<string> Requires { get; init; } = [];

    /// <summary>What is wrong with a plugin that still runs.</summary>
    public IReadOnlyList<PluginError> Errors { get; init; } = [];
}

/// <summary>The plugins of one server. Disposing it takes their tools out of the registry and unloads them.</summary>
public sealed class PluginSet : IDisposable
{
    private readonly PluginLoadReport? report;
    private readonly ToolRegistry registry;

    private readonly List<IDisposable> listeners;

    internal PluginSet(PluginLoadReport? report, ToolRegistry registry, List<IDisposable> listeners)
    {
        this.report = report;
        this.registry = registry;
        this.listeners = listeners;
    }

    /// <summary>The current state of each plugin folder; a plugin blocked for repeated errors changes here.</summary>
    public IReadOnlyList<PluginStatus> Plugins => registry.Plugins;

    public void Dispose()
    {
        listeners.ForEach(l => l.Dispose());
        foreach (var plugin in report?.Loaded ?? [])
        {
            registry.Unregister(plugin.Info.Id);
        }

        registry.Plugins = [];
        report?.Dispose();
    }
}

/// <summary>A plugin runs only with an explicit policy entry: none, or an unreadable file, means deny.</summary>
public sealed class ToolPolicyPluginPolicy(ToolPolicyStore store, Func<bool>? isProtected = null) : IPluginPolicy
{
    public ToolMode? ModeFor(string pluginId) =>
        isProtected?.Invoke() != false && store.Current().Modes.TryGetValue(pluginId, out var mode) ? mode : null;
}

/// <summary>
/// What may run: a built-in plugin in a folder only administrators can change; a user plugin that is also trusted at this manifest hash;
/// and a plugin in a dev folder, which the person added as an administrator. A plugin bound to a publisher key must also be signed by it.
/// </summary>
public sealed class HostPluginTrust(Func<string, bool> isProtected, PluginStoreData store) : IPluginTrustStore
{
    public bool IsTrusted(DiscoveredPlugin plugin) => plugin.Source switch
    {
        PluginSource.BuiltIn => isProtected(plugin.Folder),
        PluginSource.User => store.Trusted.TryGetValue(plugin.Manifest.Id, out var hash)
            && string.Equals(hash, plugin.ManifestSha256, StringComparison.OrdinalIgnoreCase)
            && (!store.PublisherKeys.TryGetValue(plugin.Manifest.Id, out var key)
                || PluginSignature.IsSignedBy(plugin.Folder, plugin.ManifestSha256, key))
            && isProtected(plugin.Folder),
        PluginSource.Dev => true,
        _ => false,
    };
}

/// <summary>Whether a folder can be changed by administrators only.</summary>
public static class PluginFolderGuard
{
    private const int GenericWrite = 0x40000000;
    private const int GenericAll = 0x10000000;

    private const int WriteRights = (int)(FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete
        | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership
        | FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes) | GenericWrite | GenericAll;

    private static readonly HashSet<string> Admins = new(StringComparer.Ordinal)
    {
        "S-1-5-32-544", // Administrators
        "S-1-5-18", // SYSTEM
        "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", // TrustedInstaller
    };

    /// <summary>The folder, its parent and everything in it: no link, and only administrators may write.</summary>
    public static bool IsProtected(string folder)
    {
        try
        {
            var root = new DirectoryInfo(folder);
            var entries = root.EnumerateFileSystemInfos("*", SearchOption.AllDirectories).Prepend(root);
            if (root.Parent is { } parent)
            {
                entries = entries.Prepend(parent);
            }

            return entries.All(entry => !entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && OnlyAdminsCanWrite(
                entry is DirectoryInfo directory ? directory.GetAccessControl() : ((FileInfo)entry).GetAccessControl()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>A file that exists, is not a link and only administrators may write.</summary>
    public static bool IsAdminOnlyFile(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) && OnlyAdminsCanWrite(file.GetAccessControl());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The owner is an administrator and no other account has a write right that applies to the object itself.</summary>
    public static bool OnlyAdminsCanWrite(FileSystemSecurity security)
    {
        if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || !Admins.Contains(owner.Value))
        {
            return false;
        }

        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType == AccessControlType.Allow
                && !rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)
                && ((int)rule.FileSystemRights & WriteRights) != 0
                && !Admins.Contains(rule.IdentityReference.Value))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Loads the plugins into a server. No plugin can stop the server: a failure skips that plugin and is reported.</summary>
public static class PluginHosting
{
    private const string Loaded = "loaded";
    private const string Skipped = "skipped";

    /// <summary>The installed server's plugins: built in beside the program, the person's, and their dev folders.</summary>
    public static PluginSet AddInstalledPlugins(IServiceCollection services, IConfiguration configuration, ILoggerFactory loggerFactory)
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AiDevHelpers", "Plugins");
        var storeFolder = PluginStore.DefaultFolder;
        var store = PluginFolderGuard.IsAdminOnlyFile(PluginStore.FileIn(storeFolder)) ? PluginStore.Load(storeFolder) : PluginStoreData.Empty;
        return Add(services, new PluginHostingOptions(
            Path.Combine(AppContext.BaseDirectory, "Plugins"),
            data,
            new ToolPolicyStore(ToolPolicyStore.DefaultPath),
            new HostPluginTrust(PluginFolderGuard.IsProtected, store),
            ToolRegistry.Default,
            loggerFactory)
        {
            Values = new StoredPluginValues(
                new PluginSettingsStore(Path.Combine(storeFolder, PluginSettingsStore.GlobalFileName), SettingsAuditPath),
                PluginFolderGuard.IsAdminOnlyFile,
                TimeSpan.FromSeconds(2)),
            SchemaPath = SettingsSchema.DefaultPath,
            SafeMode = configuration.GetValue("Plugins:SafeMode", false),
            UserFolder = PluginStore.UserPluginsIn(storeFolder),
            DevFolders = store.DevFolders,
            ContractBindings = store.ContractBindings,
            PolicyIsProtected = () => PluginFolderGuard.IsAdminOnlyFile(ToolPolicyStore.DefaultPath),
        });
    }

    /// <summary>Where changes to plugin settings are recorded, without their values.</summary>
    public static string SettingsAuditPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "logs", "settings-audit.log");

    /// <summary>The repository of the folder the current request names, or null.</summary>
    public static string? CurrentRepository() => RepoSettingsFile.FindRepoRootFromFolder(ChatRequest.CurrentFolder);

    public static PluginSet Add(IServiceCollection services, PluginHostingOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        var log = options.LoggerFactory.CreateLogger(typeof(PluginHosting).FullName!);
        var statuses = new List<PluginStatus>();
        PluginLoadReport? report = null;
        var trust = new DevRecordingTrust(options.Trust);
        var policy = new ToolPolicyPluginPolicy(options.Policy, options.PolicyIsProtected);
        var contracts = new PluginContractGate(
            policy.ModeFor,
            trust.DevIds.Contains,
            () => options.Policy.Current().IsStrict,
            (provider, operation) => options.Policy.Current().Tighten(
                ToolMode.Allow,
                trust.Manifests.TryGetValue(provider, out var declared)
                    ? Gates(provider, declared.PolicyItems.Where(i => i.Contracts.Any(c => operation.StartsWith(c + ".", StringComparison.Ordinal))))
                    : []));
        try
        {
            var roots = new List<PluginRoot> { new(options.PluginsFolder, PluginSource.BuiltIn) };
            if (options.UserFolder is { } user)
            {
                roots.Add(new PluginRoot(user, PluginSource.User));
            }

            foreach (var folder in options.DevFolders)
            {
                log.LogWarning("Plugin dev mode: code in {Folder} runs unchecked", folder);
                roots.Add(new PluginRoot(folder, PluginSource.Dev));
            }

            report = PluginHost.LoadAll(
                roots,
                options.SafeMode,
                trust,
                policy,
                new PluginLoadOptions(options.DataRoot, options.LoggerFactory)
                {
                    Values = options.Values,
                    CurrentRepository = CurrentRepository,
                    IsToolNameTaken = name => options.Registry.Find(name) is not null,
                    ContractBindings = options.ContractBindings,
                    AllowContractCall = contracts.Allow,
                    ApproveOperation = contracts.ApproveAsync,
                });
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Plugins could not be loaded from {Folder}", options.PluginsFolder);
            statuses.Add(new PluginStatus(Path.GetFileName(options.PluginsFolder), Skipped, nameof(SkipReason.UnreadableFile), ex.Message, false, []));
        }

        foreach (var skipped in report?.Skipped ?? [])
        {
            statuses.Add(new PluginStatus(Path.GetFileName(skipped.Folder), Skipped, skipped.Reason.ToString(), skipped.Message, false, []));
        }

        foreach (var plugin in report?.Loaded ?? [])
        {
            var status = AddTools(services, options, plugin, trust.DevIds.Contains(plugin.Info.Id));
            var manifest = trust.Manifests.GetValueOrDefault(plugin.Info.Id);
            statuses.Add(status with
            {
                Provides = [.. manifest?.Provides.Select(p => p.Id) ?? []],
                Requires = [.. manifest?.Requires.Select(q => q.Id) ?? []],
            });
        }

        foreach (var status in statuses)
        {
            log.LogInformation("Plugin {Name}: {State} {Reason} {Message}", status.Name, status.State, status.Reason, status.Message);
        }

        options.Registry.Plugins = statuses;
        WriteSchema(options, report, trust, log);
        var listeners = new List<IDisposable>();
        foreach (var plugin in report?.Loaded ?? [])
        {
            WatchErrors(options, plugin, trust.Manifests.GetValueOrDefault(plugin.Info.Id), listeners);
        }

        return new PluginSet(report, options.Registry, listeners);
    }

    // A plugin that did not load is listed too, with why, so its settings do not vanish from the screens.
    private static void WriteSchema(PluginHostingOptions options, PluginLoadReport? report, DevRecordingTrust trust, ILogger log)
    {
        if (options.SchemaPath is not { } path)
        {
            return;
        }

        var loaded = (report?.Loaded ?? []).Select(p => p.Info.Id).ToHashSet(StringComparer.Ordinal);
        var owners = loaded.Where(trust.Manifests.ContainsKey).Select(id => Owner(trust.Manifests[id], Loaded))
            .Concat((report?.Skipped ?? []).Select(s => ReadManifest(s.Folder) is { } manifest ? Owner(manifest, s.Reason.ToString()) : null).OfType<SettingsOwner>())
            .DistinctBy(o => o.Id);
        try
        {
            SettingsSchema.Create(owners.OrderBy(o => o.Id, StringComparer.Ordinal)).Write(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "The settings schema could not be written to {Path}", path);
        }
    }

    private static SettingsOwner Owner(PluginManifest manifest, string state) =>
        new(manifest.Id, manifest.Name, state, manifest.Settings, manifest.Pages, manifest.PolicyItems);

    private static PluginManifest? ReadManifest(string folder)
    {
        try
        {
            using var stream = File.OpenRead(Path.Combine(folder, "plugin.xml"));
            var result = PluginManifestReader.Read(stream);
            return result.IsValid ? result.Manifest : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Read again whenever a service fails or the global settings change.
    private static void WatchErrors(PluginHostingOptions options, LoadedPlugin plugin, PluginManifest? manifest, List<IDisposable> listeners)
    {
        var id = plugin.Info.Id;
        var stored = options.Values as StoredPluginValues;
        void Refresh() => Change(options.Registry, plugin.Info.Name, status => status with
        {
            Errors =
            [
                .. (stored?.Check(id, manifest?.Settings ?? []) ?? []).Select(p => new PluginError(p.Code, id, p.Key)),
                .. plugin.ServiceFailures.Select(f => new PluginError(f.Code, id, f.Service)),
            ],
        });

        plugin.ServiceFailed += (_, _) => Refresh();
        if (stored is not null)
        {
            listeners.Add(stored.OnChanged(id, Refresh));
        }

        Refresh();
    }

    // Errors and blocks arrive on their own threads; each one replaces the whole list.
    private static void Change(ToolRegistry registry, string name, Func<PluginStatus, PluginStatus> change)
    {
        lock (registry)
        {
            registry.Plugins = [.. registry.Plugins.Select(p => p.Name == name ? change(p) : p)];
        }
    }

    private static PluginStatus AddTools(IServiceCollection services, PluginHostingOptions options, LoadedPlugin plugin, bool devMode)
    {
        var registry = options.Registry;
        var name = plugin.Info.Name;
        try
        {
            var tools = plugin.CreateTools();
            var descriptors = plugin.Tools.Select(declared =>
            {
                // The plugin describes its own tools, so the stricter of that and the method's [DangerousTool] counts.
                var marked = tools.First(t => t.ProtocolTool.Name == declared.Name).Metadata.OfType<DangerousToolAttribute>()
                    .Select(a => a.Level).DefaultIfEmpty(DangerLevel.None).Max();
                return new ToolDescriptor(declared.Name, plugin.Info.Id, marked > declared.Level ? marked : declared.Level, declared.DefaultMode, ForceAsk: devMode)
                {
                    Gates = [.. Gates(plugin.Info.Id, plugin.PolicyItems.Where(i => i.Tools.Contains(declared.Name, StringComparer.Ordinal)))],
                };
            }).ToList();

            var result = registry.Register(plugin.Info.Id, descriptors);
            if (result != RegistrationResult.Registered)
            {
                return new PluginStatus(name, Skipped, nameof(SkipReason.ToolNameTaken), result.ToString(), false, []);
            }

            var breaker = new PluginBreaker(plugin.Info.Id, () => MarkBlocked(registry, name));
            var limits = new PluginLimits(options.CallTimeout, options.MaxResultCharacters, new SemaphoreSlim(options.MaxConcurrentCalls));
            foreach (var tool in tools)
            {
                services.AddSingleton<McpServerTool>(new PluginTool(tool, plugin.Services, breaker, limits));
            }

            return new PluginStatus(name, Loaded, null, null, plugin.IsSlow, [.. descriptors.Select(d => d.Name)]) { DevMode = devMode };
        }
        catch (Exception ex)
        {
            return new PluginStatus(name, Skipped, nameof(SkipReason.SetupFailed), ex.Message, false, []);
        }
    }

    private static IEnumerable<PolicyGate> Gates(string pluginId, IEnumerable<PolicyItemDescriptor> items) =>
        items.Select(i => new PolicyGate($"{pluginId}/{i.Id}", i.DefaultMode));

    private static void MarkBlocked(ToolRegistry registry, string name) =>
        Change(registry, name, p => p with { State = "denied", Reason = "RepeatedErrors" });

    /// <summary>
    /// Three unexpected errors from one plugin within ten minutes block it until the server restarts. The server cannot write the
    /// administrators' policy file, so the block is not stored.
    /// </summary>
    private sealed class PluginBreaker(string pluginId, Action blocked)
    {
        private const int Limit = 3;
        private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
        private readonly Lock gate = new();
        private readonly Queue<DateTime> errors = new();

        public string PluginId { get; } = pluginId;

        public bool IsOpen { get; private set; }

        public void RecordError()
        {
            lock (gate)
            {
                var now = DateTime.UtcNow;
                errors.Enqueue(now);
                while (now - errors.Peek() > Window)
                {
                    errors.Dequeue();
                }

                if (!IsOpen && errors.Count >= Limit)
                {
                    IsOpen = true;
                    blocked();
                }
            }
        }
    }

    private sealed class DevRecordingTrust(IPluginTrustStore inner) : IPluginTrustStore
    {
        public HashSet<string> DevIds { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, AiDevHelpers.Plugins.Manifest.PluginManifest> Manifests { get; } = new(StringComparer.Ordinal);

        public bool IsTrusted(DiscoveredPlugin plugin)
        {
            var trusted = inner.IsTrusted(plugin);
            if (trusted)
            {
                Manifests.TryAdd(plugin.Manifest.Id, plugin.Manifest);
            }

            if (trusted && plugin.Source == PluginSource.Dev)
            {
                DevIds.Add(plugin.Manifest.Id);
            }

            return trusted;
        }
    }

    /// <summary>What one plugin's calls are held to. The slots are shared by all its tools.</summary>
    private sealed record PluginLimits(TimeSpan Timeout, int MaxResultCharacters, SemaphoreSlim Slots);

    /// <summary>A plugin's tool sees the plugin's own services for the call, not the host's.</summary>
    private sealed class PluginTool(McpServerTool inner, IServiceProvider services, PluginBreaker breaker, PluginLimits limits) : DelegatingMcpServerTool(inner)
    {
        public override async ValueTask<CallToolResult> InvokeAsync(RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken = default)
        {
            if (breaker.IsOpen)
            {
                return Refused("PluginBlocked");
            }

            // The server's channel, read before the plugin's own services replace them.
            var channel = request.Services?.GetService<IApprovalChannel>();
            var clock = Stopwatch.StartNew();
            if (!await limits.Slots.WaitAsync(limits.Timeout, cancellationToken).ConfigureAwait(false))
            {
                return Refused("PluginBusy");
            }

            var left = limits.Timeout - clock.Elapsed;
            left = left > TimeSpan.Zero ? left : TimeSpan.Zero;
            var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var deadline = new CallDeadline(stop, left);
            request.Services = services;

            // On its own thread, so a tool that blocks cannot hold the caller past the timeout.
            Task<CallToolResult> call;
            using (PluginContractGate.Enter(channel, deadline, stop.Token))
            {
                call = Task.Run(async () => await InvokeInnerAsync(request, stop.Token).ConfigureAwait(false), CancellationToken.None);
            }


            // A call that is given up on keeps its slot until it really ends.
            _ = call.ContinueWith(
                done =>
                {
                    _ = done.Exception;
                    limits.Slots.Release();
                    stop.Dispose();
                },
                TaskScheduler.Default);
            try
            {
                var result = await call.WaitAsync(stop.Token).ConfigureAwait(false);
                return Length(result) > limits.MaxResultCharacters ? Refused("PluginResultTooLarge") : result;
            }
            catch (Exception ex) when (ex is ApprovalDeniedException or ContractUnavailableException)
            {
                // A refusal is the host's answer, not the plugin crashing.
                return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = Strings.Format("PluginCallRefused", breaker.PluginId, ex.Message) }] };
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                breaker.RecordError();
                return Refused("PluginTimedOut");
            }
            catch (Exception ex) when (ex is not (McpException or OperationCanceledException or ArgumentException or JsonException))
            {
                // An error the tool reports on purpose, a cancel and a call with wrong arguments are not the plugin crashing.
                breaker.RecordError();
                throw;
            }
        }

        private ValueTask<CallToolResult> InvokeInnerAsync(RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken) =>
            base.InvokeAsync(request, cancellationToken);

        private static long Length(CallToolResult result) =>
            result.Content.Sum(block => block is TextContentBlock text ? (long)text.Text.Length : 0)
            + (result.StructuredContent?.ToString()?.Length ?? 0);

        private CallToolResult Refused(string message) =>
            new() { IsError = true, Content = [new TextContentBlock { Text = Strings.Format(message, breaker.PluginId) }] };
    }
}
