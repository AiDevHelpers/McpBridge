using System.Collections.ObjectModel;
using AiDevHelpers.ScriptHelper.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AiDevHelpers.Tray;

/// <summary>One secret change through the elevated helper.</summary>
public interface ISecretsHelper
{
    Task<SecretsReply> RunAsync(string[] args, SecretsPayload payload, CancellationToken ct);
}

public sealed record SecretRow(string Name, string Protection);

public sealed record SecretUseRow(string ProjectId, string Project, string Secret, string Executable, string Arguments, string Hosts, string Delivery, string Status, string EntryHash);

/// <summary>
/// The Secrets tab. It shows the names-only index and sends changes to the elevated helper. A value or passphrase passes through a
/// method call and is never kept in a property.
/// </summary>
public sealed class SecretsViewModel : ObservableObject
{
    private readonly ISecretsHelper _helper;
    private readonly Func<SecretsIndex?> _read;
    private string _message = string.Empty;
    private string _modeText = string.Empty;

    public SecretsViewModel(ISecretsHelper helper, Func<SecretsIndex?> read)
    {
        _helper = helper;
        _read = read;
        Reload();
    }

    public ObservableCollection<SecretRow> Secrets { get; } = [];

    public ObservableCollection<SecretUseRow> Uses { get; } = [];

    public ObservableCollection<string> Audit { get; } = [];

    public string Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public string ModeText
    {
        get => _modeText;
        private set => SetProperty(ref _modeText, value);
    }

    /// <summary>Reads the index again. Everything from a repo or the audit log is cleaned before it is shown.</summary>
    public void Reload()
    {
        var index = _read();
        Secrets.Clear();
        Uses.Clear();
        Audit.Clear();
        if (index is null)
        {
            ModeText = Strings.Get("SecretsNoIndex");
            return;
        }

        ModeText = Strings.Get(index.Mode == ProtectionMode.Tpm ? "SecretsModeTpm" : "SecretsModeAcl");
        foreach (var secret in index.Secrets)
        {
            Secrets.Add(new SecretRow(Clean(secret.Name), Strings.Get(secret.Passphrase ? "SecretsSealed" : "SecretsMachine")));
        }

        foreach (var use in index.Uses)
        {
            Uses.Add(new SecretUseRow(
                use.ProjectId, Clean(use.ProjectRoot), Clean(use.Secret), Clean(use.Executable), Clean(string.Join(' ', use.Args)),
                Clean(string.Join(", ", use.Hosts)), Clean(use.Delivery), Strings.Get(use.Approved ? "SecretsApproved" : "SecretsNotApproved"), use.EntryHash));
        }

        foreach (var line in index.Audit.Concat(index.Problems))
        {
            Audit.Add(Clean(line));
        }
    }

    public Task<bool> PutAsync(string name, string value, string? passphrase) =>
        !SecretVault.IsValidName(name) || value.Length == 0
            ? Invalid("SecretsNeedNameAndValue")
            : RunAsync(["put", name], new SecretsPayload(value, string.IsNullOrEmpty(passphrase) ? null : passphrase));

    public Task<bool> RemoveAsync(string name) => RunAsync(["remove", name], new SecretsPayload());

    public Task<bool> ApproveAsync(SecretUseRow use, string executablePath) => RunAsync(["approve", use.ProjectId, use.EntryHash, executablePath], new SecretsPayload());

    public Task<bool> RevokeAsync(SecretUseRow use) => RunAsync(["revoke", use.ProjectId, use.EntryHash], new SecretsPayload());

    public Task<bool> RefreshAsync() => RunAsync(["refresh"], new SecretsPayload());

    /// <summary>The export file's bytes, or null when the helper refused.</summary>
    public async Task<byte[]?> ExportAsync(string passphrase)
    {
        var reply = await SendAsync(["export"], new SecretsPayload(Passphrase: passphrase));
        return reply is { Ok: true, Blob: { } blob } ? Convert.FromBase64String(blob) : null;
    }

    public Task<bool> RestoreAsync(byte[] blob, string passphrase) => RunAsync(["restore"], new SecretsPayload(Passphrase: passphrase, Blob: Convert.ToBase64String(blob)));

    /// <summary>Moves a .NET user secret into the vault; the plaintext entry is deleted only after the vault has it.</summary>
    public async Task<bool> MigrateAsync(string userSecretsFile, string key, string name)
    {
        var source = new UserSecretsSource(userSecretsFile);
        if (!SecretVault.IsValidName(name) || source.TryGet(key) is not { Length: > 0 } value)
        {
            return await Invalid("SecretsNotFound");
        }

        if (!await RunAsync(["put", name], new SecretsPayload(value)))
        {
            return false;
        }

        if (!source.Remove(key))
        {
            Message = Strings.Get("SecretsPlaintextLeft");
        }

        return true;
    }

    private static string Clean(string text) => SecretPromptText.Clean(text);

    private Task<bool> Invalid(string messageKey)
    {
        Message = Strings.Get(messageKey);
        return Task.FromResult(false);
    }

    private async Task<bool> RunAsync(string[] args, SecretsPayload payload) => (await SendAsync(args, payload)).Ok;

    private async Task<SecretsReply> SendAsync(string[] args, SecretsPayload payload)
    {
        var reply = await _helper.RunAsync(args, payload, CancellationToken.None);
        Reload();
        Message = Clean(reply.Message);
        return reply;
    }
}
