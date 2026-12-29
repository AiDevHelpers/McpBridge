using System.Text.RegularExpressions;
using AiDevHelpers.Helpers.LogHelper.Contracts;
using AiDevHelpers.Helpers.LogHelper.Models;

namespace AiDevHelpers.Helpers.LogHelper.Sources;

/// <summary>Serves <c>plugin:&lt;id&gt;</c>: the newest file of that plugin's log folder.</summary>
public sealed class PluginLogSourceProvider(string root, LogHelperOptions options) : ILogSourceProvider
{
    private static readonly Regex IdPattern = new(@"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+$", RegexOptions.CultureInvariant);

    public string Scheme => "plugin";

    public Task<IReadOnlyList<LogChannelInfo>> ListChannelsAsync(CancellationToken ct)
    {
        IReadOnlyList<LogChannelInfo> channels = !Directory.Exists(root)
            ? []
            : [.. Directory.GetDirectories(root).Select(Path.GetFileName).Where(id => IdPattern.IsMatch(id!)).Order(StringComparer.Ordinal)
                .Select(id => (Id: id!, File: Newest(id!))).Where(p => p.File is not null)
                .Select(p => new LogChannelInfo(new ChannelId(null, Scheme, p.Id), p.File!.Name, p.File.Length))];
        return Task.FromResult(channels);
    }

    // The id is checked before it becomes part of a path.
    public ILogSource Open(ChannelId id) =>
        IdPattern.IsMatch(id.Name) && Newest(id.Name) is { } file
            ? new FileLogSource(file.FullName, options)
            : throw new ArgumentException(Strings.Format("InvalidChannelId", id.ToString()), nameof(id));

    private FileInfo? Newest(string id)
    {
        var folder = new DirectoryInfo(Path.Combine(root, id));
        return folder.Exists && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint)
            ? folder.GetFiles("plugin-*.log").OrderBy(f => f.Name, StringComparer.Ordinal).LastOrDefault()
            : null;
    }
}
