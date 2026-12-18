using System.Collections.ObjectModel;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.Tray.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AiDevHelpers.Tray;

/// <summary>One category's row on the Policy tab.</summary>
public sealed class PolicyRow(string category, int toolCount, bool isFixed) : ObservableObject
{
    public static readonly IReadOnlyList<string> ModeChoices = ["allow", "request", "deny"];

    private string _mode = "allow";
    private string _applied = "allow";

    public string Category { get; } = category;

    public int ToolCount { get; } = toolCount;

    /// <summary>True for <c>server-control</c>: it is always allow and the picker is off.</summary>
    public bool IsFixed { get; } = isFixed;

    /// <summary>The mode picked in the tab. It differs from <see cref="Applied"/> until Apply succeeds.</summary>
    public string Mode
    {
        get => _mode;
        set
        {
            if (SetProperty(ref _mode, value))
            {
                OnPropertyChanged(nameof(IsChanged));
            }
        }
    }

    /// <summary>The mode the server reports it is using.</summary>
    public string Applied
    {
        get => _applied;
        set
        {
            if (SetProperty(ref _applied, value))
            {
                OnPropertyChanged(nameof(IsChanged));
            }
        }
    }

    /// <summary>False for the fixed row, so its picker is off.</summary>
    public bool CanEdit => !IsFixed;

    public bool IsChanged => !IsFixed && !string.Equals(_mode, _applied, StringComparison.Ordinal);
}

/// <summary>Reads the policy block of a <c>/healthz</c> body. Pure, so it is tested without a server.</summary>
public static class PolicyHealth
{
    public static PolicyStatus? Parse(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("policy", out var policy) || policy.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var modes = new Dictionary<string, string>(StringComparer.Ordinal);
            if (policy.TryGetProperty("modes", out var list) && list.ValueKind == JsonValueKind.Object)
            {
                foreach (var entry in list.EnumerateObject())
                {
                    if (entry.Value.ValueKind == JsonValueKind.String && entry.Value.GetString() is { } mode)
                    {
                        modes[entry.Name] = mode;
                    }
                }
            }

            var problem = policy.TryGetProperty("problem", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;
            var strict = policy.TryGetProperty("strict", out var flag) && flag.ValueKind == JsonValueKind.True;
            return new PolicyStatus(modes, problem, strict);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>What the service said about a policy write: Ok, or the reason it refused.</summary>
public sealed record PolicyApplyResult(bool Ok, string Message);

/// <summary>
/// The tray's side of the policy write: sends "setpolicy" over the tray pipe to the Host, which checks the caller and writes the file.
/// No elevation prompt. No answer, or a broken one, is a refusal.
/// </summary>
/// <summary>Saves the machine-wide Visual Studio edition through the Host pipe (setedition). The Host does the write.</summary>
public static class GlobalEditionClient
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    public static async Task<GlobalEditionReply> SetAsync(string edition, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", TrayMessage.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(limit.Token);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
            await writer.WriteLineAsync(TrayEditionWire.Format(edition));
            var reply = await reader.ReadLineAsync(limit.Token);
            return reply is null ? new GlobalEditionReply(false, "The service did not answer.") : GlobalEditionReply.Parse(reply);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return new GlobalEditionReply(false, "The service did not answer.");
        }
    }
}

public static class TrayPolicyClient
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    public static async Task<PolicyApplyResult> SetAsync(string changes, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", TrayMessage.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(limit.Token);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
            await writer.WriteLineAsync(TrayPolicyWire.Format(changes));
            var reply = await reader.ReadLineAsync(limit.Token);
            if (reply is null)
            {
                return new PolicyApplyResult(false, "The service did not answer.");
            }

            return reply == "ok" ? new PolicyApplyResult(true, string.Empty) : new PolicyApplyResult(false, reply.StartsWith("refused ", StringComparison.Ordinal) ? reply["refused ".Length..] : reply);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return new PolicyApplyResult(false, "The service did not answer.");
        }
    }
}

/// <summary>
/// The Policy tab: one row per tool category with a mode (allow, request, deny). Apply sends the changed rows to the service (the
/// Host writes the file). What the server is using comes back on <c>/healthz</c> (<see cref="ShowServer"/>), so the tab shows
/// whether an Apply took effect.
/// </summary>
public sealed class PolicyViewModel : ObservableObject
{
    private readonly Func<string, CancellationToken, Task<PolicyApplyResult>> _apply;
    private string? _message;
    private string? _serverText;
    private bool _busy;

    public PolicyViewModel(Func<string, CancellationToken, Task<PolicyApplyResult>> apply)
    {
        _apply = apply;
        foreach (var category in ToolCatalog.Categories)
        {
            var row = new PolicyRow(category, ToolCatalog.CountIn(category), category == ToolCatalog.NotDeniable);
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PolicyRow.IsChanged))
                {
                    OnPropertyChanged(nameof(PendingCount));
                }
            };
            Rows.Add(row);
        }
    }

    public ObservableCollection<PolicyRow> Rows { get; } = [];

    public int PendingCount => Rows.Count(row => row.IsChanged);

    /// <summary>The result of the last Apply, or a note on what is pending. Null when there is nothing to say.</summary>
    public string? Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    /// <summary>What the server reports: that it is using the settings, a problem it found, or that it cannot be reached.</summary>
    public string? ServerText
    {
        get => _serverText;
        private set => SetProperty(ref _serverText, value);
    }

    public bool Busy
    {
        get => _busy;
        private set => SetProperty(ref _busy, value);
    }

    /// <summary>Shows what the server reported. A null status means it could not be reached. A row the person has edited keeps its pick.</summary>
    public void ShowServer(PolicyStatus? status)
    {
        if (status is null)
        {
            ServerText = Strings.Get("PolicyServerUnavailable");
            return;
        }

        foreach (var row in Rows)
        {
            var applied = status.Modes.GetValueOrDefault(row.Category, "allow");
            var wasPending = row.IsChanged;
            row.Applied = applied;
            if (!wasPending)
            {
                row.Mode = applied;
            }
        }

        ServerText = status.Problem is not null
            ? Strings.Format(status.Strict ? "PolicyServerStrict" : "PolicyServerProblem", status.Problem)
            : Strings.Get(PendingCount > 0 ? "PolicyServerPending" : "PolicyServerMatches");
    }

    /// <summary>Applies every changed row through the service. On success the rows count as applied; on failure they stay pending.</summary>
    public async Task ApplyAsync(CancellationToken ct)
    {
        var changed = Rows.Where(row => row.IsChanged).OrderBy(row => row.Category, StringComparer.Ordinal).ToList();
        if (changed.Count == 0)
        {
            Message = Strings.Get("PolicyNothingToApply");
            return;
        }

        Busy = true;
        try
        {
            var changes = string.Join(';', changed.Select(row => $"{row.Category}={row.Mode}"));
            var result = await _apply(changes, ct).ConfigureAwait(false);
            if (result.Ok)
            {
                foreach (var row in changed)
                {
                    row.Applied = row.Mode;
                }

                Message = Strings.Format("PolicyApplied", changed.Count);
            }
            else
            {
                Message = Strings.Format("PolicyApplyFailed", result.Message);
            }
        }
        finally
        {
            Busy = false;
        }
    }
}
