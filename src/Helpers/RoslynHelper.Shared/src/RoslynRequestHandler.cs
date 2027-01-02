using System.Diagnostics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AiDevHelpers.Helpers.RoslynHelper;

/// <summary>
/// Actions the Roslyn helper answers. <see cref="InvokeAsync"/> is the action dispatcher the pipe server calls;
/// <see cref="HandleLineAsync"/> is the same protocol over one raw request line, with the reply shape from the plan.
/// </summary>
public sealed class RoslynRequestHandler
{
    private readonly Func<string?> _solutionPath;
    private readonly string _framework;
    private readonly SolutionLoader _loader;
    private readonly ActionDispatcher _dispatcher = new();
    private Microsoft.CodeAnalysis.Solution? _solution;

    public RoslynRequestHandler(Func<string?> solutionPath, SolutionLoader? loader = null, string framework = "net10")
    {
        _framework = framework;
        _solutionPath = solutionPath ?? throw new ArgumentNullException(nameof(solutionPath));
        _loader = loader ?? new SolutionLoader();
        _dispatcher.Register("health", _ => Task.FromResult<object>(new
        {
            ok = true,
            pid = Process.GetCurrentProcess().Id,
            solutionPath = _solutionPath(),
            framework = _framework,
        }));
        _dispatcher.Register("loadSolution", LoadSolutionAsync);
        PlanActions.Register(_dispatcher, () => _solution, s => _solution = s);
        ListUnusedActions.Register(_dispatcher, () => _solution);
        RenameSymbolActions.Register(_dispatcher, () => _solution, s => _solution = s);
        FindSymbolActions.Register(_dispatcher, () => _solution);
    }

    /// <summary>Runs one action. Unknown actions throw, and the pipe server turns the message into an error reply.</summary>
    public Task<object> InvokeAsync(string action, JToken args) => _dispatcher.InvokeAsync(action, args);

    /// <summary>True when the helper answers this action. The parity test uses it to compare with the VS bridge's actions.</summary>
    public bool HandlesAction(string action) => _dispatcher.Has(action);

    /// <summary>Every action the helper answers, health and loadSolution included.</summary>
    public IReadOnlyList<string> HandledActions => _dispatcher.Names;

    private async Task<object> LoadSolutionAsync(JToken args)
    {
        var solutionPath = (string?)args["solutionPath"]
            ?? throw new InvalidOperationException(Strings.Get("LoadSolutionNeedsPath"));
        var loaded = await _loader.LoadAsync(solutionPath).ConfigureAwait(false);
        _solution = loaded.Solution;
        return new
        {
            ok = true,
            result = new { projects = loaded.Projects },
        };
    }

    /// <summary>Handles one request line and returns one reply line. A malformed line gets an error reply.</summary>
    public async Task<string> HandleLineAsync(string line)
    {
        try
        {
            var root = JObject.Parse(line);
            var action = (string?)root["action"] ?? string.Empty;
            // A missing args reads as an empty object, which the actions treat the same as no arguments.
            var args = root["args"]?.DeepClone() ?? new JObject();
            var result = await InvokeAsync(action, args).ConfigureAwait(false);
            return JsonConvert.SerializeObject(result);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or InvalidCastException)
        {
            return JsonConvert.SerializeObject(new { ok = false, error = ex.Message });
        }
    }
}
