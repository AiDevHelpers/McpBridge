using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace AiDevHelpers.Tray;

/// <summary>One part of the install: its name, the file it was read from, and its version. A missing file or one with no version data has no version.</summary>
public sealed record AboutComponent(string Name, string File, bool Found, string? Version);

public sealed record AboutLink(string Label, string Url);

/// <summary>
/// What the About page shows: this tray's version and build time, the version of each part in the package folder, and links.
/// Every fact is read from a file; nothing is hard-coded here except the file names the package holds.
/// </summary>
public sealed record AboutInfo(string Version, DateTime? Built, string PackageFolder, IReadOnlyList<AboutComponent> Components, IReadOnlyList<AboutLink> Links)
{
    private static readonly (string NameKey, string File, string Folder)[] Parts =
    [
        ("AboutCompTray", "AiDevHelpers.Tray.exe", ""),
        ("AboutCompHost", "AiDevHelpers.Host.exe", ""),
        ("AboutCompHttp", "AiDevHelpers.MCP.Http.exe", ""),
        ("AboutCompShim", "AiDevHelpers.MCP.Shim.exe", ""),
        ("AboutCompScriptHelper", "scripthelper.exe", ""),
        ("AboutCompVsExtension", "AiDevHelpers.Installers.Vs2026.Installer.vsix", "extensions"),
        ("AboutCompCodeExtension", "aidevhelpers-vscode.vsix", "extensions"),
    ];

    public static AboutInfo Read(string packageFolder)
    {
        var assembly = typeof(AboutInfo).Assembly;
        var version = TrimBuild(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)
            ?? assembly.GetName().Version?.ToString(3)
            ?? string.Empty;
        DateTime? built = string.IsNullOrEmpty(assembly.Location) || !System.IO.File.Exists(assembly.Location)
            ? null
            : System.IO.File.GetLastWriteTime(assembly.Location);
        var components = Parts.Select(part =>
        {
            var path = Path.Combine(packageFolder, part.Folder, part.File);
            var found = System.IO.File.Exists(path);
            return new AboutComponent(Strings.Get(part.NameKey), part.File, found, found ? VersionOf(path) : null);
        }).ToList();
        AboutLink[] links =
        [
            new(Strings.Get("AboutLinkRepo"), "https://github.com/AiDevHelpers/McpBridge"),
            new(Strings.Get("AboutLinkDocs"), "https://github.com/AiDevHelpers/McpBridge/tree/wip/docs"),
            new(Strings.Get("AboutLinkIssues"), "https://github.com/AiDevHelpers/McpBridge/issues"),
        ];
        return new AboutInfo(version, built, packageFolder, components, links);
    }

    private static string? TrimBuild(string? version) => string.IsNullOrWhiteSpace(version) ? null : version.Split('+')[0];

    private static string? VersionOf(string path) =>
        path.EndsWith(".vsix", StringComparison.OrdinalIgnoreCase) ? VsixVersion(path) : TrimBuild(FileVersionInfo.GetVersionInfo(path).ProductVersion);

    /// <summary>The version inside a .vsix: the Identity in a Visual Studio manifest, or <c>version</c> in a VS Code package.json.</summary>
    private static string? VsixVersion(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.GetEntry("extension.vsixmanifest") is { } manifest)
            {
                using var stream = manifest.Open();
                var identity = XDocument.Load(stream).Descendants().FirstOrDefault(e => e.Name.LocalName == "Identity");
                return identity?.Attribute("Version")?.Value;
            }

            if (zip.GetEntry("extension/package.json") is { } package)
            {
                using var stream = package.Open();
                using var document = JsonDocument.Parse(stream);
                return document.RootElement.TryGetProperty("version", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            }

            return null;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or JsonException or XmlException)
        {
            return null;
        }
    }
}

/// <summary>The "copy diagnostics" text: versions, service state and the running IDE instances, with the user name and profile folder hidden.</summary>
public static class AboutDiagnostics
{
    public static string Build(AboutInfo info, ServiceState service, IReadOnlyList<InstanceRow> instances, string userName, string userProfile)
    {
        var text = new StringBuilder();
        text.AppendLine(Strings.Format("AboutDiagTitle", info.Version, info.Built?.ToString(Strings.Get("LogsTimeFormat"), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty));
        text.AppendLine(Strings.Format("AboutDiagSystem", RuntimeInformation.OSDescription, RuntimeInformation.FrameworkDescription));
        text.AppendLine(Strings.Format("AboutDiagService", service));
        foreach (var component in info.Components)
        {
            text.AppendLine($"{component.Name}: {(component.Found ? component.Version ?? Strings.Get("AboutVersionUnknown") : Strings.Get("AboutNotFound"))}");
        }

        text.AppendLine(Strings.Format("AboutDiagInstances", instances.Count));
        foreach (var instance in instances)
        {
            text.AppendLine($"  {instance.Pid} {instance.Ide} {instance.Repo} {instance.Branch} {instance.Path}");
        }

        return Redact(text.ToString(), userName, userProfile);
    }

    private static string Redact(string text, string userName, string userProfile)
    {
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            text = text.Replace(userProfile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        }

        return string.IsNullOrWhiteSpace(userName) ? text : text.Replace(userName, "<user>", StringComparison.OrdinalIgnoreCase);
    }
}
