namespace AiDevHelpers.MCP.Core.Services;

/// <summary>Finds the solution file in a folder: a .sln, or else a .slnx (the newer Visual Studio format).</summary>
internal static class SolutionFinder
{
    /// <summary>The first .slnx in the folder, or else the first .sln; null when there is neither.</summary>
    public static string? Find(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*.slnx", SearchOption.TopDirectoryOnly).FirstOrDefault()
                ?? Directory.EnumerateFiles(folder, "*.sln", SearchOption.TopDirectoryOnly).FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The .sln that <see cref="Find"/> passed over because the folder also has a .slnx; null when there is none.</summary>
    public static string? IgnoredSln(string folder)
    {
        try
        {
            var slnx = Directory.EnumerateFiles(folder, "*.slnx", SearchOption.TopDirectoryOnly).FirstOrDefault();
            return slnx is null ? null : Directory.EnumerateFiles(folder, "*.sln", SearchOption.TopDirectoryOnly).FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
