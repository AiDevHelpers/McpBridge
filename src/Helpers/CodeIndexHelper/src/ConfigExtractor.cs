using System.Text;
using System.Text.Json;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>Reads the string values of an appsettings.json file as config symbols; a value the scanner flags is dropped and recorded as a finding.</summary>
internal static class ConfigExtractor
{
    private const int ExcerptLength = 80;

    private sealed class Frame(bool isArray)
    {
        public bool IsArray { get; } = isArray;

        public string? Name { get; set; }

        public int Index { get; set; }
    }

    public static ExtractionResult Extract(string json, SecretScanner scanner)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var lineStarts = new List<int> { 0 };
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\n')
                lineStarts.Add(i + 1);
        }

        var symbols = new List<ExtractedSymbol>();
        var findings = new List<ExtractedFinding>();
        var frames = new List<Frame>();
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        try
        {
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                        frames.Add(new Frame(false));
                        break;
                    case JsonTokenType.StartArray:
                        frames.Add(new Frame(true));
                        break;
                    case JsonTokenType.PropertyName:
                        frames[^1].Name = reader.GetString();
                        break;
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        frames.RemoveAt(frames.Count - 1);
                        NextElement(frames);
                        break;
                    case JsonTokenType.String:
                        AddLeaf(reader.GetString() ?? string.Empty, LineOf(lineStarts, (int)reader.TokenStartIndex), frames, scanner, symbols, findings);
                        NextElement(frames);
                        break;
                    default:
                        NextElement(frames);
                        break;
                }
            }
        }
        catch (JsonException)
        {
            // A file that is not valid JSON yields what was read before the error.
        }

        return new ExtractionResult(symbols, findings);
    }

    private static void AddLeaf(string value, int line, List<Frame> frames, SecretScanner scanner, List<ExtractedSymbol> symbols, List<ExtractedFinding> findings)
    {
        var segments = frames.Select(f => f.IsArray ? f.Index.ToString(System.Globalization.CultureInfo.InvariantCulture) : f.Name).OfType<string>().ToList();
        var owner = frames.LastOrDefault(f => !f.IsArray)?.Name;
        if (value.Length == 0 || segments.Count == 0)
            return;

        var location = string.Join(':', segments);
        var hits = scanner.Scan(value, owner);
        if (hits.Count > 0)
        {
            findings.Add(new ExtractedFinding(line, hits[0].RuleId));
            return;
        }

        var excerpt = value.Length > ExcerptLength ? value[..ExcerptLength] : value;
        symbols.Add(new ExtractedSymbol($"C:{location}:{line}", false, location, "config", string.Empty, line, excerpt, NameTokenizer.Join(location + " " + value)));
    }

    /// <summary>A value finished: inside an array the element counter moves on.</summary>
    private static void NextElement(List<Frame> frames)
    {
        if (frames.Count > 0 && frames[^1].IsArray)
            frames[^1].Index++;
    }

    private static int LineOf(List<int> lineStarts, int offset)
    {
        var index = lineStarts.BinarySearch(offset);
        return (index >= 0 ? index : ~index - 1) + 1;
    }
}
