// The streamable-HTTP MCP server (unit 1a of docs/plans/2026-11-26-tray-service.md). Loopback only. Host and Origin are checked.
// The tools are the same as the stdio server's. /mcp needs a bearer token (McpGate); the listener is bound to 127.0.0.1 only.
using System.Reflection;
using AiDevHelpers.Helpers.LogSink;
using AiDevHelpers.MCP.Core;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.MCP.Http;
using AiDevHelpers.AgentHelpers.Core.Services;

// The HTTP server starts only when it is asked to serve: the service passes --serve at logon. A program launched any other way
// (a stdio client, a double click) opens no listener and says what to run instead.
if (!ServeSwitch.IsRequested(args))
{
    Console.Error.WriteLine("AiDevHelpers.MCP.Http runs the HTTP server only with --serve (the service passes it at logon). For stdio, run AiDevHelpers.MCP.Shim.");
    return 2;
}

var builder = WebApplication.CreateBuilder(ServeSwitch.Without(args));
// The MCP server's own log: %ProgramData%\AiDevHelpers\logs\mcp-*.log, bounded retention (unit 9).
builder.Logging.AddLogFileSink(LogFolders.Default, "mcp");
// The shared settings file is the default; an explicit Http:Port (appsettings, environment, command line) still wins.
var port = builder.Configuration.GetValue("Http:Port", McpPortSettings.Read(McpPortSettings.DefaultPath));
var sessions = new SessionCounter();
var owners = new SessionOwners();
// Enforced bearer auth on /mcp is the default. Http:RequireAuth=false turns it off (localhost only; Host and Origin still apply).
var requireAuth = builder.Configuration.GetValue("Http:RequireAuth", true);
var pfxPath = builder.Configuration["Http:PfxPath"];
if (string.IsNullOrEmpty(pfxPath))
{
    builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
}
else
{
    // Sign-in needs https: Claude refuses an http authorization URL. The certificate and its password file come from config.
    var passFile = builder.Configuration["Http:PfxPassFile"] ?? throw new InvalidOperationException("Http:PfxPassFile is required with Http:PfxPath.");
    var password = File.ReadAllText(passFile).Trim();
    builder.WebHost.ConfigureKestrel(kestrel =>
        kestrel.Listen(System.Net.IPAddress.Loopback, port, listen => listen.UseHttps(pfxPath, password)));
}
builder.Configuration.AddIndexerSettings();
builder.Services.AddSingleton<AiDevHelpers.MCP.Core.Services.ITimerOwners>(owners);
builder.Services.AddSingleton(services => new AiDevHelpers.MCP.Core.Hooks.ClaudeCodeHookInstaller(
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude"),
    logger: services.GetService<ILogger<AiDevHelpers.MCP.Core.Hooks.ClaudeCodeHookInstaller>>()));
builder.Services.AddAiDevHelpersMcp(builder.Configuration).WithHttpTransport(options =>
{
    // Stateful sessions: the plan-then-confirm tokens and the log subscriptions are per session (see the plan's static-state audit).
    options.Stateless = false;
    // Each session gets the server instructions for its caller (AiDevHelpers.AgentHelpers), from the request headers.
    options.ConfigureSessionOptions = (httpContext, serverOptions, _) =>
    {
        var registry = httpContext.RequestServices.GetRequiredService<AgentAdapterRegistry>();
        var caller = AgentFormatting.CallerFrom(
            null,
            null,
            httpContext.Request.Headers["X-Model-Hint"].FirstOrDefault() ?? httpContext.Request.Headers["X-LLM-Model"].FirstOrDefault(),
            httpContext.Request.Headers.UserAgent.ToString());
        serverOptions.ServerInstructions = AgentFormatting.Instructions(AgentFormatting.FormatFor(registry, caller));
        return Task.CompletedTask;
    };
    // A session with no requests for this long is dropped; the client re-initializes. Configurable for tests (Http:IdleTimeoutMinutes).
#pragma warning disable MCP9006 // Idle-session cleanup is needed here; moving to SessionMode.Stateless changes session handling and is a separate change.
    options.IdleTimeout = TimeSpan.FromMinutes(builder.Configuration.GetValue("Http:IdleTimeoutMinutes", 30.0));
#pragma warning restore MCP9006
    // Counts the running sessions for /healthz; the session itself runs as before. RunSessionHandler is an SDK preview API (MCPEXP002).
#pragma warning disable MCPEXP002
    options.RunSessionHandler = async (httpContext, server, ct) =>
    {
        sessions.Enter();
        // The shim's owner key for this session, kept only when auth is on and the caller is on loopback (SessionOwners.Trusted).
        var ownerHeader = httpContext.Request.Headers["X-Timer-Owner"].FirstOrDefault();
        var trusted = server.SessionId is { } sessionId && SessionOwners.Trusted(ownerHeader, requireAuth, httpContext.Connection.RemoteIpAddress);
        if (trusted)
        {
            owners.Record(server.SessionId!, ownerHeader!);
        }

        try
        {
            await server.RunAsync(ct);
        }
        finally
        {
            sessions.Exit();
            if (server.SessionId is { } endedSession)
            {
                owners.Forget(endedSession);
                AiDevHelpers.MCP.Core.Services.ChatSessionEnd.Ended(endedSession);
            }
        }
    };
#pragma warning restore MCPEXP002
});

// Dangerous tools need the person's yes on the tray, over the per-user approval pipe. With no tray running there is no pipe, the
// connect fails, and the call is refused (fail closed).
builder.Services.AddSingleton<IApprovalChannel>(new ApprovalPipeChannel(ApprovalWire.PipeNameForCurrentUser()));
// Plugins. The server owns them for its whole life; a plugin that fails is skipped and reported.
using var pluginLog = LoggerFactory.Create(logging => logging.AddLogFileSink(LogFolders.Default, "mcp"));
using var plugins = PluginHosting.AddInstalledPlugins(builder.Services, builder.Configuration, pluginLog);
var app = builder.Build();

// Approved clients' tokens, DPAPI-protected for this Windows user. The gate refuses /mcp without a valid one (fail closed).
var tokenStore = new ClientTokenStore(
    Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? Path.GetTempPath(), "AiDevHelpers", "mcp-http", "clients.json"),
    new DpapiStoreProtector(),
    () => DateTimeOffset.UtcNow);

// The sign-in endpoints. Approval goes through the tray over the approval pipe; the registry and codes are in-process, the registry on disk.
var mcpFolder = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? Path.GetTempPath(), "AiDevHelpers", "mcp-http");
var clientRegistry = new ClientRegistry(Path.Combine(mcpFolder, "registered-clients.json"), new DpapiStoreProtector(), () => DateTime.UtcNow);
var oauth = new OAuthEndpoints(
    clientRegistry,
    new AuthCodeStore(() => DateTimeOffset.UtcNow),
    tokenStore,
    new ClientConnectApprover(new NamedPipeClientConnectChannel(ApprovalWire.PipeNameForCurrentUser()), () => DateTime.UtcNow));

// Every request is traced to endpoint.log after it is answered, so a failing sign-in or MCP call can be read back.
app.Use(async (context, next) =>
{
    await next();
    EndpointTrace.Write(mcpFolder, context);
});

// Host and Origin checks run first, then the bearer check on /mcp (McpGate runs them in that order).
app.Use(async (context, next) =>
{
    var origin = context.Request.Headers.Origin.ToString();
    var decision = McpGate.Check(new GateRequest(
        context.Request.Scheme,
        context.Request.Host.ToString(),
        context.Request.Path.Value ?? "/",
        origin.Length > 0 ? origin : null,
        context.Request.Headers.Authorization.ToString()), tokenStore, requireBearer: requireAuth);

    if (decision.Status is { } status)
    {
        context.Response.StatusCode = status;
        if (decision.WwwAuthenticate is { } challenge)
        {
            context.Response.Headers.WWWAuthenticate = challenge;
        }

        return;
    }

    if (decision.Grant is { } used)
    {
        clientRegistry.RecordUse(used.ClientId, DateTime.UtcNow);
    }

    await next();
});

app.MapGet("/healthz", (ToolPolicyStore policy) => Results.Json(new
{
    ok = true,
    policy = policy.Status(),
    pid = Environment.ProcessId,
    version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString(3),
    sessions = sessions.Count,
    plugins = plugins.Plugins,
}));
// Discovery and sign-in. These are open by design (McpGate exempts them); the Host and Origin checks above still run first.
app.MapGet("/.well-known/oauth-protected-resource", (HttpContext c) =>
    HttpAdapter.BaseUrl(c) is { } protectedBase ? Results.Json(AuthMetadata.ProtectedResource(protectedBase)) : Results.StatusCode(421));
app.MapGet("/.well-known/oauth-authorization-server", (HttpContext c) =>
    HttpAdapter.BaseUrl(c) is { } serverBase ? Results.Json(AuthMetadata.AuthorizationServer(serverBase)) : Results.StatusCode(421));
app.MapGet("/authorize", async (HttpContext c, CancellationToken ct) =>
{
    if (HttpAdapter.BaseUrl(c) is not { } authBase)
    {
        return Results.StatusCode(421);
    }

    var query = c.Request.Query.ToDictionary(q => q.Key, q => q.Value.ToString());
    return HttpAdapter.ToResult(c, await oauth.AuthorizeAsync(query, authBase, ct));
});
app.MapPost("/token", async (HttpContext c, CancellationToken ct) =>
{
    var body = await OAuthEndpoints.ReadLimitedAsync(c.Request.Body, OAuthEndpoints.MaxBodyBytes, ct);
    return body is null ? HttpAdapter.TooLarge() : HttpAdapter.ToResult(c, oauth.Token(c.Request.ContentType, body));
});
app.MapPost("/register", async (HttpContext c, CancellationToken ct) =>
{
    var body = await OAuthEndpoints.ReadLimitedAsync(c.Request.Body, OAuthEndpoints.MaxBodyBytes, ct);
    if (body is null)
    {
        return HttpAdapter.TooLarge();
    }

    var result = await oauth.RegisterAsync(c.Request.ContentType, body);
    if (result.Status >= 400)
    {
        EndpointTrace.WriteRegistrationRejected(mcpFolder, result.Status, body);
    }

    return HttpAdapter.ToResult(c, result);
});
// The chat behind each request, as its shim names it; it flows with the request into the tool call.
app.Use(async (context, next) =>
{
    AiDevHelpers.MCP.Core.Services.ChatRequest.Current = AiDevHelpers.MCP.Core.Services.ChatRequest.FromHeaders(
        context.Request.Headers[AiDevHelpers.MCP.Core.Services.ChatRequest.SessionHeader].FirstOrDefault(),
        context.Request.Headers[AiDevHelpers.MCP.Core.Services.ChatRequest.FolderHeader].FirstOrDefault());
    AiDevHelpers.MCP.Core.Services.ChatRequest.CurrentFolder = AiDevHelpers.MCP.Core.Services.ChatRequest.FolderFromHeader(
        context.Request.Headers[AiDevHelpers.MCP.Core.Services.ChatRequest.FolderHeader].FirstOrDefault());
    await next(context);
});
app.MapMcp("/mcp");
try
{
    // The tray's client list and revoke. Fire-and-forget: if the pipe cannot be served, the tray shows the list as unavailable.
    _ = new ClientAdmin(clientRegistry, tokenStore).RunAsync(ClientAdminWire.PipeNameForCurrentUser(), app.Lifetime.ApplicationStopping);
    _ = new PluginActionPipe(plugins.Actions, app.Services.GetService<IApprovalChannel>(), PluginActionPipe.IsInstalledTray)
        .RunAsync(PluginActionWire.PipeNameForCurrentUser(), app.Lifetime.ApplicationStopping);
    await app.RunAsync();
}
catch (IOException ex)
{
    // The listener could not bind (usually the port is taken). No /healthz can answer, so the cause goes to a file the tray reads.
    var folder = Path.Combine(Environment.GetEnvironmentVariable("ProgramData") ?? @"C:\ProgramData", "AiDevHelpers", "mcp-http");
    Directory.CreateDirectory(folder);
    File.WriteAllText(Path.Combine(folder, "status.json"), PortConflictReport.Json(port, ex.Message));
    throw;
}

return 0;

/// <summary>The status file written when the listener cannot bind. Pure, so the tests check its shape without a server.</summary>
public static class PortConflictReport
{
    public static string Json(int port, string cause) => System.Text.Json.JsonSerializer.Serialize(new
    {
        ok = false,
        state = "portConflict",
        port,
        cause,
        atUtc = DateTime.UtcNow,
    });
}

/// <summary>The --serve switch that makes this program run as the HTTP server. Pure, so the tests run it without a server.</summary>
public static class ServeSwitch
{
    public const string Name = "--serve";

    public static bool IsRequested(string[] args) => args.Contains(Name, StringComparer.Ordinal);

    /// <summary>The arguments without the switch, so configuration does not read it as the start of a key and value pair.</summary>
    public static string[] Without(string[] args) => args.Where(a => !string.Equals(a, Name, StringComparison.Ordinal)).ToArray();
}

/// <summary>Maps the endpoint results to HTTP: the status, the JSON body, the redirect and the no-store headers on token answers.</summary>
public static class HttpAdapter
{
    /// <summary>The origin the client used (scheme and Host header), or null when it is not an allowed loopback origin.</summary>
    public static string? BaseUrl(HttpContext context) =>
        AuthMetadata.TryBuildBaseUrl(context.Request.Scheme, context.Request.Host.ToString(), out var baseUrl) ? baseUrl : null;

    public static IResult ToResult(HttpContext context, EndpointResult result)
    {
        if (result.NoStore)
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.Pragma = "no-cache";
        }

        return result.Location is { } location
            ? Results.Redirect(location)
            : Results.Content(result.Body ?? "", "application/json", statusCode: result.Status);
    }

    public static IResult TooLarge() =>
        Results.Content("{\"error\":\"payload_too_large\"}", "application/json", statusCode: 413);
}

/// <summary>The request checks. Pure, so the tests run them without a server.</summary>
public static class HttpGuard
{
    /// <summary>Only the loopback names; a request for any other Host name is refused (DNS rebinding).</summary>
    public static bool HostAllowed(string host) => host is "127.0.0.1" or "localhost" or "[::1]" or "::1";

    /// <summary>No browser origin is allowed except the loopback ones, so a web page cannot call the server.</summary>
    public static bool OriginAllowed(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri) && HostAllowed(uri.Host);
}
