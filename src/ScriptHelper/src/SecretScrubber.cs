using System.Text;
using System.Text.Json;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>
/// Removes known secret values from text a child printed. It matches the value raw and in the common encodings: base64 (standard and
/// URL-safe, at all three byte alignments, so the value is found inside a longer encoded string), percent-encoded, hex, and JSON-escaped.
/// A cut-off start of a value at the very end of the text (output stopped mid-secret) is removed too. Best effort, not a guarantee: a
/// child can print a value in a form this does not know. Callers scrub before they cut or hand on output.
/// </summary>
public sealed class SecretScrubber
{
    public const string Marker = "[secret removed]";

    private const int MinimumEncodedLength = 6;
    private const int MinimumTailLength = 4;

    private readonly List<string> _forms;

    public SecretScrubber(IEnumerable<string> secrets)
    {
        var forms = new HashSet<string>(StringComparer.Ordinal);
        foreach (var secret in secrets.Where(s => !string.IsNullOrEmpty(s)))
        {
            forms.Add(secret);
            var bytes = Encoding.UTF8.GetBytes(secret);
            Add(forms, Uri.EscapeDataString(secret));
            Add(forms, Uri.EscapeDataString(secret).ToLowerInvariant());
            Add(forms, Convert.ToHexString(bytes));
            Add(forms, Convert.ToHexString(bytes).ToLowerInvariant());
            Add(forms, JsonEncodedText.Encode(secret).ToString());
            foreach (var form in Base64Forms(bytes))
                Add(forms, form);
        }

        _forms = forms.OrderByDescending(f => f.Length).ToList();
    }

    public string Scrub(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        foreach (var form in _forms)
            text = text.Replace(form, Marker, StringComparison.Ordinal);

        return RemoveCutOffTail(text);
    }

    private static void Add(HashSet<string> forms, string form)
    {
        if (form.Length >= MinimumEncodedLength)
            forms.Add(form);
    }

    /// <summary>
    /// The part of the base64 of the value that does not depend on the bytes around it, for each of the three alignments. At alignment
    /// 1 or 2 the first one or two characters mix in the previous bytes; at the end the last character of a partial group mixes in the next.
    /// </summary>
    private static IEnumerable<string> Base64Forms(byte[] secret)
    {
        int[] skipStart = [0, 2, 3];
        for (var offset = 0; offset < 3; offset++)
        {
            var padded = new byte[offset + secret.Length];
            secret.CopyTo(padded, offset);
            var encoded = Convert.ToBase64String(padded).TrimEnd('=');
            var end = (offset + secret.Length) % 3 == 0 ? encoded.Length : encoded.Length - 1;
            if (end - skipStart[offset] < MinimumEncodedLength)
                continue;

            var stable = encoded[skipStart[offset]..end];
            yield return stable;
            yield return stable.Replace('+', '-').Replace('/', '_');
        }
    }

    private string RemoveCutOffTail(string text)
    {
        foreach (var form in _forms)
        {
            var longest = Math.Min(form.Length - 1, text.Length);
            for (var length = longest; length >= MinimumTailLength; length--)
            {
                if (text.EndsWith(form[..length], StringComparison.Ordinal))
                    return text[..^length] + Marker;
            }
        }

        return text;
    }
}
