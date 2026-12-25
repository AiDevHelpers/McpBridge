using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using AiDevHelpers.Plugins.Loader;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>What <see cref="PluginHosting.Add"/> needs. Only built-in plugins are loaded until release signing exists.</summary>
public sealed record PluginHostingOptions(
    string PluginsFolder,
    string DataRoot,
    ToolPolicyStore Policy,
    IPluginTrustStore Trust,
    ToolRegistry Registry,
    ILoggerFactory LoggerFactory,
    Func<string, IConfiguration> ConfigurationFor)
{
    /// <summary>Loads no plugin at all.</summary>
    public bool SafeMode { get; init; }
}

/// <summary>One plugin folder's outcome, for the log and <c>/healthz</c>.</summary>
public sealed record PluginStatus(string Name, string State, string? Reason, string? Message, bool Slow, IReadOnlyList<string> Tools);

/// <summary>The plugins of one server. Disposing it takes their tools out of the registry and unloads them.</summary>
public sealed class PluginSet : IDisposable
{
    private readonly PluginLoadReport? report;
    private readonly ToolRegistry registry;

    internal PluginSet(PluginLoadReport? report, ToolRegistry registry, IReadOnlyList<PluginStatus> plugins)
    {
        this.report = report;
        this.registry = registry;
        Plugins = plugins;
    }

    public IReadOnlyList<PluginStatus> Plugins { get; }

    public void Dispose()
    {
        foreach (var plugin in report?.Loaded ?? [])
        {
            registry.Unregister(plugin.Info.Id);
        }

        report?.Dispose();
    }
}

/// <summary>A plugin runs only with an explicit policy entry: none, or an unreadable file, means deny.</summary>
public sealed class ToolPolicyPluginPolicy(ToolPolicyStore store) : IPluginPolicy
{
    public ToolMode? ModeFor(string pluginId) => store.Current().Modes.TryGetValue(pluginId, out var mode) ? mode : null;
}

/// <summary>Trusts a built-in plugin whose folder only administrators can change. There is no signing yet, so nothing else is trusted.</summary>
public sealed class BuiltInPluginTrust(Func<string, bool> isProtected) : IPluginTrustStore
{
    public bool IsTrusted(DiscoveredPlugin plugin) => plugin.Source == PluginSource.BuiltIn && isProtected(plugin.Folder);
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

    /// <summary>The installed server's plugins: the <c>Plugins</c> folder beside the program.</summary>
    public static PluginSet AddBuiltInPlugins(IServiceCollection services, IConfiguration configuration, ILoggerFactory loggerFactory)
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AiDevHelpers", "Plugins");
        return Add(services, new PluginHostingOptions(
            Path.Combine(AppContext.BaseDirectory, "Plugins"),
            data,
            new ToolPolicyStore(ToolPolicyStore.DefaultPath),
            new BuiltInPluginTrust(PluginFolderGuard.IsProtected),
            ToolRegistry.Default,
            loggerFactory,
            id => configuration.GetSection("Plugins:" + id))
        {
            SafeMode = configuration.GetValue("Plugins:SafeMode", false),
        });
    }

    public static PluginSet Add(IServiceCollection services, PluginHostingOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        var log = options.LoggerFactory.CreateLogger(typeof(PluginHosting).FullName!);
        var statuses = new List<PluginStatus>();
        PluginLoadReport? report = null;
        try
        {
            report = PluginHost.LoadAll(
                [new PluginRoot(options.PluginsFolder, PluginSource.BuiltIn)],
                options.SafeMode,
                options.Trust,
                new ToolPolicyPluginPolicy(options.Policy),
                new PluginLoadOptions(options.DataRoot, options.ConfigurationFor, options.LoggerFactory)
                {
                    IsToolNameTaken = name => options.Registry.Find(name) is not null,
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
            statuses.Add(AddTools(services, options.Registry, plugin));
        }

        foreach (var status in statuses)
        {
            log.LogInformation("Plugin {Name}: {State} {Reason} {Message}", status.Name, status.State, status.Reason, status.Message);
        }

        return new PluginSet(report, options.Registry, statuses);
    }

    private static PluginStatus AddTools(IServiceCollection services, ToolRegistry registry, LoadedPlugin plugin)
    {
        var name = plugin.Info.Name;
        try
        {
            var tools = plugin.CreateTools();
            var descriptors = plugin.Tools.Select(declared =>
            {
                // The plugin describes its own tools, so the stricter of that and the method's [DangerousTool] counts.
                var marked = tools.First(t => t.ProtocolTool.Name == declared.Name).Metadata.OfType<DangerousToolAttribute>()
                    .Select(a => a.Level).DefaultIfEmpty(DangerLevel.None).Max();
                return new ToolDescriptor(declared.Name, plugin.Info.Id, marked > declared.Level ? marked : declared.Level, declared.DefaultMode);
            }).ToList();

            var result = registry.Register(plugin.Info.Id, descriptors);
            if (result != RegistrationResult.Registered)
            {
                return new PluginStatus(name, Skipped, nameof(SkipReason.ToolNameTaken), result.ToString(), false, []);
            }

            foreach (var tool in tools)
            {
                services.AddSingleton<McpServerTool>(new PluginTool(tool, plugin.Services));
            }

            return new PluginStatus(name, Loaded, null, null, plugin.IsSlow, [.. descriptors.Select(d => d.Name)]);
        }
        catch (Exception ex)
        {
            return new PluginStatus(name, Skipped, nameof(SkipReason.SetupFailed), ex.Message, false, []);
        }
    }

    /// <summary>A plugin's tool sees the plugin's own services for the call, not the host's.</summary>
    private sealed class PluginTool(McpServerTool inner, IServiceProvider services) : DelegatingMcpServerTool(inner)
    {
        public override ValueTask<CallToolResult> InvokeAsync(RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken = default)
        {
            request.Services = services;
            return base.InvokeAsync(request, cancellationToken);
        }
    }
}
