using System.IO;
using System.Text.Json;

namespace AiDevHelpers.Tray;

/// <summary>Maps the repo edition box to the saved override: "Follow" (no override), "Normal" or "Insiders".</summary>
public static class RepoEditionChoice
{
    public const string Follow = "Follow";

    /// <summary>The override to save for a box choice; null removes the override so the global value applies.</summary>
    public static string? ToSaved(string choice) => choice == Follow ? null : choice;

    /// <summary>The box choice for a saved override; no override shows Follow.</summary>
    public static string FromSaved(string? saved) => saved ?? Follow;
}

/// <summary>The Host's answer to a setedition line: ok, or a refusal with its message.</summary>
public sealed record GlobalEditionReply(bool Ok, string Message)
{
    /// <summary>Reads the reply line: "ok", or "refused &lt;message&gt;". Anything else is a failure.</summary>
    public static GlobalEditionReply Parse(string reply) =>
        reply == "ok"
            ? new GlobalEditionReply(true, string.Empty)
            : reply.StartsWith("refused ", StringComparison.Ordinal)
                ? new GlobalEditionReply(false, reply["refused ".Length..])
                : new GlobalEditionReply(false, "The service did not answer as expected.");
}

/// <summary>What the tray does at start: show the window, start it minimized on the taskbar, or start hidden in the tray.</summary>
public enum StartupMode
{
    /// <summary>The window opens at start.</summary>
    Open,

    /// <summary>The window starts minimized to the taskbar.</summary>
    Minimized,

    /// <summary>The window starts hidden in the tray, and minimizing it hides it there too.</summary>
    Tray,

    /// <summary>The tray starts at sign-in, hidden in the tray, and minimizing it hides it there too.</summary>
    SignIn,
}

/// <summary>The tray's own settings, in <c>%LOCALAPPDATA%\AiDevHelpers\tray\settings.json</c>: <c>{"startup":"open"}</c>.</summary>
public sealed record TraySettings(StartupMode Startup)
{
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AiDevHelpers", "tray", "settings.json");

    /// <summary>The saved settings, or the defaults when the file is missing or unusable.</summary>
    public static TraySettings Read(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("startup", out var value)
                    && value.ValueKind == JsonValueKind.String
                    && Parse(value.GetString()) is { } mode)
                {
                    return new TraySettings(mode);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Unusable: the defaults apply.
        }

        return new TraySettings(StartupMode.Open);
    }

    public static void Write(string path, StartupMode mode) => Update(path, root => root["startup"] = Name(mode));

    /// <summary>The saved Visual Studio edition ("Insiders", or "Normal" when stored), or null when none is saved.</summary>
    public static string? ReadEdition(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("visualStudioEdition", out var value) && value.ValueKind == JsonValueKind.String)
                {
                    return value.GetString();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Unusable: no edition saved.
        }

        return null;
    }

    /// <summary>Saves the Visual Studio edition, keeping the startup mode and other keys.</summary>
    public static void WriteEdition(string path, string edition) => Update(path, root => root["visualStudioEdition"] = edition);

    // Reads the file as an object, changes one key, and writes it back. Keys this code does not know are kept.
    private static void Update(string path, Action<System.Text.Json.Nodes.JsonObject> change)
    {
        System.Text.Json.Nodes.JsonObject root = new();
        try
        {
            if (File.Exists(path) && System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path)) is System.Text.Json.Nodes.JsonObject existing)
            {
                root = existing;
            }
        }
        catch (JsonException)
        {
            // An unreadable file is replaced; its contents were not usable anyway.
        }

        change(root);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, root.ToJsonString());
    }

    private static string Name(StartupMode mode) => mode switch
    {
        StartupMode.Minimized => "minimized",
        StartupMode.Tray => "tray",
        StartupMode.SignIn => "signin",
        StartupMode.Open => "open",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    private static StartupMode? Parse(string? name) => name switch
    {
        "open" => StartupMode.Open,
        "minimized" => StartupMode.Minimized,
        "tray" => StartupMode.Tray,
        "signin" => StartupMode.SignIn,
        _ => null,
    };
}
