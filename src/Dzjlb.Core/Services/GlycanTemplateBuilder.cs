using System.Globalization;
using System.Text.RegularExpressions;

namespace Dzjlb.Core.Services;

/// <summary>
/// 按项目生成糖型模板的核心：给定该项目的糖型清单（以项目 SOP 为准），
/// 生成结果表的列定义与四个派生合计的成员。
///
/// 为什么需要"按项目"：不同项目的糖型图谱不一样（有的只到 G2F，有的含 SA 系列）。
/// 用一份固定列的模板，要么列不够（成分被挤到 Others 里，审核时对不上图谱），
/// 要么列一堆用不上的（每次都空着，看不出哪些是该项目该有的）。
///
/// 合计成员按命名规则自动归类，规则与 SOP 5.1 一致：
///   · 总G糖  = 名字里 G 后数字 ≥1 且 ≠ S 后数字（G2FS1 计入、G2FS2 排除）
///   · 总非F糖= 不含 F 的糖型（允许与其他合计重复计数）
///   · 总Man糖= Man 糖且不是 Man3
///   · 总SA糖 = 含 S 的糖型
/// Others 由名单外的峰构成（差额），不在清单里声明。
/// </summary>
public static class GlycanTemplateBuilder
{
    /// <summary>把一个糖型名转成列 key：G0-GlcNAc → g0GlcNac，G1' → g1p。</summary>
    public static string ColumnKey(string glycanName)
    {
        var text = glycanName.Replace("'", "p", StringComparison.Ordinal);

        var parts = Regex.Split(text, "[^A-Za-z0-9]+")
            .Where(p => p.Length > 0)
            .Select(p => char.ToUpperInvariant(p[0]) + p[1..]);

        var key = string.Concat(parts);

        if (key.Length == 0)
        {
            throw new ArgumentException($"糖型名无法生成列 key：{glycanName}", nameof(glycanName));
        }

        // 全小写：糖型名里的 GlcNAc/GlcNac、S1/FS1 大小写在不同报告里并不统一，
        // 列 key 一旦跟着名字变，同一项目不同批次就会冒出两套 key。
        return key.ToLowerInvariant();
    }

    /// <summary>总G糖成员：G 后数字 ≥1 且与 S 后数字不相等。</summary>
    public static bool IsGalactosylated(string name)
    {
        var galactose = NumberAfter(name, 'G');
        if (galactose is null or < 1)
        {
            return false;
        }

        var sialic = NumberAfter(name, 'S');

        return sialic != galactose;
    }

    public static bool IsAfucosylated(string name) =>
        !Regex.IsMatch(name, "F", RegexOptions.CultureInvariant);

    public static bool IsHighMannose(string name)
    {
        if (!Regex.IsMatch(name, "^Man", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            return false;
        }

        return NumberAfter(name, "Man") != 3;
    }

    public static bool IsSialylated(string name) =>
        NumberAfter(name, 'S') is not null;

    /// <summary>取某个字母后紧跟的数字（G1F' → 1；G2FS1 → G 取 2，S 取 1）。</summary>
    private static int? NumberAfter(string name, char letter)
    {
        var match = Regex.Match(
            name,
            letter + @"(\d+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private static int? NumberAfter(string name, string token)
    {
        var match = Regex.Match(
            name,
            token + @"(\d+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    /// <summary>
    /// 生成某个项目的糖型结果表字段（JSON）。列 = 清单里的糖型 + Others + 四个合计 + 四个修约。
    /// 合计成员的列 key 由 <see cref="ColumnKey"/> 推导，不用人工维护。
    /// </summary>
    public static string BuildResultTableJson(IReadOnlyList<string> glycanNames, string label = "各糖型相对百分含量(%)")
    {
        if (glycanNames.Count == 0)
        {
            throw new ArgumentException("糖型清单不能为空。", nameof(glycanNames));
        }

        var duplicated = glycanNames
            .GroupBy(ColumnKey, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        if (duplicated.Count > 0)
        {
            throw new ArgumentException($"糖型名生成的列 key 重复：{string.Join(" / ", duplicated)}", nameof(glycanNames));
        }

        var columns = new List<Dictionary<string, object?>>
        {
            new() { ["key"] = "sampleName", ["label"] = "样品", ["type"] = "text" },
        };

        foreach (var name in glycanNames)
        {
            columns.Add(new Dictionary<string, object?>
            {
                ["key"] = ColumnKey(name),
                ["label"] = name,
                ["type"] = "number",
            });
        }

        columns.Add(new Dictionary<string, object?>
        {
            ["key"] = "others",
            ["label"] = "Others",
            ["type"] = "number",
        });

        void AddTotal(string key, string title, IEnumerable<string> members, bool rounded = false)
        {
            var keys = members.Select(ColumnKey).ToList();

            var computed = new Dictionary<string, object?>
            {
                ["op"] = "sumcolumns",
                ["columns"] = keys,
            };

            if (rounded)
            {
                computed["rounding"] = "half-even";
                computed["decimals"] = 1;
            }

            columns.Add(new Dictionary<string, object?>
            {
                ["key"] = rounded ? key + "R" : key,
                ["label"] = rounded ? title + "（修约）" : title,
                ["type"] = "number",
                ["computed"] = computed,
            });
        }

        var totals = new (string Key, string Title, Func<string, bool> Match)[]
        {
            ("totalMan", "总Man糖", IsHighMannose),
            ("totalAfuc", "总非F糖", IsAfucosylated),
            ("totalG", "总G糖", IsGalactosylated),
            ("totalSA", "总SA糖", IsSialylated),
        };

        foreach (var (key, title, match) in totals)
        {
            var members = glycanNames.Where(match).ToList();

            if (members.Count == 0)
            {
                continue;   // 该项目没有这类糖型，就别放一行空合计
            }

            AddTotal(key, title, members);
        }

        foreach (var (key, title, match) in totals)
        {
            var members = glycanNames.Where(match).ToList();

            if (members.Count == 0)
            {
                continue;
            }

            AddTotal(key, title, members, rounded: true);
        }

        var table = new Dictionary<string, object?>
        {
            ["key"] = "items",
            ["label"] = label,
            ["type"] = "table",
            ["required"] = true,
            ["minRows"] = 1,
            ["help"] = "一行一个样品，样品数不限；合计列按 SOP 口径自动求和",
            ["columns"] = columns,
        };

        return System.Text.Json.JsonSerializer.Serialize(table);
    }
}
