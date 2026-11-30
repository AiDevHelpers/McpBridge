using AiDevHelpers.Helpers.ModelServerHelper;

namespace AiDevHelpers.Helpers.CodeWorkHelper;

/// <summary>
///     Adapter from <see cref="ICodeWorkModel" /> to the model server router. The only code_work type that uses
///     <see cref="ModelServerClient" />. Roles are carried for a future router that picks a model per role; today
///     <see cref="ModelServerClient.PickModelAsync" /> has no role input, so every role gets the same model.
/// </summary>
public sealed class ModelServerCodeWorkModel(ModelServerClient client) : ICodeWorkModel
{
    public string EffectiveModel => "HelperModel";

    public async Task<string?> CallModelAsync(string role, string system, string prompt, CancellationToken ct)
    {
        string? model = await client.PickModelAsync(ct);
        if (model is null)
        {
            return null;
        }

        return await client.GenerateAsync(model, system, prompt, ct);
    }
}
