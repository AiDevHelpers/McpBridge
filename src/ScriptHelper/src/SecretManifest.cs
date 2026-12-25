using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>How an executable is pinned in an approval: by the SHA-256 of the file (tools that never change in place), or by its full path and Authenticode publisher (tools that update, like git or dotnet).</summary>
public enum PinKind
{
    Hash,
    Signer,
}

/// <summary>
/// One allowed use of a secret: which secret, which executable (a bare file name), how it is pinned, the exact arguments (or a template with
/// <c>{{arg}}</c> slots), the hosts it may reach, and how the secret reaches it (<c>stdin</c> or <c>env:NAME</c>). It holds names only, never a value.
/// </summary>
public sealed record SecretUseEntry(string Secret, string Executable, PinKind Pin, IReadOnlyList<string> Args, IReadOnlyList<string> Hosts, string Delivery)
{
    /// <summary>A template argument that takes one ordinary value (no flag, glob, whitespace or shell character).</summary>
    public const string Slot = "{{arg}}";

    private const int MaxSlotLength = 260;

    /// <summary>SHA-256 over every field, so changing any of them is a different entry and invalidates its approval.</summary>
    public string Hash()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        Field(writer, "ScriptHelper.SecretEntry.v1");
        Field(writer, Secret);
        Field(writer, Executable.ToLowerInvariant());
        Field(writer, Pin == PinKind.Hash ? "hash" : "signer");
        writer.Write(Args.Count);
        foreach (var arg in Args)
            Field(writer, arg);

        var hosts = Hosts.Select(h => h.ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal).ToList();
        writer.Write(hosts.Count);
        foreach (var host in hosts)
            Field(writer, host);

        Field(writer, Delivery.ToLowerInvariant());
        writer.Flush();
        return AiDevHelpers.Common.Sha256Hex.OfBytes(stream.ToArray());
    }

    /// <summary>True only when the executable name, every argument, the destination host and the delivery all match this entry exactly.</summary>
    public bool Matches(string executableFileName, IReadOnlyList<string> args, string host, string delivery)
    {
        if (!string.Equals(executableFileName, Executable, StringComparison.OrdinalIgnoreCase)
            || !Hosts.Contains(host, StringComparer.OrdinalIgnoreCase)
            || !string.Equals(delivery, Delivery, StringComparison.OrdinalIgnoreCase)
            || args.Count != Args.Count)
        {
            return false;
        }

        for (var i = 0; i < Args.Count; i++)
        {
            var ok = Args[i] == Slot ? IsOrdinarySlotValue(args[i]) : string.Equals(Args[i], args[i], StringComparison.Ordinal);
            if (!ok)
                return false;
        }

        return true;
    }

    internal static bool IsOrdinarySlotValue(string value) =>
        value.Length is > 0 and <= MaxSlotLength
        && value[0] is not ('-' or '/')
        && value.All(c => !char.IsWhiteSpace(c) && !char.IsControl(c) && "*?\"|&;<>`^%".IndexOf(c) < 0);

    private static void Field(BinaryWriter writer, string text) => Fingerprint.WriteField(writer, Encoding.UTF8.GetBytes(text));
}

public sealed record SecretManifest(IReadOnlyList<SecretUseEntry> Entries);

/// <summary>The manifest, or why it was refused. One bad entry refuses the whole manifest.</summary>
public sealed record SecretManifestResult(SecretManifest? Manifest, IReadOnlyList<string> Errors);

/// <summary>
/// Reads the repo's secret manifest. It is deliberately stricter than the script allowlist: no <c>*</c> globs, no interpreters or build
/// tools as the executable (they run repo code the AI wrote), no secret in an argument (command lines are readable by same-user processes),
/// exact hosts, and an explicit executable pin. The host pin only holds for tools known to honour it; redirects, proxy variables and config
/// files can bypass it for arbitrary executables.
/// </summary>
public static partial class SecretManifestParser
{
    private static readonly HashSet<string> Interpreters = new(StringComparer.OrdinalIgnoreCase)
    {
        "pwsh", "powershell", "powershell_ise", "cmd", "dotnet", "node", "nodejs", "npm", "npx", "deno", "bun", "py", "pythonw", "msbuild",
        "wscript", "cscript", "mshta", "bash", "sh", "wsl", "ruby", "perl", "php", "java", "javaw", "cargo", "go", "rundll32", "regsvr32",
    };

    private static readonly HashSet<string> ForbiddenEnvironment = new(StringComparer.OrdinalIgnoreCase)
    {
        "PATH", "PATHEXT", "COMSPEC", "SYSTEMROOT", "WINDIR", "TEMP", "TMP", "PSMODULEPATH", "NODE_OPTIONS", "DOTNET_STARTUP_HOOKS",
        "LD_PRELOAD", "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "PROGRAMDATA", "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY",
    };

    [GeneratedRegex("^[a-z0-9]([a-z0-9.-]*[a-z0-9])?$")]
    private static partial Regex HostName();

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,63}$")]
    private static partial Regex EnvironmentName();

    /// <summary>True for an interpreter or build tool, by file name with or without its extension.</summary>
    public static bool IsInterpreter(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        return Interpreters.Contains(name)
            || name.StartsWith("python", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("pwsh", StringComparison.OrdinalIgnoreCase);
    }

    public static SecretManifestResult Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return new SecretManifestResult(null, ["The manifest is not valid JSON."]);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("secrets", out var secrets)
                || secrets.ValueKind != JsonValueKind.Array)
            {
                return new SecretManifestResult(null, ["The manifest needs a \"secrets\" array."]);
            }

            var errors = new List<string>();
            var entries = new List<SecretUseEntry>();
            var index = 0;
            foreach (var element in secrets.EnumerateArray())
            {
                index++;
                var entry = ParseEntry(element, e => errors.Add($"entry {index}: {e}"));
                if (entry is not null)
                    entries.Add(entry);
            }

            return errors.Count > 0 ? new SecretManifestResult(null, errors) : new SecretManifestResult(new SecretManifest(entries), []);
        }
    }

    private static SecretUseEntry? ParseEntry(JsonElement element, Action<string> error)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            error("not an object.");
            return null;
        }

        var failed = false;
        void Fail(string message)
        {
            failed = true;
            error(message);
        }

        var secret = Text(element, "secret");
        if (secret is null || !SecretVault.IsValidName(secret))
            Fail("\"secret\" is missing or not a valid secret name.");

        var executable = Text(element, "executable") ?? string.Empty;
        CheckExecutable(executable, Fail);

        PinKind pin = default;
        switch (Text(element, "pin"))
        {
            case "hash":
                pin = PinKind.Hash;
                break;
            case "signer":
                pin = PinKind.Signer;
                break;
            default:
                Fail("\"pin\" must be \"hash\" or \"signer\".");
                break;
        }

        var args = new List<string>();
        if (element.TryGetProperty("args", out var argElement))
        {
            if (argElement.ValueKind != JsonValueKind.Array)
            {
                Fail("\"args\" must be an array of strings.");
            }
            else
            {
                foreach (var arg in argElement.EnumerateArray())
                {
                    if (arg.ValueKind != JsonValueKind.String)
                        Fail("every argument must be a string.");
                    else if (!CheckArgument(arg.GetString()!, Fail))
                        continue;
                    else
                        args.Add(arg.GetString()!);
                }
            }
        }

        var hosts = new List<string>();
        if (element.TryGetProperty("hosts", out var hostElement) && hostElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var host in hostElement.EnumerateArray())
            {
                var name = host.ValueKind == JsonValueKind.String ? host.GetString()!.ToLowerInvariant() : string.Empty;
                if (!HostName().IsMatch(name))
                    Fail($"host '{name}' is not an exact host name (no scheme, path, port or wildcard).");
                else
                    hosts.Add(name);
            }
        }

        if (hosts.Count == 0)
            Fail("at least one host is required.");

        var delivery = Text(element, "delivery") ?? "stdin";
        if (!CheckDelivery(delivery))
            Fail("\"delivery\" must be \"stdin\" or \"env:NAME\" with an ordinary variable name.");

        return failed ? null : new SecretUseEntry(secret!, executable, pin, args, hosts, delivery);
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static void CheckExecutable(string executable, Action<string> fail)
    {
        if (executable.Length == 0)
        {
            fail("\"executable\" is missing.");
        }
        else if (executable.IndexOfAny(['\\', '/', ':', '*', '?']) >= 0)
        {
            fail("\"executable\" must be a bare file name, not a path or a pattern.");
        }
        else if (IsInterpreter(executable))
        {
            fail($"'{executable}' is an interpreter or build tool; it runs code from the repo and cannot be an allowed executable.");
        }
        else if (!executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            fail("\"executable\" must be an .exe file.");
        }
    }

    private static bool CheckArgument(string arg, Action<string> fail)
    {
        if (arg.Contains("{{secret", StringComparison.OrdinalIgnoreCase))
        {
            fail("a secret never goes in an argument; use \"delivery\".");
            return false;
        }

        if (arg.Contains('*') || arg.Contains('?'))
        {
            fail($"argument '{arg}' contains a glob; arguments are exact or the {SecretUseEntry.Slot} slot.");
            return false;
        }

        if (arg.Contains("{{", StringComparison.Ordinal) && arg != SecretUseEntry.Slot)
        {
            fail($"argument '{arg}' holds a placeholder; the only placeholder is {SecretUseEntry.Slot}, as a whole argument.");
            return false;
        }

        return true;
    }

    /// <summary>True for <c>stdin</c> or <c>env:NAME</c> with an ordinary variable name (not PATH, COMSPEC, a proxy variable and the like).</summary>
    internal static bool IsValidDelivery(string delivery) => CheckDelivery(delivery);

    private static bool CheckDelivery(string delivery)
    {
        if (delivery == "stdin")
            return true;

        return delivery.StartsWith("env:", StringComparison.Ordinal)
            && EnvironmentName().IsMatch(delivery[4..])
            && !ForbiddenEnvironment.Contains(delivery[4..]);
    }
}
