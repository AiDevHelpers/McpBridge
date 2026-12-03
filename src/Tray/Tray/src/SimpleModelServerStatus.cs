namespace AiDevHelpers.Tray;

/// <summary>Where the installed SimpleModelServer stands against the minimum version.</summary>
public enum SimpleModelServerState
{
    /// <summary>Nothing reports a version: not installed, or not running.</summary>
    Missing,

    /// <summary>Running, but older than the minimum, or its version cannot be read.</summary>
    Outdated,

    /// <summary>Running at the minimum version or newer.</summary>
    Current,
}

/// <summary>Compares the version SimpleModelServer reports with the minimum this app needs.</summary>
public static class SimpleModelServerStatus
{
    /// <summary>The oldest SimpleModelServer this app accepts (the pinned release in scripts/simple-model-server.json).</summary>
    public const string MinimumVersion = "0.1.0";

    /// <summary>
    /// Null means nothing reports a version (Missing). A leading "v" and any pre-release suffix are ignored, so
    /// "v0.1.0" and "0.1.0-pre" count as 0.1.0. A version that cannot be read is Outdated.
    /// </summary>
    public static SimpleModelServerState Evaluate(string? reported, string minimum)
    {
        if (reported is null)
        {
            return SimpleModelServerState.Missing;
        }

        Version? actual = Parse(reported);
        Version? required = Parse(minimum);
        if (actual is null || required is null)
        {
            return SimpleModelServerState.Outdated;
        }

        return actual < required ? SimpleModelServerState.Outdated : SimpleModelServerState.Current;
    }

    private static Version? Parse(string text)
    {
        string core = text.Trim();
        if (core.StartsWith('v') || core.StartsWith('V'))
        {
            core = core[1..];
        }

        int cut = core.IndexOfAny(['-', '+']);
        if (cut >= 0)
        {
            core = core[..cut];
        }

        return Version.TryParse(core, out Version? version) ? version : null;
    }
}
