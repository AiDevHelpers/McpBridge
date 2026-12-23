namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>
/// Second opinion on an ambiguous secret candidate. True means a secret, false means not a secret, null means unknown.
/// Only the answer false can release a candidate; true, null and a thrown exception all keep it redacted.
/// </summary>
public interface ISecretTriage
{
    bool? IsSecret(string candidate, string? name);
}
