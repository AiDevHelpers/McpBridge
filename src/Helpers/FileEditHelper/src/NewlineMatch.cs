namespace AiDevHelpers.Helpers.FileEditHelper;

/// <summary>
/// Matches edit text against file text with line endings normalized: a CRLF in the file is one line break, so an LF in an edit matches
/// it. A match never starts or ends between a CR and its LF, because each CRLF is one unit of the normalized text. Written text takes
/// the ending of the region it replaces. A lone CR is kept as it is and never converted.
/// </summary>
internal static class NewlineMatch
{
    /// <summary>The normalized text and, for each normalized character, its index in the original text (plus the original length at the end).</summary>
    public sealed record Normalized(string Text, int[] Map);

    /// <summary>Folds each CRLF into one LF, keeping a map back to the original index of every normalized character.</summary>
    public static Normalized Normalize(string original)
    {
        var text = new System.Text.StringBuilder(original.Length);
        var map = new List<int>(original.Length + 1);
        for (var i = 0; i < original.Length; i++)
        {
            if (original[i] == '\r' && i + 1 < original.Length && original[i + 1] == '\n')
            {
                text.Append('\n');
                map.Add(i);
                i++;
                continue;
            }

            text.Append(original[i]);
            map.Add(i);
        }

        map.Add(original.Length);
        return new Normalized(text.ToString(), map.ToArray());
    }

    /// <summary>Folds CRLF in edit text to LF, so it can be matched against normalized file text.</summary>
    public static string FoldEditText(string value) => value.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>
    /// The start and length, in the original text, of the nth non-overlapping match of the edit text (1-based). Zero or less is not
    /// a valid occurrence. Returns (-1, 0) when there is no such match.
    /// </summary>
    public static (int Start, int Length) FindNth(string original, string editText, int occurrence)
    {
        var all = FindAll(original, editText);
        if (occurrence < 1 || occurrence > all.Count)
            return (-1, 0);

        return all[occurrence - 1];
    }

    /// <summary>Every non-overlapping match, left to right, as (start, length) in the original text.</summary>
    public static List<(int Start, int Length)> FindAll(string original, string editText)
    {
        var found = new List<(int, int)>();
        var folded = FoldEditText(editText);
        if (folded.Length == 0)
            return found;

        var norm = Normalize(original);
        var idx = norm.Text.IndexOf(folded, 0, StringComparison.Ordinal);
        while (idx >= 0)
        {
            var start = norm.Map[idx];
            // An edit that starts with an LF does not match the LF of a CRLF pair: that match would begin inside the pair.
            var insidePair = editText.StartsWith('\n') && original[start] == '\r';
            if (!insidePair)
            {
                var end = norm.Map[idx + folded.Length];
                found.Add((start, end - start));
            }

            idx = norm.Text.IndexOf(folded, idx + folded.Length, StringComparison.Ordinal);
        }

        return found;
    }

    /// <summary>
    /// The line ending the written text takes for a region of the original text. A one-line region takes the terminator of its line (the
    /// file's majority when that line has none). A multi-line region with one ending takes it; with mixed endings it takes the majority.
    /// The majority is passed in: a batch takes it from the file it started with, not from the text after earlier edits.
    /// </summary>
    public static string EndingFor(string original, int start, int length, string majority)
    {
        var region = original.AsSpan(start, length);
        if (region.IndexOf('\n') < 0)
        {
            var next = original.IndexOf('\n', start + length);
            if (next < 0)
                return majority;

            return next > 0 && original[next - 1] == '\r' ? "\r\n" : "\n";
        }

        var crlf = CountCrlf(region);
        var lf = CountLf(region) - crlf;
        if (crlf > 0 && lf == 0)
            return "\r\n";
        if (lf > 0 && crlf == 0)
            return "\n";
        return majority;
    }

    /// <summary>The file's line ending by majority: CRLF on a tie when both occur, LF when the file has none.</summary>
    public static string MajorityEnding(string original)
    {
        var crlf = CountCrlf(original.AsSpan());
        var lf = CountLf(original.AsSpan()) - crlf;
        if (crlf == 0 && lf == 0)
            return "\n";
        return crlf >= lf ? "\r\n" : "\n";
    }

    /// <summary>The edit text with each line break set to the given ending. A lone CR is kept.</summary>
    public static string WithEnding(string editText, string ending) =>
        FoldEditText(editText).Replace("\n", ending, StringComparison.Ordinal);

    private static int CountLf(ReadOnlySpan<char> text)
    {
        var count = 0;
        foreach (var c in text)
        {
            if (c == '\n')
                count++;
        }

        return count;
    }

    private static int CountCrlf(ReadOnlySpan<char> text)
    {
        var count = 0;
        for (var i = 0; i + 1 < text.Length; i++)
        {
            if (text[i] == '\r' && text[i + 1] == '\n')
                count++;
        }

        return count;
    }
}
