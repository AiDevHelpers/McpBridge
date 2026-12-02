namespace AiDevHelpers.Helpers.CodeWorkHelper;

/// <summary>Seam between code_work planning and the local model server.</summary>
public interface ICodeWorkModel
{
    /// <summary>Name of the model this seam reports as in use.</summary>
    string EffectiveModel { get; }

    /// <summary>Runs one completion for a role. Returns null when no model is available.</summary>
    Task<string?> CallModelAsync(string role, string system, string prompt, CancellationToken ct);
}
