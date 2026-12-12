namespace AiDevHelpers.Helpers.ProjectHelper;

/// <summary>The arguments to pass to <c>dotnet new</c>, or the reasons the requested options were refused. Nothing runs when <see cref="Errors"/> is not empty.</summary>
public sealed record TemplateOptionsValidation(IReadOnlyList<string> Arguments, IReadOnlyList<string> Errors);

/// <summary>
/// Checks requested template options against the options a template declares. Names come only from the parsed list, choices and
/// booleans are canonicalised, and values that could read as another flag are refused. The add tool's own parameters are reserved.
/// </summary>
public static class TemplateOptions
{
    private static readonly string[] ReservedNames = ["framework", "name", "output", "language"];
    private static readonly string[] ReservedAliases = ["-f", "-n", "-o", "-lang"];

    public static TemplateOptionsValidation Validate(IReadOnlyList<TemplateOption> options, IReadOnlyDictionary<string, string> requested)
    {
        var arguments = new List<string>();
        var errors = new List<string>();
        foreach (var (name, raw) in requested.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var option = options.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase));
            if (option is null)
            {
                errors.Add(Strings.Format("TemplateOptionUnknown", name));
                continue;
            }

            if (ReservedNames.Contains(option.Name, StringComparer.OrdinalIgnoreCase)
                || (option.Alias is not null && ReservedAliases.Contains(option.Alias, StringComparer.OrdinalIgnoreCase)))
            {
                errors.Add(Strings.Format("TemplateOptionReserved", name));
                continue;
            }

            var value = raw.Trim();
            if (value.Length == 0 || value.StartsWith('-'))
            {
                errors.Add(Strings.Format("TemplateOptionUnsafe", name));
                continue;
            }

            switch (option.Kind)
            {
                case TemplateOptionKind.Bool when value.Equals("true", StringComparison.OrdinalIgnoreCase):
                case TemplateOptionKind.Bool when value.Equals("false", StringComparison.OrdinalIgnoreCase):
                    arguments.Add($"--{option.Name}");
                    arguments.Add(value.ToLowerInvariant());
                    break;
                case TemplateOptionKind.Bool:
                    errors.Add(Strings.Format("TemplateOptionBadBool", name));
                    break;
                case TemplateOptionKind.Choice:
                    var choice = option.Choices.FirstOrDefault(c => string.Equals(c, value, StringComparison.OrdinalIgnoreCase));
                    if (choice is null)
                    {
                        errors.Add(Strings.Format("TemplateOptionBadChoice", name, string.Join(", ", option.Choices)));
                    }
                    else
                    {
                        arguments.Add($"--{option.Name}");
                        arguments.Add(choice);
                    }

                    break;
                default:
                    arguments.Add($"--{option.Name}");
                    arguments.Add(value);
                    break;
            }
        }

        return new TemplateOptionsValidation(arguments, errors);
    }
}
