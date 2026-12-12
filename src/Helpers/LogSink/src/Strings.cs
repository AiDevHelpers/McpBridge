using System.Globalization;
using System.Resources;

namespace AiDevHelpers.Helpers.LogSink;

/// <summary>User-facing text, read from Resources/Strings.resx so it can be localized.</summary>
internal static class Strings
{
    private static readonly ResourceManager Manager = new("AiDevHelpers.Helpers.LogSink.Resources.Strings", typeof(Strings).Assembly);

    public static string Get(string name) => Manager.GetString(name, CultureInfo.CurrentUICulture) ?? name;
}
