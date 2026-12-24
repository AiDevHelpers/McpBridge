namespace AiDevHelpers.Common;

public static class HeldFile
{
    /// <summary>
    /// Moves <paramref name="temporary"/> over <paramref name="path"/>. A virus scanner or indexer can hold the target for a
    /// moment without sharing delete, so a refused move is tried again for about two seconds before the error is let out.
    /// </summary>
    public static void Replace(string temporary, string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temporary, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException && attempt < 40)
            {
                Thread.Sleep(50);
            }
        }
    }
}
