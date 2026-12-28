using System.Text.Json;
using System.Text.Json.Nodes;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Cuts the long lists of a JSON reply to one page, so the reply stays whole JSON instead of being trimmed to the token budget.</summary>
internal static class ReplyPaging
{
    public const int MaxLimit = 500;

    /// <summary>
    /// Pages each array named by <paramref name="paths"/> ("name" or "parent.name"). When one is there, adds <c>failure_count</c>,
    /// and <c>next_offset</c> while more is left. A reply with none of them comes back unchanged.
    /// </summary>
    public static string Page(string json, int offset, int limit, params string[] paths)
    {
        JsonObject? root;
        try
        {
            root = JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            return json;
        }

        offset = Math.Max(offset, 0);
        limit = Math.Clamp(limit, 1, MaxLimit);
        var total = -1;
        foreach (var path in paths)
        {
            var parts = path.Split('.');
            var owner = parts.Length == 2 ? root?[parts[0]] as JsonObject : root;
            if (owner?[parts[^1]] is JsonArray list)
            {
                total = Math.Max(total, list.Count);
                owner[parts[^1]] = new JsonArray([.. list.Skip(offset).Take(limit).Select(item => item?.DeepClone())]);
            }
        }

        if (root is null || total < 0)
        {
            return json;
        }

        root["failure_count"] = total;
        if (offset + limit < total)
        {
            root["next_offset"] = offset + limit;
        }

        return root.ToJsonString();
    }
}
