namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>
/// Reads a repo's secret manifest, <c>.aidevhelpers/secrets.json</c>. No file means no entries. The elevated broker reads it from a
/// folder the user can write, so a junction or link at the folder or the file is refused, the file is read once through one handle with a
/// size cap, and no error repeats the file's content.
/// </summary>
public static class SecretManifestLoader
{
    public const string RelativePath = ".aidevhelpers\\secrets.json";

    public const int MaxBytes = 64 * 1024;

    public static SecretManifestResult Load(string projectRoot)
    {
        var path = Path.Combine(Path.GetFullPath(projectRoot), RelativePath);
        try
        {
            if (IsLink(Path.GetDirectoryName(path)!) || IsLink(path))
                return Refused("The secrets manifest or its folder is a link, so it is not read.");

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var buffer = new byte[MaxBytes + 1];
            var length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            if (length > MaxBytes)
                return Refused("The secrets manifest is too large.");

            using var reader = new StreamReader(new MemoryStream(buffer, 0, length));
            return SecretManifestParser.Parse(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new SecretManifestResult(new SecretManifest([]), []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refused("The secrets manifest cannot be read.");
        }
    }

    private static bool IsLink(string path) =>
        (File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static SecretManifestResult Refused(string reason) => new(null, [reason]);
}
