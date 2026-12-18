namespace AiDevHelpers.MCP.Core.Services;

/// <summary>Finds the solution file in a folder: a .sln, or else a .slnx (the newer Visual Studio format).</summary>
internal static class SolutionFinder
{
    /// <summary>The first .sln in the folder, or else the first .slnx; null when there is neither.</summary>
    public static string? Find(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*.sln", SearchOption.TopDirectoryOnly).FirstOrDefault()
                ?? Directory.EnumerateFiles(folder, "*.slnx", SearchOption.TopDirectoryOnly).FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
