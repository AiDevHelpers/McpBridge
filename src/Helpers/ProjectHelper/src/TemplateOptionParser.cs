namespace AiDevHelpers.Helpers.ProjectHelper;

/// <summary>How a template option takes its value: a flag, one of a fixed set of choices, or free text.</summary>
public enum TemplateOptionKind
{
    Bool,
    Choice,
    Text,
}

/// <summary>One option from <c>dotnet new &lt;short&gt; --help</c>. <see cref="Alias"/> is the short form (for example <c>-int</c>), or null.</summary>
public sealed record TemplateOption(string Name, string? Alias, TemplateOptionKind Kind, IReadOnlyList<string> Choices, string? Default);

/// <summary>The parsed options. <see cref="Ok"/> is false when the options header is missing; <see cref="Error"/> says why.</summary>
public sealed record TemplateOptionsResult(bool Ok, IReadOnlyList<TemplateOption> Items, string? Error);

/// <summary>Parses the "Template options:" section that <c>dotnet new &lt;short&gt; --help</c> prints.</summary>
public static class TemplateOptionParser
{
    private const string Header = "Template options:";
    private const string OptionStart = "  -";

    public static TemplateOptionsResult Parse(string text)
    {
        var lines = text.Replace("\r", string.Empty).Split('\n');
        var start = Array.FindIndex(lines, l => l.Trim() == Header);
        if (start < 0)
        {
            return new TemplateOptionsResult(false, [], Strings.Get("TemplateOptionsHeaderMissing"));
        }

        var items = new List<TemplateOption>();
        var i = start + 1;
        while (i < lines.Length)
        {
            var line = lines[i];
            if (line.Length > 0 && !char.IsWhiteSpace(line[0]))
            {
                break;
            }

            if (!line.StartsWith(OptionStart, StringComparison.Ordinal))
            {
                i++;
                continue;
            }

            var block = new List<string> { line };
            i++;
            while (i < lines.Length && !lines[i].StartsWith(OptionStart, StringComparison.Ordinal)
                && (lines[i].Length == 0 || char.IsWhiteSpace(lines[i][0])))
            {
                block.Add(lines[i]);
                i++;
            }

            items.Add(ParseBlock(block));
        }

        return new TemplateOptionsResult(true, items, null);
    }

    private static TemplateOption ParseBlock(IReadOnlyList<string> block)
    {
        var head = block[0][2..];
        var cut = head.IndexOf("  ", StringComparison.Ordinal);
        var signature = (cut >= 0 ? head[..cut] : head).Trim();

        var angle = signature.IndexOf('<');
        var names = angle >= 0 ? signature[..angle] : signature;
        string? alias = null;
        string? name = null;
        foreach (var part in names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("--", StringComparison.Ordinal))
            {
                name = part[2..];
            }
            else
            {
                alias = part;
            }
        }

        var signatureChoices = new List<string>();
        if (angle >= 0)
        {
            var close = signature.IndexOf('>', angle);
            var inner = close > angle ? signature[(angle + 1)..close] : signature[(angle + 1)..];
            signatureChoices = inner.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        }

        string? type = null;
        string? defaultValue = null;
        foreach (var detail in block.Skip(1).Select(l => l.Trim()))
        {
            if (detail.StartsWith("Type:", StringComparison.Ordinal))
            {
                type = detail["Type:".Length..].Trim();
            }
            else if (detail.StartsWith("Default:", StringComparison.Ordinal))
            {
                defaultValue = detail["Default:".Length..].Trim();
            }
        }

        var kind = type switch
        {
            "choice" => TemplateOptionKind.Choice,
            "bool" => TemplateOptionKind.Bool,
            _ => angle >= 0 ? TemplateOptionKind.Text : TemplateOptionKind.Bool,
        };
        var choices = kind == TemplateOptionKind.Choice ? signatureChoices : [];
        return new TemplateOption(name ?? alias?.TrimStart('-') ?? string.Empty, alias, kind, choices, defaultValue);
    }
}
