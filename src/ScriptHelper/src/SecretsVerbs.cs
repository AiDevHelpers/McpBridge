namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>The elevated helper's secret changes. Arguments hold names only; values come in the payload.</summary>
public static class SecretsVerbs
{
    /// <summary>One line naming what a request will do, shown in the elevated window before anything runs.</summary>
    public static string Describe(IReadOnlyList<string> args) => "secrets " + string.Join(' ', args.Select(SecretPromptText.Clean));

    public static SecretsReply Run(SecretsAdmin admin, IReadOnlyList<string> args, SecretsPayload payload)
    {
        try
        {
            switch (args)
            {
                case ["put", var name] when payload.Value is { Length: > 0 } value:
                    admin.Put(name, value, payload.Passphrase);
                    return new SecretsReply(true, $"stored {name}");
                case ["remove", var name]:
                    return admin.Remove(name) ? new SecretsReply(true, $"removed {name}") : new SecretsReply(false, $"no secret named {name}");
                case ["approve", var project, var hash, var executable]:
                    return Reply(admin.Approve(project, hash, executable));
                case ["revoke", var project, var hash]:
                    return Reply(admin.Revoke(project, hash));
                case ["export"] when payload.Passphrase is { } passphrase:
                    return new SecretsReply(true, "exported", Convert.ToBase64String(admin.Export(passphrase)));
                case ["restore"] when payload is { Passphrase: { } passphrase, Blob: { } blob }:
                    return new SecretsReply(true, $"restored {admin.Restore(Convert.FromBase64String(blob), passphrase)} secrets");
                case ["refresh"]:
                    admin.WriteIndex();
                    return new SecretsReply(true, "refreshed");
                default:
                    return new SecretsReply(false, "not a secrets request");
            }
        }
        catch (VaultException ex)
        {
            return new SecretsReply(false, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            return new SecretsReply(false, "the vault could not be changed: " + ex.GetType().Name);
        }
    }

    private static SecretsReply Reply(Decision decision) => new(decision.Allowed, decision.Reason);
}
