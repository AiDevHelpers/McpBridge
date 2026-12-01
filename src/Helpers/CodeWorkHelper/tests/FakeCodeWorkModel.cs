namespace AiDevHelpers.Helpers.CodeWorkHelper.Tests;

/// <summary>Records each call and returns queued replies. A null reply returns null; a Throw reply throws.</summary>
internal sealed class FakeCodeWorkModel : ICodeWorkModel
{
    private readonly Queue<string?> _replies = new();

    public FakeCodeWorkModel(params string?[] replies)
    {
        foreach (string? r in replies)
        {
            _replies.Enqueue(r);
        }
    }

    public FakeCodeWorkModel(Exception toThrow)
    {
        ThrowException = toThrow;
    }

    public Exception? ThrowException { get; }

    public string EffectiveModel => "HelperModel";

    public List<(string Role, string System, string Prompt)> Calls { get; } = [];

    public Task<string?> CallModelAsync(string role, string system, string prompt, CancellationToken ct)
    {
        Calls.Add((role, system, prompt));
        if (ThrowException is not null)
        {
            throw ThrowException;
        }

        return Task.FromResult(_replies.Count > 0 ? _replies.Dequeue() : null);
    }
}
