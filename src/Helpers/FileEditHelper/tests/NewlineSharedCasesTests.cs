using System.Text.Json;
using AiDevHelpers.Helpers.FileEditHelper;
using Xunit;

namespace AiDevHelpers.Helpers.FileEditHelper.Tests;

/// <summary>
/// Runs the shared newline cases (external/IdeHelpers/conformance/newline-cases.json) through the Core engine. The same file is loaded
/// by the VS Code bridge and the VS bridge. A missing file or a file with no cases fails here.
/// </summary>
public sealed class NewlineSharedCasesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nl-shared-" + Guid.NewGuid().ToString("N"));

    public NewlineSharedCasesTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private static string SharedCasesPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            foreach (var candidate in new[]
            {
                Path.Combine(dir.FullName, "external", "IdeHelpers", "conformance", "newline-cases.json"),
                Path.Combine(dir.FullName, "conformance", "newline-cases.json"),
            })
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        throw new FileNotFoundException("newline-cases.json was not found; the shared cases are required.");
    }

    public static IEnumerable<object[]> Names()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(SharedCasesPath()));
        var cases = doc.RootElement.GetProperty("cases").EnumerateArray().ToList();
        Assert.NotEmpty(cases);
        foreach (var c in cases)
        {
            yield return new object[] { c.GetProperty("name").GetString()! };
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task Shared_case(string name)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(SharedCasesPath()));
        var c = doc.RootElement.GetProperty("cases").EnumerateArray().First(x => x.GetProperty("name").GetString() == name);
        var input = FromHex(c.GetProperty("inputHex").GetString()!);
        var file = Path.Combine(_root, "case.txt");
        File.WriteAllBytes(file, input);

        var ops = c.GetProperty("edits").EnumerateArray()
            .Select(e => (EditOperation)new ReplaceOperation(
                "case.txt",
                e.GetProperty("oldText").GetString()!,
                e.GetProperty("newText").GetString()!,
                e.TryGetProperty("occurrence", out var occ) ? occ.GetInt32() : 0))
            .ToList();
        var op = ops.Count == 1 ? ops[0] : new EditBatchOperation("case.txt", ops);
        var expect = c.GetProperty("expect");

        var result = await new FileEditEngine().ApplyAsync(op, _root);

        if (expect.TryGetProperty("refused", out var refused) && refused.GetBoolean())
        {
            Assert.False(result.Ok, name);
            Assert.Equal(input, File.ReadAllBytes(file));
            return;
        }

        Assert.True(result.Ok, $"{name}: {result.Error}");
        Assert.Equal(expect.GetProperty("hex").GetString(), ToHex(File.ReadAllBytes(file)));
    }

    private static byte[] FromHex(string hex)
    {
        var bytes = new byte[hex.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        }

        return bytes;
    }

    private static string ToHex(byte[] bytes) => string.Concat(bytes.Select(b => b.ToString("x2")));
}
