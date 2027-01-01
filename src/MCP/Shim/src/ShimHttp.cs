namespace AiDevHelpers.MCP.Shim;

/// <summary>The shim's HTTP clients.</summary>
public static class ShimHttp
{
    /// <summary>The client for the MCP endpoint: no timeout, so a running call is not cut off; its limit is the tool's own (unit 3).</summary>
    public static HttpClient Create() => new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>The client for sign-in and refresh: keeps the default timeout, so a hung refresh cannot hold the auth lock forever.</summary>
    public static HttpClient ForAuthorization() => new();
}
