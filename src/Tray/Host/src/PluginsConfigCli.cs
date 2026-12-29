using AiDevHelpers.Common;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.Plugins.Loader;
using AiDevHelpers.Plugins.Settings;

namespace AiDevHelpers.Host;

/// <summary>
/// <c>plugins config get|set|reset</c>: a plugin's settings, as its manifest declares them. A global change needs an elevated
/// terminal; a repo change writes a file in the repo and needs none. Secrets are never shown or written.
/// </summary>
internal static class PluginsConfigCli
{
    private const int Ok = 0;
    private const int Refused = 1;
    private const int BadUsage = 2;

    public static int Run(string[] args, PluginsCliContext context, Func<string, DiscoveredPlugin?> find)
    {
        var words = new List<string>();
        string? scope = null;
        string? repo = null;
        for (var index = 0; index < args.Length; index++)
        {
            if (args[index] is "--scope" or "--repo" && index + 1 < args.Length)
            {
                if (args[index] == "--scope")
                {
                    scope = args[++index];
                }
                else
                {
                    repo = args[++index];
                }
            }
            else
            {
                words.Add(args[index]);
            }
        }

        if (scope is not (null or "global" or "repo"))
        {
            return Fail(context, Strings.Get("Usage"), BadUsage);
        }

        // Naming a repo is asking for its level.
        scope ??= repo is null ? "global" : "repo";
        if (words is not (["get", _] or ["get", _, _] or ["set", _, _, _] or ["reset", _, _]))
        {
            return Fail(context, Strings.Get("Usage"), BadUsage);
        }

        if (find(words[1]) is not { } plugin)
        {
            return Fail(context, Strings.Format("NoPlugin", words[1]), Refused);
        }

        string? root = null;
        if (repo is not null || scope == "repo")
        {
            root = RepoSettingsFile.FindRepoRootFromFolder(repo ?? Environment.CurrentDirectory);
            if (root is null)
            {
                return Fail(context, Strings.Format("NotARepo", repo ?? Environment.CurrentDirectory), Refused);
            }
        }

        var store = new PluginSettingsStore(Path.Combine(context.StoreFolder, PluginSettingsStore.GlobalFileName), context.SettingsAudit);
        var id = plugin.Manifest.Id;
        if (words[0] == "get")
        {
            var asked = words.Count == 3 ? words[2] : null;
            var settings = plugin.Manifest.Settings.Where(s => asked is null || s.Key == asked).ToList();
            if (asked is not null && settings.Count == 0)
            {
                return Fail(context, Strings.Format("NoSetting", id, asked), Refused);
            }

            foreach (var setting in settings)
            {
                context.Output.WriteLine(Line(store, id, setting, root));
            }

            return Ok;
        }

        if (plugin.Manifest.Settings.FirstOrDefault(s => s.Key == words[2]) is not { } changed)
        {
            return Fail(context, Strings.Format("NoSetting", id, words[2]), Refused);
        }

        if (scope == "global")
        {
            if (!context.IsAdmin())
            {
                return Fail(context, Strings.Get("NeedsElevation"), Refused);
            }

            // The folder is locked first, so the file written in it counts.
            context.Protect(context.StoreFolder);
        }

        var target = scope == "repo" ? root : null;
        var actor = Environment.UserName + " cli";
        try
        {
            if (words[0] == "set")
            {
                store.Set(id, changed, words[3], target, actor);
            }
            else if (!store.Reset(id, changed, target, actor))
            {
                context.Output.WriteLine(Strings.Format("SettingNotSet", changed.Key));
                return Ok;
            }
        }
        catch (PluginSettingException ex)
        {
            return Fail(context, $"{ex.Code} {ex.Message}", Refused);
        }

        context.Output.WriteLine($"{words[0]} {id} {changed.Key} scope={scope}");
        return Ok;
    }

    /// <summary><c>plugins log-level id level</c>: how much of what a plugin logs is kept. Machine-wide, so it needs elevation.</summary>
    public static int LogLevel(PluginsCliContext context, string id, string level, DiscoveredPlugin? plugin)
    {
        if (plugin is null)
        {
            return Fail(context, Strings.Format("NoPlugin", id), Refused);
        }

        if (!context.IsAdmin())
        {
            return Fail(context, Strings.Get("NeedsElevation"), Refused);
        }

        context.Protect(context.StoreFolder);
        var store = new PluginSettingsStore(Path.Combine(context.StoreFolder, PluginSettingsStore.GlobalFileName), context.SettingsAudit);
        try
        {
            store.Set(plugin.Manifest.Id, PluginLogLevel.Descriptor, level, null, Environment.UserName + " cli");
        }
        catch (PluginSettingException ex)
        {
            return Fail(context, $"{ex.Code} {ex.Message}", Refused);
        }

        context.Output.WriteLine($"log-level {id} {level}");
        return Ok;
    }

    private static string Line(PluginSettingsStore store, string id, SettingDescriptor setting, string? repo)
    {
        if (setting.IsSecret)
        {
            return $"{setting.Key} (secret)";
        }

        var line = $"{setting.Key} global={store.Find(id, setting.Key, null) ?? "-"}";
        if (repo is not null)
        {
            line += $" repo={store.Find(id, setting.Key, repo) ?? "-"}";
        }

        return $"{line} default={setting.Default ?? "-"}";
    }

    private static int Fail(PluginsCliContext context, string message, int code)
    {
        context.Error.WriteLine(message);
        return code;
    }
}
