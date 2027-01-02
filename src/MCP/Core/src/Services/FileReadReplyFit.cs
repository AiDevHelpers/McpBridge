using System.Text.Json;
using System.Text.Json.Nodes;
using AiDevHelpers.AgentHelpers.Core.Services;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// Fits a file_read reply to the caller's token budget without breaking its JSON. Whole lines are dropped from the end and
/// <c>truncated</c> and <c>nextLine</c> say where to continue; a single line that is too big on its own is cut and marked
/// <c>lineTruncated</c>. The generic text fit (AgentFormatting.Fit) cuts raw text, which would leave invalid JSON, so file_read uses this instead.
/// </summary>
public static class FileReadReplyFit
{
    /// <summary>The reply, unchanged when it already fits or is not a file_read success reply.</summary>
    public static string Fit(string json, int tokenBudget)
    {
        if (TokenEstimator.FitsInBudget(json, tokenBudget))
        {
            return json;
        }

        if (JsonNode.Parse(json) is not JsonObject reply || reply["ok"]?.GetValue<bool>() != true || reply["lines"] is not JsonArray lines)
        {
            return json;
        }

        var total = lines.Count;
        // Largest prefix of whole lines that fits.
        var low = 0;
        var high = total;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (TokenEstimator.FitsInBudget(Build(reply, lines, mid, null).ToJsonString(), tokenBudget))
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        if (low > 0 || total == 0)
        {
            return Build(reply, lines, low, null).ToJsonString();
        }

        // The first line alone does not fit: cut its text to the largest prefix that does.
        var firstText = lines[0]?["text"]?.GetValue<string>() ?? string.Empty;
        var cutLow = 0;
        var cutHigh = firstText.Length;
        while (cutLow < cutHigh)
        {
            var mid = (cutLow + cutHigh + 1) / 2;
            if (TokenEstimator.FitsInBudget(Build(reply, lines, 1, firstText[..mid]).ToJsonString(), tokenBudget))
            {
                cutLow = mid;
            }
            else
            {
                cutHigh = mid - 1;
            }
        }

        return Build(reply, lines, 1, firstText[..cutLow]).ToJsonString();
    }

    // The reply with its first `kept` lines. When cutText is given, the first line's text is replaced by it and marked lineTruncated.
    private static JsonObject Build(JsonObject reply, JsonArray lines, int kept, string? cutText)
    {
        var result = new JsonObject();
        foreach (var (name, value) in reply)
        {
            if (name is "lines" or "truncated" or "nextLine")
            {
                continue;
            }

            result[name] = value?.DeepClone();
        }

        var outLines = new JsonArray();
        for (var i = 0; i < kept; i++)
        {
            var line = lines[i]!.DeepClone()!.AsObject();
            if (i == 0 && cutText is not null)
            {
                line["text"] = cutText;
                line["lineTruncated"] = true;
            }

            outLines.Add(line);
        }

        result["lines"] = outLines;
        var total = lines.Count;
        var more = kept < total || (cutText is not null && cutText.Length < (lines[0]?["text"]?.GetValue<string>() ?? string.Empty).Length);
        result["truncated"] = more || reply["truncated"]?.GetValue<bool>() == true;
        // A cut line's remainder is not returned, so the next read starts at the line after it.
        result["nextLine"] = more
            ? (cutText is not null ? JsonValue.Create(lines[0]!["n"]!.GetValue<int>() + 1) : lines[kept]!["n"]!.DeepClone())
            : reply["nextLine"]?.DeepClone();
        return result;
    }
}
