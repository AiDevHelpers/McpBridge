using System.Security.Cryptography;
using System.Text;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>Where an index database lives: one file per solution folder, under the index directory.</summary>
public static class IndexLocator
{
    private const int HashLength = 12;

    /// <summary>The default index directory: %ProgramData%\AiDevHelpers\index.</summary>
    public static string DefaultDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "index");

    /// <param name="solutionPath">Path of the .sln or .slnx file.</param>
    /// <param name="indexDirectory">The configured IndexDirectory, or null for the default.</param>
    public static string DatabasePath(string solutionPath, string? indexDirectory)
    {
        var folder = Path.GetDirectoryName(solutionPath) ?? solutionPath;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.TrimEnd('\\', '/').ToLowerInvariant())))[..HashLength].ToLowerInvariant();
        var label = Path.GetFileName(folder.TrimEnd('\\', '/'));
        var safe = new string(label.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return Path.Combine(string.IsNullOrWhiteSpace(indexDirectory) ? DefaultDirectory : indexDirectory, $"{safe}-{hash}.db");
    }
}
