using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dzjlb.Core.Services;

/// <summary>
/// 记录级模块开关：模板的每个 section 是一个模块，新建或修改记录时可增删。
///
/// 关键约束：**只裁剪这条记录的结构快照，不碰模板**。
/// 同一条记录在不同时点可能启用过不同模块，所以记录既要存启用集，
/// 也要存裁剪后的快照——否则事后没人说得清"这一版到底该有哪些内容"。
/// </summary>
public static class RecordModuleFilter
{
    /// <summary>
    /// 按启用集裁剪 schema。enabledKeys 为空 = 全部启用（向后兼容：老记录没有启用集）。
    /// 若启用集与模板模块完全对不上（配置写错/模板改版），返回原结构而不是空表 ——
    /// 空表会让人以为记录坏了，保留原结构至少数据还在。
    /// </summary>
    public static string Apply(string schemaJson, IReadOnlyCollection<string>? enabledKeys)
    {
        if (string.IsNullOrWhiteSpace(schemaJson) || enabledKeys is null || enabledKeys.Count == 0)
        {
            return schemaJson;
        }

        JsonNode? root;

        try
        {
            root = JsonNode.Parse(schemaJson);
        }
        catch (JsonException)
        {
            return schemaJson;
        }

        if (root is not JsonObject obj || obj["sections"] is not JsonArray sections)
        {
            return schemaJson;
        }

        var wanted = new HashSet<string>(enabledKeys.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()),
            StringComparer.OrdinalIgnoreCase);

        var kept = sections
            .Where(section => section is JsonObject o &&
                              o["key"] is JsonValue v &&
                              v.TryGetValue<string>(out var key) &&
                              wanted.Contains(key))
            .ToList();

        if (kept.Count == 0)
        {
            return schemaJson;
        }

        obj["sections"] = new JsonArray(kept.Select(s => s!.DeepClone()).ToArray());

        return obj.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = false,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
    }

    /// <summary>同 <see cref="Apply(string, IReadOnlyCollection{string}?)"/>，并告诉调用方结构是否真的变了。</summary>
    public static string Apply(string schemaJson, IReadOnlyCollection<string>? enabledKeys, out bool changed)
    {
        var result = Apply(schemaJson, enabledKeys);
        changed = !string.Equals(result, schemaJson, StringComparison.Ordinal);
        return result;
    }

    /// <summary>列出模板里的模块（section key），供新建记录时勾选。</summary>
    public static IReadOnlyList<(string Key, string Title)> Modules(string schemaJson)
    {
        if (string.IsNullOrWhiteSpace(schemaJson))
        {
            return [];
        }

        try
        {
            if (JsonNode.Parse(schemaJson)?["sections"] is not JsonArray sections)
            {
                return [];
            }

            var result = new List<(string Key, string Title)>();

            foreach (var section in sections)
            {
                if (section is not JsonObject obj ||
                    obj["key"] is not JsonValue keyValue ||
                    !keyValue.TryGetValue<string>(out var key))
                {
                    continue;
                }

                var title = obj["title"] is JsonValue t && t.TryGetValue<string>(out var v) ? v : key;
                result.Add((key, title));
            }

            return result;
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
