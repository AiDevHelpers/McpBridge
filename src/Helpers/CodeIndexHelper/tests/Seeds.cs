using Microsoft.Security.Utilities;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

/// <summary>Fake secrets planted in fixtures. None is a real credential; each must never reach the index or a response.</summary>
internal static class Seeds
{
    public const string Password = "Sup3rS3cretValue9";
    public const string ApiKey = "q9Zr7TkL2mXv8Bw4NcY6";
    public const string PemBody = "MIIEowIBAAKCAQEAxyz";
    public const string ConnectionPassword = "Zz9hunter2xx";
    public const string EntropyToken = "kJ8sL2mN9qR4tV7xZ1aC5eG0hY3bD6fW";

    /// <summary>The planted heuristic seeds.</summary>
    public static IReadOnlyList<string> Heuristic { get; } = [Password, ApiKey, PemBody, ConnectionPassword, EntropyToken];

    /// <summary>Well-formed keys that Microsoft's own patterns produce as true positives, safe to embed in a C# string.</summary>
    public static IReadOnlyList<string> Microsoft { get; } = WellKnownRegexPatterns.PreciselyClassifiedSecurityKeys
        .Take(15)
        .SelectMany(p => p.GenerateTruePositiveExamples().Take(1))
        .Where(e => e.Length >= 16 && e.All(c => !char.IsWhiteSpace(c) && c != '"' && c != '\\' && c != '{' && c != '}'))
        .Distinct()
        .ToList();

    public static IReadOnlyList<string> All { get; } = [.. Heuristic, .. Microsoft];
}
