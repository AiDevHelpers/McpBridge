using AiDevHelpers.Helpers.ModelServerHelper;

namespace AiDevHelpers.MCP.Core.SimpleModelInterceptor;

/// <summary>One completion call to the draft model. The real implementation is <see cref="ModelServerDraftModel" />.</summary>
public interface IDraftModel
{
    Task<string> CompleteAsync(string prompt, CancellationToken ct);
}

/// <summary>
/// Calls the configured model server (ModelServerAddress, POST /api/generate) with the draft model name. A failed reply
/// throws, so the interceptor's catch blocks treat it as an uncertain or failed draft.
/// </summary>
public sealed class ModelServerDraftModel(ModelServerGenerator generator) : IDraftModel
{
    /// <summary>The model name the interceptor asks the model server for. AiDevHelpers used the same name on Ollama.</summary>
    public const string ModelName = "HelperModel";

    public const int TimeoutSeconds = 120;

    public async Task<string> CompleteAsync(string prompt, CancellationToken ct)
    {
        ModelReply reply = await generator.GenerateAsync(ModelName, prompt, null, TimeoutSeconds, ct);
        if (!reply.Ok || string.IsNullOrWhiteSpace(reply.Text))
        {
            throw new InvalidOperationException(reply.Error ?? Strings.Get("DraftModelNoText"));
        }

        return reply.Text;
    }
}
