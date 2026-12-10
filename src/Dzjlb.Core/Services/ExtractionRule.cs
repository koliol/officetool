using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dzjlb.Core.Exceptions;

namespace Dzjlb.Core.Services;

/// <summary>
/// 提取规则（RuleJson）的解析与执行。
///
/// 设计取舍：**引擎只吃纯文本**，不认识 PDF，也不碰数据库。
/// 这样规则的行为可以在单元测试里用一段文本完整覆盖 —— 真实 PDF 的抽取
/// 只负责"把版面变成文本行"，一旦抽出来的行不对，问题定位非常明确。
///
/// 规则结构（示例见内置的不溶性微粒规则）：
/// <code>
/// {
///   "templateCode": "INSOLUBLE_PARTICLES",
///   "targets": [
///     { "field": "batchNo", "label": "批号",
///       "extractors": [ { "type": "labelValue", "labels": ["批号", "Batch No"] } ] },
///     { "field": "items", "kind": "table",
///       "extractors": [ { "type": "tableRows", "rowPattern": "...", "columns": {...} } ] }
///   ]
/// }
/// </code>
/// </summary>
public static partial class ExtractionRule
{
    public const int MaxTargets = 100;

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,63}$")]
    private static partial Regex KeyPattern();

    public static ExtractionRuleSet Parse(string? ruleJson)
    {
        if (string.IsNullOrWhiteSpace(ruleJson))
        {
            throw new InvalidRuleException("规则内容为空。");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(ruleJson);
        }
        catch (JsonException ex)
        {
            throw new InvalidRuleException($"规则不是合法 JSON：{ex.Message}");
        }

        using (document)
        {
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidRuleException("规则必须是 JSON 对象。");
            }

            if (!root.TryGetProperty("targets", out var targetsElement) ||
                targetsElement.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidRuleException("规则缺少 targets 数组。");
            }

            var templateCode = root.TryGetProperty("templateCode", out var t) && t.ValueKind == JsonValueKind.String
                ? t.GetString() ?? string.Empty
                : string.Empty;

            var targets = new List<ExtractionTarget>();
            var index = 0;

            foreach (var targetElement in targetsElement.EnumerateArray())
            {
                if (targets.Count >= MaxTargets)
                {
                    throw new InvalidRuleException($"规则目标数超过上限 {MaxTargets}。");
                }

                targets.Add(ReadTarget(targetElement, index++));
            }

            if (targets.Count == 0)
            {
                throw new InvalidRuleException("规则至少要有一个目标字段。");
            }

            return new ExtractionRuleSet(templateCode, targets);
        }
    }

    private static ExtractionTarget ReadTarget(JsonElement element, int index)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidRuleException($"targets[{index}] 必须是对象。");
        }

        var field = ReadString(element, "field");
        if (string.IsNullOrWhiteSpace(field) || !KeyPattern().IsMatch(field))
        {
            throw new InvalidRuleException($"targets[{index}].field 不合法：{field}");
        }

        var kind = ReadString(element, "kind");
        var isTable = string.Equals(kind, "table", StringComparison.OrdinalIgnoreCase);

        if (!element.TryGetProperty("extractors", out var extractorsElement) ||
            extractorsElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidRuleException($"targets[{index}].extractors 必须是数组。");
        }

        var extractors = new List<FieldExtractor>();
        var extractorIndex = 0;

        foreach (var extractorElement in extractorsElement.EnumerateArray())
        {
            extractors.Add(ReadExtractor(extractorElement, $"targets[{index}].extractors[{extractorIndex}]", isTable));
            extractorIndex++;
        }

        if (extractors.Count == 0)
        {
            throw new InvalidRuleException($"targets[{index}]（{field}）至少需要一个抽取器。");
        }

        return new ExtractionTarget(field, ReadString(element, "label"), isTable, extractors);
    }

    private static FieldExtractor ReadExtractor(JsonElement element, string path, bool isTable)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidRuleException($"{path} 必须是对象。");
        }

        var type = ReadString(element, "type").ToLowerInvariant();

        switch (type)
        {
            case "labelvalue":
            {
                var labels = ReadStringArray(element, "labels");

                if (labels.Count == 0)
                {
                    throw new InvalidRuleException($"{path}（labelValue）必须提供 labels。");
                }

                return new LabelValueExtractor(
                    labels,
                    ReadBool(element, "takeNextLine", true),
                    ReadString(element, "stripSuffix"));
            }

            case "regex":
            {
                var patterns = ReadStringArray(element, "patterns");

                if (patterns.Count == 0)
                {
                    throw new InvalidRuleException($"{path}（regex）必须提供 patterns。");
                }

                foreach (var pattern in patterns)
                {
                    Compile(pattern, path);
                }

                return new RegexExtractor(patterns, ReadStringMap(element, "map"), ReadString(element, "group"));
            }

            case "tablerows":
            {
                if (!isTable)
                {
                    throw new InvalidRuleException($"{path}（tableRows）只能用于 kind=table 的目标。");
                }

                var rowPattern = ReadString(element, "rowPattern");

                if (string.IsNullOrWhiteSpace(rowPattern))
                {
                    throw new InvalidRuleException($"{path}（tableRows）必须提供 rowPattern。");
                }

                Compile(rowPattern, path);

                var columns = ReadStringMap(element, "columns");

                if (columns.Count == 0)
                {
                    throw new InvalidRuleException($"{path}（tableRows）必须提供 columns 映射。");
                }

                return new TableRowsExtractor(
                    rowPattern,
                    columns,
                    ReadStringArray(element, "stopPatterns"),
                    ReadInt(element, "minRows"));
            }

            case "seriesaverages":
            {
                if (!isTable)
                {
                    throw new InvalidRuleException($"{path}（seriesAverages）只能用于 kind=table 的目标。");
                }

                var channels = ReadStringMap(element, "channels");

                if (channels.Count == 0)
                {
                    throw new InvalidRuleException($"{path}（seriesAverages）必须提供 channels 映射（通道粒径 → 列 key）。");
                }

                return new SeriesAveragesExtractor(
                    channels,
                    ReadStringMap(element, "columns"),
                    ReadPattern(element, "includeSamplePattern", path),
                    ReadPattern(element, "excludeSamplePattern", path),
                    ReadRounding(element, "rounding", path));
            }

            case "namedpeaks":
            {
                if (!isTable)
                {
                    throw new InvalidRuleException($"{path}（namedPeaks）只能用于 kind=table 的目标。");
                }

                var sampleLabel = ReadString(element, "sampleLabel");

                if (string.IsNullOrWhiteSpace(sampleLabel))
                {
                    throw new InvalidRuleException($"{path}（namedPeaks）必须提供 sampleLabel（如 \"Sample Name:\"）。");
                }

                return new NamedPeaksExtractor(
                    sampleLabel,
                    ReadStringArray(element, "sampleStopLabels"),
                    ReadString(element, "unnamedLabel"),
                    ReadStringMap(element, "columns"));
            }

            case "namedpeakspivot":
            {
                if (!isTable)
                {
                    throw new InvalidRuleException($"{path}（namedPeaksPivot）只能用于 kind=table 的目标。");
                }

                var sampleLabel = ReadString(element, "sampleLabel");

                if (string.IsNullOrWhiteSpace(sampleLabel))
                {
                    throw new InvalidRuleException($"{path}（namedPeaksPivot）必须提供 sampleLabel。");
                }

                var columns = ReadStringMap(element, "columns");

                if (columns.Count == 0)
                {
                    throw new InvalidRuleException($"{path}（namedPeaksPivot）必须提供 columns（峰名 → 列 key）。");
                }

                return new NamedPeaksPivotExtractor(
                    sampleLabel,
                    ReadStringArray(element, "sampleStopLabels"),
                    ReadString(element, "unnamedLabel"),
                    columns,
                    ReadString(element, "sampleColumn"));
            }

            default:
                throw new InvalidRuleException(
                    $"{path}.type 不支持：{type}（可选 labelValue / regex / tableRows / seriesAverages / namedPeaks / namedPeaksPivot）");
        }
    }

    private static void Compile(string pattern, string path)
    {
        try
        {
            _ = new Regex(pattern, RegexOptions.CultureInvariant);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidRuleException($"{path} 的正则非法：{ex.Message}");
        }
    }

    /// <summary>可选的正则配置项：给了就必须能编译，避免运行时才发现写错。</summary>
    private static string ReadPattern(JsonElement element, string name, string path)
    {
        var pattern = ReadString(element, name);

        if (!string.IsNullOrWhiteSpace(pattern))
        {
            Compile(pattern, $"{path}.{name}");
        }

        return pattern;
    }

    /// <summary>
    /// 取整方式：none / ceil / floor / round。
    /// 不溶性微粒按行业惯例**向上取整**（不足一粒也算一粒），
    /// 但取整必须显式写在规则里——隐式取整会让别的报告类型莫名其妙丢精度。
    /// </summary>
    private static string ReadRounding(JsonElement element, string name, string path)
    {
        var rounding = ReadString(element, name).Trim().ToLowerInvariant();

        if (rounding.Length == 0)
        {
            return string.Empty;
        }

        if (rounding is not ("none" or "ceil" or "floor" or "round"))
        {
            throw new InvalidRuleException($"{path}.{name} 不支持：{rounding}（可选 none / ceil / floor / round）");
        }

        return rounding;
    }

    private static string ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static bool ReadBool(JsonElement element, string name, bool fallback)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return fallback;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => fallback,
        };
    }

    private static int ReadInt(JsonElement element, string name, int fallback = 0)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return fallback;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out var number) => number,
            JsonValueKind.String when int.TryParse(value.GetString(), out var parsed) => parsed,
            _ => fallback,
        };
    }

    private static List<string> ReadStringArray(JsonElement element, string name)
    {
        var result = new List<string>();

        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
            {
                result.Add(item.GetString()!);
            }
        }

        return result;
    }

    private static Dictionary<string, string> ReadStringMap(JsonElement element, string name)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (var property in value.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                result[property.Name] = property.Value.GetString() ?? string.Empty;
            }
        }

        return result;
    }
}

/// <summary>整份规则。</summary>
public sealed record ExtractionRuleSet(string TemplateCode, IReadOnlyList<ExtractionTarget> Targets);

/// <summary>一个目标字段：要抽哪个字段、用哪几种方式抽。</summary>
public sealed record ExtractionTarget(
    string Field,
    string Label,
    bool IsTable,
    IReadOnlyList<FieldExtractor> Extractors);

public abstract record FieldExtractor;

/// <summary>
/// 「标签：值」型。最常见的一行一值（批号、样品名称、检验日期……）。
///
/// 值在标签同一行取不到时，<paramref name="TakeNextLine"/> 决定是否取下一行 ——
/// 仪器导出的报告里"批号"与数值分两行非常常见。
/// </summary>
public sealed record LabelValueExtractor(
    IReadOnlyList<string> Labels,
    bool TakeNextLine,
    string StripSuffix) : FieldExtractor;

/// <summary>正则抽取，取名为 <c>v</c> 的捕获组（没有命名组时取第 1 个捕获组）。</summary>
public sealed record RegexExtractor(
    IReadOnlyList<string> Patterns,
    IReadOnlyDictionary<string, string> Map,
    string Group) : FieldExtractor;

/// <summary>
/// 表格行抽取：逐行套 <paramref name="RowPattern"/>，把命名组映射到列 key。
/// </summary>
public sealed record TableRowsExtractor(
    string RowPattern,
    IReadOnlyDictionary<string, string> Columns,
    IReadOnlyList<string> StopPatterns,
    int MinRows) : FieldExtractor;

/// <summary>
/// 「系列平均值」块抽取：面向 LiQuilaz 颗粒计数器的 Series Average Data Report。
///
/// 这类报告不是"一行一条记录"，而是三层结构：
/// <code>
/// Series Date &amp; Time Configuration User
/// 7/27/2021 4:48:28PM QL1203 5ml xu meng
/// Project name QL1203
/// Sample name 20210705 1#
/// Containers Pooled 1 Container Volume 5.00 milliliter
/// …若干 Sample # 块（逐容器原始数据，不取）…
/// Series Averages Samples Processed 5
/// Channel Size Counts Counts Status
/// 2.000  7.20  6.40  N/A
/// 10.000 0.20  0.20  N/A
/// 25.000 0.00  0.00  N/A
/// </code>
/// 一行表格对应**一个系列**：上下文（项目号/样品名/检测时间/容器数…）取自系列头部，
/// 数值取自 Series Averages 通道表的**第 2 列（累积计数平均值）**，第 3 列是
/// 差分计数，不取（口径见 tools/apss-extract/apss_rules.json）。
///
/// 为什么要单独一个抽取器，而不是用 tableRows 拼：一个系列的数值散落在
/// 十几行里，且必须先认出"这是哪个系列"，行式正则表达不了这种跨行状态。
/// </summary>
public sealed record SeriesAveragesExtractor(
    IReadOnlyDictionary<string, string> Channels,
    IReadOnlyDictionary<string, string> Columns,
    string IncludeSamplePattern,
    string ExcludeSamplePattern,
    string Rounding) : FieldExtractor;

/// <summary>
/// 「命名峰」抽取：面向 Empower 类色谱软件的 Multi Sample Summary（N 糖谱）。
///
/// 这类报告的峰表是**双栏并排**的，一行里塞两条记录：
/// <code>
/// Peak Name RT Area % Area Peak Name RT Area % Area
/// 1  6.499  149320  0.04  18  G2  26.150  19593228  5.55
/// 4  G0-GlcNAc  10.283  605536  0.17  21  28.811  856199  0.24
/// </code>
/// 注意第 2 行：右侧那条是**无名峰**（没有 Peak Name），只剩 "21 28.811 856199 0.24"。
/// 所以不能按固定列切，只能按"数字三元组"扫描：
/// <list type="bullet">
///   <item>三元组 = 保留时间（带小数）+ 峰面积（整数）+ 占比（带小数）；</item>
///   <item>三元组紧邻的前一个词若是糖型名 → 命名峰；否则是无名峰。</item>
/// </list>
/// 轴标签（<c>200.00 150.00 100.00 …</c>）第一个数后面跟的仍是小数，不满足"面积是整数"，
/// 这条约束正好把坐标轴排除掉。
///
/// 输出一行一个**命名峰**，并为每个样品追加一行「未命名峰合计」——
/// 业务上关心的是"各糖型占比 + 其余占多少"，无名峰逐个列出来没有意义。
/// </summary>
public sealed record NamedPeaksExtractor(
    string SampleLabel,
    IReadOnlyList<string> SampleStopLabels,
    string UnnamedLabel,
    IReadOnlyDictionary<string, string> Columns) : FieldExtractor;

/// <summary>
/// 峰表转置：把「一个糖型一行」的峰表，压成「一个样品一行、糖型做列」。
///
/// 为什么需要它：糖型记录一行一个样品（样品数不受限），而仪器峰表是一条峰一行。
/// 只有列在 <paramref name="PeakColumns"/> 里的峰名会落到对应列；
/// 未列入的命名峰**不进记录**，未命名峰合计落到 <paramref name="UnnamedColumn"/>。
/// 这条边界是业务定的：模板只有这十几个糖型，硬塞进来反而让记录与纸质表对不上。
/// </summary>
public sealed record NamedPeaksPivotExtractor(
    string SampleLabel,
    IReadOnlyList<string> SampleStopLabels,
    string UnnamedLabel,
    IReadOnlyDictionary<string, string> PeakColumns,
    string SampleColumn) : FieldExtractor;

/// <summary>一个字段的抽取结果。</summary>
public sealed record ExtractedField(
    string FieldKey,
    string FieldLabel,
    JsonElement Value,
    string Snippet,
    double Confidence);

/// <summary>一次规则执行的结果。</summary>
public sealed record ExtractionOutcome(
    IReadOnlyList<ExtractedField> Fields,
    IReadOnlyList<string> Warnings)
{
    public bool HasResult => Fields.Count > 0;
}

/// <summary>
/// 规则执行器。输入是 PDF 抽出来的纯文本，输出是字段候选值。
///
/// 所有抽取都基于**行**：先按行切、归一化全角字符，再逐行匹配。
/// 之所以不做坐标系/版面分析，是因为规则要能被人读懂、能手写维护；
/// 一旦引入坐标，规则就从"配置"变成"程序"，也就没法交给业务侧维护了。
/// </summary>
public static class ExtractionEngine
{
    /// <summary>全文超过这个长度就不再往下跑：真实报告极少超过，超了多半是附件里混了别的东西。</summary>
    private const int MaxTextLength = 400_000;

    public static ExtractionOutcome Run(ExtractionRuleSet rule, string? text)
    {
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(text))
        {
            return new ExtractionOutcome([], ["PDF 里没有可读文本（可能是扫描件，需要 OCR）。"]);
        }

        if (text.Length > MaxTextLength)
        {
            text = text[..MaxTextLength];
            warnings.Add($"文本超过 {MaxTextLength} 字符，已截断后解析。");
        }

        var lines = TextNormalizer.ToLines(text);
        var fields = new List<ExtractedField>();

        foreach (var target in rule.Targets)
        {
            var extracted = target.IsTable
                ? ExtractTable(target, lines, warnings)
                : ExtractScalar(target, lines, warnings);

            if (extracted is not null)
            {
                fields.Add(extracted);
            }
            else
            {
                warnings.Add($"未匹配到字段「{target.Label}」（{target.Field}）。");
            }
        }

        return new ExtractionOutcome(fields, warnings);
    }

    private static ExtractedField? ExtractScalar(
        ExtractionTarget target,
        IReadOnlyList<string> lines,
        List<string> warnings)
    {
        foreach (var extractor in target.Extractors)
        {
            switch (extractor)
            {
                case LabelValueExtractor labelValue:
                {
                    var hit = FindLabelValue(labelValue, lines);
                    if (hit is { } value)
                    {
                        var text = Clean(value.Value, labelValue.StripSuffix);
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            return new ExtractedField(
                                target.Field,
                                string.IsNullOrWhiteSpace(target.Label) ? target.Field : target.Label,
                                JsonSerializer.SerializeToElement(text),
                                value.Snippet,
                                value.Confidence);
                        }
                    }

                    break;
                }

                case RegexExtractor regex:
                {
                    foreach (var pattern in regex.Patterns)
                    {
                        foreach (var line in lines)
                        {
                            var match = Regex.Match(line, pattern, RegexOptions.CultureInvariant);
                            if (!match.Success)
                            {
                                continue;
                            }

                            var groupName = string.IsNullOrWhiteSpace(regex.Group) ? "v" : regex.Group;
                            var group = match.Groups[groupName];

                            if (!group.Success && match.Groups.Count > 1)
                            {
                                group = match.Groups[1];
                            }

                            if (!group.Success)
                            {
                                continue;
                            }

                            var value = group.Value.Trim();
                            if (value.Length == 0)
                            {
                                continue;
                            }

                            if (regex.Map.TryGetValue(value, out var mapped))
                            {
                                value = mapped;
                            }

                            return new ExtractedField(
                                target.Field,
                                string.IsNullOrWhiteSpace(target.Label) ? target.Field : target.Label,
                                JsonSerializer.SerializeToElement(value),
                                line.Trim(),
                                0.9);
                        }
                    }

                    break;
                }
            }
        }

        return null;
    }

    private static ExtractedField? ExtractTable(
        ExtractionTarget target,
        IReadOnlyList<string> lines,
        List<string> warnings)
    {
        foreach (var extractor in target.Extractors)
        {
            switch (extractor)
            {
                case TableRowsExtractor tableRows:
                {
                    var (rows, snippets) = ExtractTableRows(tableRows, target, lines, warnings);

                    if (rows.Count == 0)
                    {
                        continue;
                    }

                    return new ExtractedField(
                        target.Field,
                        DisplayLabel(target),
                        JsonSerializer.SerializeToElement(rows),
                        string.Join("\n", snippets.Take(10)),
                        rows.Count >= Math.Max(1, tableRows.MinRows) ? 0.9 : 0.6);
                }

                case SeriesAveragesExtractor series:
                {
                    var rows = ExtractSeriesAverages(series, lines, warnings);

                    if (rows.Count == 0)
                    {
                        continue;
                    }

                    // 片段给用户看「这一行是从哪来的」：把该行的非空列拼成一行。
                    var snippets = rows
                        .Take(10)
                        .Select(row => string.Join(" | ", row.Where(kv => kv.Value.Length > 0)
                            .Select(kv => $"{kv.Key}={kv.Value}")));

                    return new ExtractedField(
                        target.Field,
                        DisplayLabel(target),
                        JsonSerializer.SerializeToElement(rows),
                        string.Join("\n", snippets),
                        0.9);
                }

                case NamedPeaksPivotExtractor pivot:
                {
                    var rows = ExtractNamedPeaksPivot(pivot, lines, warnings);

                    if (rows.Count == 0)
                    {
                        continue;
                    }

                    var snippets = rows
                        .Take(10)
                        .Select(row => string.Join(" | ", row.Where(kv => kv.Value.Length > 0)
                            .Select(kv => $"{kv.Key}={kv.Value}")));

                    return new ExtractedField(
                        target.Field,
                        DisplayLabel(target),
                        JsonSerializer.SerializeToElement(rows),
                        string.Join("\n", snippets),
                        0.9);
                }

                case NamedPeaksExtractor peaks:
                {
                    var rows = ExtractNamedPeaks(peaks, lines, warnings);

                    if (rows.Count == 0)
                    {
                        continue;
                    }

                    var snippets = rows
                        .Take(10)
                        .Select(row => string.Join(" | ", row.Where(kv => kv.Value.Length > 0)
                            .Select(kv => $"{kv.Key}={kv.Value}")));

                    return new ExtractedField(
                        target.Field,
                        DisplayLabel(target),
                        JsonSerializer.SerializeToElement(rows),
                        string.Join("\n", snippets),
                        0.9);
                }
            }
        }

        return null;
    }

    private static (List<Dictionary<string, string>> Rows, List<string> Snippets) ExtractTableRows(
        TableRowsExtractor extractor,
        ExtractionTarget target,
        IReadOnlyList<string> lines,
        List<string> warnings)
    {
        var rows = new List<Dictionary<string, string>>();
        var snippets = new List<string>();
        var regex = new Regex(extractor.RowPattern, RegexOptions.CultureInvariant);

        foreach (var line in lines)
        {
            if (extractor.StopPatterns.Count > 0 &&
                extractor.StopPatterns.Any(p => Regex.IsMatch(line, p, RegexOptions.CultureInvariant)))
            {
                break;
            }

            var match = regex.Match(line);
            if (!match.Success)
            {
                continue;
            }

            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var filled = false;

            foreach (var (columnKey, groupName) in extractor.Columns)
            {
                var group = match.Groups[groupName];
                var value = group.Success ? group.Value.Trim() : string.Empty;
                row[columnKey] = value;

                if (value.Length > 0)
                {
                    filled = true;
                }
            }

            if (filled)
            {
                rows.Add(row);
                snippets.Add(line.Trim());
            }
        }

        if (rows.Count == 0)
        {
            return (rows, snippets);
        }

        if (extractor.MinRows > 0 && rows.Count < extractor.MinRows)
        {
            warnings.Add(
                $"字段「{target.Label}」只匹配到 {rows.Count} 行，少于规则要求的最小行数 {extractor.MinRows}，请核对原文。");
        }

        return (rows, snippets);
    }

    // ── 系列平均值（APSS / LiQuilaz） ───────────────────────────────

    /// <summary>系列头部里出现的标签。取值的边界就是"下一个标签"。同一行常有两个标签。</summary>
    private static readonly string[] SeriesHeaderLabels =
    [
        "Project name",
        "Sample name",
        "Containers Pooled",
        "Container Volume",
        "Dilution Factor",
        "Instrument ID",
        "Configuration",
        "User",
    ];

    private static readonly Regex SeriesDatePattern = new(
        @"\d{1,2}/\d{1,2}/\d{2,4}\s+\d{1,2}:\d{2}:\d{2}\s*[AP]M",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex ChannelHeaderPattern = new(
        @"^Channel\s+Size\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// 数字：支持千分位（8,510.00）。真实报告在计数超过 1000 时就会加逗号，
    /// 不认逗号会把 8,510.00 截成 "8" —— 值看起来仍是个合法数字，肉眼很难发现。
    /// </summary>
    private const string NumberPattern = @"\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?";

    private static readonly Regex ChannelRowPattern = new(
        "^(?<size>" + NumberPattern + @")\s+(?<cumulative>" + NumberPattern + ")",
        RegexOptions.CultureInvariant);

    private static readonly Regex SamplesProcessedPattern = new(
        @"Samples\s+Processed\s+(?<v>\d+)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// 逐系列扫描：头部建上下文 → 遇到 Series Averages 读通道表 → 产出一行。
    ///
    /// 只取通道表的第 2 列（累积计数平均值）。第 3 列是差分计数，
    /// 同一行两个数字看着都能用，取错了在记录上完全看不出来，所以这里写死。
    /// </summary>
    private static List<Dictionary<string, string>> ExtractSeriesAverages(
        SeriesAveragesExtractor extractor,
        IReadOnlyList<string> lines,
        List<string> warnings)
    {
        var rows = new List<Dictionary<string, string>>();
        var context = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sawHeader = false;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];

            // 头部字段：同一行可能有多个标签（Containers Pooled 1 Container Volume 10.00 milliliter）
            foreach (var label in SeriesHeaderLabels)
            {
                if (!TryReadSegment(line, label, out var value) || value.Length == 0)
                {
                    continue;
                }

                switch (label)
                {
                    case "Project name":
                        context["projectNo"] = value;
                        sawHeader = true;
                        break;
                    case "Sample name":
                        context["sampleName"] = value;
                        sawHeader = true;
                        break;
                    case "Containers Pooled":
                        context["containers"] = LeadingNumber(value) ?? value;
                        break;
                    case "Container Volume":
                        context["volume"] = LeadingNumber(value) ?? value;
                        break;
                    case "Dilution Factor":
                        context["dilution"] = LeadingNumber(value) ?? value;
                        break;
                }
            }

            // Series Date & Time 的值在下一行（该行还混着 Configuration / User）
            if (line.StartsWith("Series Date & Time", StringComparison.OrdinalIgnoreCase))
            {
                for (var k = i + 1; k < lines.Count; k++)
                {
                    if (string.IsNullOrWhiteSpace(lines[k]))
                    {
                        continue;
                    }

                    var match = SeriesDatePattern.Match(lines[k]);
                    if (match.Success)
                    {
                        context["seriesDate"] = match.Value;
                        sawHeader = true;
                    }

                    break;
                }

                continue;
            }

            if (!line.StartsWith("Series Averages", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var samplesMatch = SamplesProcessedPattern.Match(line);
            var samples = samplesMatch.Success ? samplesMatch.Groups["v"].Value : string.Empty;

            // 通道表头可能被排成多行（Average / Cumulative / Differential / Channel Size …），
            // 往下找到 "Channel Size" 那一行再读数据。
            var headerIndex = -1;
            for (var k = i + 1; k < lines.Count; k++)
            {
                if (ChannelHeaderPattern.IsMatch(lines[k]))
                {
                    headerIndex = k;
                    break;
                }
            }

            if (headerIndex < 0)
            {
                warnings.Add("检测到 Series Averages，但没找到通道表头，这一段已跳过。");
                continue;
            }

            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var lastIndex = headerIndex;

            for (var k = headerIndex + 1; k < lines.Count; k++)
            {
                var match = ChannelRowPattern.Match(lines[k]);

                if (!match.Success)
                {
                    break;
                }

                lastIndex = k;
                var size = TextNormalizer.TryParseDecimal(match.Groups["size"].Value);

                // 千分位只影响显示，落库的数要干净，否则数值列解析会各凭本事
                var cumulative = match.Groups["cumulative"].Value.Replace(",", string.Empty, StringComparison.Ordinal);

                if (size is null)
                {
                    continue;
                }

                foreach (var (sizeKey, columnKey) in extractor.Channels)
                {
                    if (TextNormalizer.TryParseDecimal(sizeKey) == size)
                    {
                        values[columnKey] = ApplyRounding(cumulative, extractor.Rounding);
                    }
                }
            }

            if (values.Count == 0)
            {
                warnings.Add("Series Averages 通道表里没有匹配到规则要求的粒径，这一段已跳过。");
                i = lastIndex;
                continue;
            }

            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var key in new[] { "projectNo", "sampleName", "seriesDate", "containers", "volume", "dilution", "samples" })
            {
                // columns 里把某个 key 映射成空串 = 这张表不要这一列（水检测表就只要样品名与计数）
                var columnKey = OptionalColumnKey(extractor, key);

                if (columnKey is not null)
                {
                    row[columnKey] = key == "samples"
                        ? samples
                        : context.GetValueOrDefault(key, string.Empty);
                }
            }

            foreach (var (columnKey, value) in values)
            {
                row[columnKey] = value;
            }

            // 水与供试品常在同一个 PDF 里，靠样品名分流到两张表。
            // 不匹配的行直接丢弃，但上下文照样清空 —— 否则下一段数据会继承这一段的项目号。
            var sampleName = row.GetValueOrDefault(ColumnKey(extractor, "sampleName"), string.Empty);

            if (MatchesSampleFilter(extractor, sampleName))
            {
                if (!sawHeader)
                {
                    warnings.Add("Series Averages 之前没有读到系列头部（项目号/样品名），这一行的来源需要人工核对。");
                }

                rows.Add(row);
            }

            context.Clear();
            sawHeader = false;
            i = lastIndex;
        }

        return rows;
    }

    /// <summary>取「标签 + 值」里的值，值止于下一个已知标签（同一行两个标签时尤其必要）。</summary>
    private static bool TryReadSegment(string line, string label, out string value)
    {
        value = string.Empty;

        var position = line.IndexOf(label, StringComparison.OrdinalIgnoreCase);
        if (position < 0)
        {
            return false;
        }

        var start = position + label.Length;
        var end = line.Length;

        foreach (var other in SeriesHeaderLabels)
        {
            if (ReferenceEquals(other, label) || string.Equals(other, label, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var next = line.IndexOf(other, start, StringComparison.OrdinalIgnoreCase);
            if (next >= 0 && next < end)
            {
                end = next;
            }
        }

        value = line[start..end].Trim().Trim(':', '：', '=', '|', '｜');
        return true;
    }

    /// <summary>取串首的数字（含小数）；口径型字段（体积、稀释倍数）后面常跟单位。</summary>
    /// <summary>
    /// 按规则配置取整。颗粒计数的平均值带小数（如 738.33），
    /// 记录上按"向上取整"记整数——不足一粒也算一粒，这是微粒检查的惯例。
    /// </summary>
    private static string ApplyRounding(string value, string rounding)
    {
        if (string.IsNullOrEmpty(rounding) ||
            !decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
        {
            return value;
        }

        var rounded = rounding switch
        {
            "ceil" => Math.Ceiling(number),
            "floor" => Math.Floor(number),
            "round" => Math.Round(number, MidpointRounding.AwayFromZero),
            _ => number,
        };

        return rounded.ToString("0", CultureInfo.InvariantCulture);
    }

    private static string? LeadingNumber(string value)
    {
        var match = Regex.Match(value, "^" + NumberPattern, RegexOptions.CultureInvariant);
        return match.Success ? match.Value.Replace(",", string.Empty, StringComparison.Ordinal) : null;
    }

    private static string DisplayLabel(ExtractionTarget target) =>
        string.IsNullOrWhiteSpace(target.Label) ? target.Field : target.Label;

    /// <summary>按样品名决定这一行归哪张表：先看 include，再看 exclude。</summary>
    private static bool MatchesSampleFilter(SeriesAveragesExtractor extractor, string sampleName)
    {
        if (!string.IsNullOrWhiteSpace(extractor.IncludeSamplePattern) &&
            !Regex.IsMatch(sampleName, extractor.IncludeSamplePattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase))
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(extractor.ExcludeSamplePattern) ||
               !Regex.IsMatch(sampleName, extractor.ExcludeSamplePattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    }

    private static string ColumnKey(NamedPeaksExtractor extractor, string defaultKey) =>
        extractor.Columns.TryGetValue(defaultKey, out var mapped) && !string.IsNullOrWhiteSpace(mapped)
            ? mapped
            : defaultKey;

    // ── 命名峰（Empower 色谱报告） ───────────────────────────────────

    private static readonly Regex DecimalTokenPattern = new(@"^\d+\.\d+$", RegexOptions.CultureInvariant);

    private static readonly Regex IntegerTokenPattern = new(@"^\d+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// 占比：可能是两位小数（5.55），也可能是整数（35）。
    /// 同一个实验室的不同处理方法会给出不同精度，按小数写死会把整份报告判为"没有峰"。
    /// </summary>
    private static readonly Regex PercentageTokenPattern = new(@"^\d+(?:\.\d+)?$", RegexOptions.CultureInvariant);

    /// <summary>糖型名：以字母开头，允许连接符/撇号/加号（G2FS2&amp;G3S1'、G0-GlcNAc、1S3G… 前导数字另算）。</summary>
    private static readonly Regex PeakNameTokenPattern = new(
        @"^(?:\d{1,2})?[A-Za-z][A-Za-z0-9'&+._\-]{0,23}$",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// 双栏峰表扫描：识别「保留时间 + 面积 + 占比」三元组，前一个词是糖型名就算命名峰。
    ///
    /// 三元组的具体约束是这里的核心：<c>rt</c> 必带小数、<c>area</c> 必为整数、
    /// <c>pct</c> 必带小数且 ≤100。少任何一条，坐标轴上的
    /// <c>200.00 150.00 100.00 …</c> 也会被当成峰。
    /// </summary>
    /// <summary>把「一峰一行」转成「一样品一行」：模板列只收约定的糖型，其余命名峰不进记录。</summary>
    private static List<Dictionary<string, string>> ExtractNamedPeaksPivot(
        NamedPeaksPivotExtractor pivot,
        IReadOnlyList<string> lines,
        List<string> warnings)
    {
        // 复用峰表解析：先用"默认列名"跑一遍，再按映射转置
        var flat = ExtractNamedPeaks(
            new NamedPeaksExtractor(pivot.SampleLabel, pivot.SampleStopLabels, pivot.UnnamedLabel,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)),
            lines,
            warnings);

        var sampleColumn = string.IsNullOrWhiteSpace(pivot.SampleColumn) ? "sampleName" : pivot.SampleColumn;
        var result = new List<Dictionary<string, string>>();
        var bySample = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in flat)
        {
            var sample = row.GetValueOrDefault("sampleName", string.Empty);

            if (!bySample.TryGetValue(sample, out var target))
            {
                target = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [sampleColumn] = sample,
                };

                bySample[sample] = target;
                result.Add(target);
            }

            var name = row.GetValueOrDefault("peakName", string.Empty);
            var percent = row.GetValueOrDefault("areaPct", string.Empty);

            if (string.Equals(name, string.IsNullOrWhiteSpace(pivot.UnnamedLabel) ? "未命名峰合计" : pivot.UnnamedLabel,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (pivot.PeakColumns.TryGetValue(name, out var columnKey))
            {
                target[columnKey] = percent;
            }
        }

        // 未列入模板的命名峰不能丢：它们与未命名峰一起，落在差额列里
        // （Others = 100 − 已列糖型之和）。这一点必须每行都算，否则少掉的
        // 那部分在记录上完全看不出来 —— 合计不会报警，只有对不上 100 时才露馅。
        if (pivot.PeakColumns.TryGetValue("__unnamed__", out var othersKey))
        {
            foreach (var target in result)
            {
                var mapped = pivot.PeakColumns
                    .Where(pair => pair.Key != "__unnamed__")
                    .Select(pair => decimal.TryParse(
                        target.GetValueOrDefault(pair.Value, string.Empty),
                        NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : (decimal?)null)
                    .Where(v => v.HasValue)
                    .Sum(v => v!.Value);

                var hasAny = pivot.PeakColumns.Any(pair => pair.Key != "__unnamed__" && target.ContainsKey(pair.Value));

                if (hasAny)
                {
                    target[othersKey] = (100m - mapped).ToString("0.###", CultureInfo.InvariantCulture);
                }
            }
        }

        return result;
    }

    private static List<Dictionary<string, string>> ExtractNamedPeaks(
        NamedPeaksExtractor extractor,
        IReadOnlyList<string> lines,
        List<string> warnings)
    {
        var rows = new List<Dictionary<string, string>>();
        var occurrences = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        string? sample = null;
        var named = new List<(string Name, string Rt, string Area, string Pct)>();
        var unnamedPctSum = 0m;
        var unnamedAreaSum = 0m;
        var unnamedCount = 0;

        // 0 = 不在峰表内；2 = 三列（RT、%Area）；3 = 四列（RT、Area、%Area）。
        // 之所以要读表头：不同处理方法导出的峰表列数不一样（有的没有 Area 列），
        // 按固定列数扫会把整份报告判成"没有峰"——那是最难发现的一类错。
        var numericFields = 0;

        // 峰表是否带 Area 列。三列表里没有面积，合计行的面积必须留空 ——
        // 写个 0 会被读成"未命名峰面积为 0"，而不是"这份报告没有面积列"。
        var areaAvailable = false;

        void Flush()
        {
            if (sample is null || (named.Count == 0 && unnamedCount == 0))
            {
                named.Clear();
                unnamedPctSum = 0m;
                unnamedAreaSum = 0m;
                unnamedCount = 0;
                return;
            }

            // 同一份报告里同一样品的多次进样（不同小瓶位置）会重名。
            // 不区分就无法在表格里对上号，加序号是最不打扰业务叫法的做法。
            var seen = occurrences.TryGetValue(sample, out var count) ? count : 0;
            occurrences[sample] = seen + 1;
            var display = seen == 0 ? sample : $"{sample} (#{seen + 1})";

            var namedPctSum = 0m;

            foreach (var peak in named)
            {
                rows.Add(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [ColumnKey(extractor, "sampleName")] = display,
                    [ColumnKey(extractor, "peakName")] = peak.Name,
                    [ColumnKey(extractor, "rt")] = peak.Rt,
                    [ColumnKey(extractor, "area")] = peak.Area,
                    [ColumnKey(extractor, "areaPct")] = peak.Pct,
                });

                if (decimal.TryParse(peak.Pct, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
                {
                    namedPctSum += value;
                }
            }

            // 未命名峰合计：正好回答"剩下的占多少"，逐个列出反而淹没关键信息
            rows.Add(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [ColumnKey(extractor, "sampleName")] = display,
                [ColumnKey(extractor, "peakName")] = string.IsNullOrWhiteSpace(extractor.UnnamedLabel)
                    ? "未命名峰合计"
                    : extractor.UnnamedLabel,
                [ColumnKey(extractor, "rt")] = string.Empty,
                [ColumnKey(extractor, "area")] = !areaAvailable || unnamedCount == 0
                    ? string.Empty
                    : unnamedAreaSum.ToString("0.######", CultureInfo.InvariantCulture),
                [ColumnKey(extractor, "areaPct")] = unnamedPctSum.ToString("0.00", CultureInfo.InvariantCulture),
            });

            var total = namedPctSum + unnamedPctSum;

            if (named.Count > 0 && Math.Abs(total - 100m) > 1m)
            {
                warnings.Add(
                    $"样品「{display}」的峰占比合计为 {total:0.##}%（应为 100%），可能有峰行没被识别，请核对原文。");
            }

            named.Clear();
            unnamedPctSum = 0m;
            unnamedAreaSum = 0m;
            unnamedCount = 0;
        }

        foreach (var line in lines)
        {
            var sampleIndex = line.IndexOf(extractor.SampleLabel, StringComparison.OrdinalIgnoreCase);

            if (sampleIndex >= 0)
            {
                Flush();
                sample = ReadUntilStop(line, sampleIndex + extractor.SampleLabel.Length, extractor.SampleStopLabels);
                numericFields = 0;
                continue;
            }

            if (sample is null)
            {
                continue;
            }

            var headerFields = DetectPeakTableColumns(line);

            if (headerFields > 0)
            {
                numericFields = headerFields;
                areaAvailable = headerFields == 3;
                continue;
            }

            if (numericFields == 0)
            {
                continue;
            }

            var tokens = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

            // 表格被文字隔断（色谱图标注、页脚说明）：到此为止，下一页的表头会重新打开。
            // 没有这条，"200.00 150.00 100.00" 这种坐标轴刻度会被当成峰。
            if (!tokens.Any(token => token.Any(char.IsDigit)))
            {
                numericFields = 0;
                continue;
            }

            for (var i = 0; i < tokens.Length; i++)
            {
                if (!DecimalTokenPattern.IsMatch(tokens[i]) ||
                    !decimal.TryParse(tokens[i], NumberStyles.Number, CultureInfo.InvariantCulture, out var retention))
                {
                    continue;
                }

                if (retention <= 0m || retention > 200m || i + numericFields - 1 >= tokens.Length)
                {
                    continue;
                }

                string area;
                string percentText;

                if (numericFields == 3)
                {
                    if (!IntegerTokenPattern.IsMatch(tokens[i + 1]) ||
                        !PercentageTokenPattern.IsMatch(tokens[i + 2]))
                    {
                        continue;
                    }

                    area = tokens[i + 1];
                    percentText = tokens[i + 2];
                }
                else
                {
                    if (!PercentageTokenPattern.IsMatch(tokens[i + 1]))
                    {
                        continue;
                    }

                    area = string.Empty;
                    percentText = tokens[i + 1];
                }

                if (!decimal.TryParse(percentText, NumberStyles.Number, CultureInfo.InvariantCulture, out var percent) ||
                    percent > 100m)
                {
                    continue;
                }

                var previous = i > 0 ? tokens[i - 1] : string.Empty;

                if (PeakNameTokenPattern.IsMatch(previous))
                {
                    named.Add((previous, tokens[i], area, percentText));
                }
                else
                {
                    unnamedCount++;
                    unnamedPctSum += percent;

                    if (area.Length > 0 && decimal.TryParse(area, NumberStyles.Number, CultureInfo.InvariantCulture, out var areaValue))
                    {
                        unnamedAreaSum += areaValue;
                    }
                }

                i += numericFields - 1;
            }
        }

        Flush();

        return rows;
    }

    /// <summary>
    /// 认峰表表头并返回「每条记录有几个数字列」：3 = RT/Area/%Area，2 = RT/%Area。
    /// 返回 0 表示这行不是表头。
    /// </summary>
    private static int DetectPeakTableColumns(string line)
    {
        if (!line.Contains("Peak", StringComparison.OrdinalIgnoreCase) ||
            !line.Contains("RT", StringComparison.Ordinal) ||
            !line.Contains("Area", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var tokens = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var rtIndex = Array.FindIndex(tokens, t => string.Equals(t, "RT", StringComparison.Ordinal));

        if (rtIndex < 0 || rtIndex + 1 >= tokens.Length)
        {
            return 0;
        }

        // "Peak Name RT Area % Area" → 3；"Peak Name RT % Area" → 2
        return string.Equals(tokens[rtIndex + 1], "Area", StringComparison.OrdinalIgnoreCase) ? 3 : 2;
    }

    /// <summary>取样值：从指定位置取到下一个停止词（如 "Acquired By:"），没有则到行尾。</summary>
    private static string ReadUntilStop(string line, int start, IReadOnlyList<string> stopLabels)
    {
        var end = line.Length;

        foreach (var stop in stopLabels)
        {
            if (string.IsNullOrWhiteSpace(stop))
            {
                continue;
            }

            var next = line.IndexOf(stop, start, StringComparison.OrdinalIgnoreCase);
            if (next >= 0 && next < end)
            {
                end = next;
            }
        }

        return line[start..end].Trim().Trim(':', '：', '|', '｜');
    }

    private static string ColumnKey(SeriesAveragesExtractor extractor, string defaultKey) =>
        extractor.Columns.TryGetValue(defaultKey, out var mapped) && !string.IsNullOrWhiteSpace(mapped)
            ? mapped
            : defaultKey;

    /// <summary>
    /// 配置里显式写了空串 → 这张表不需要该列，返回 null（调用方跳过）。
    /// 没配置 → 用默认列名。
    /// </summary>
    private static string? OptionalColumnKey(SeriesAveragesExtractor extractor, string defaultKey) =>
        extractor.Columns.TryGetValue(defaultKey, out var mapped)
            ? (string.IsNullOrWhiteSpace(mapped) ? null : mapped)
            : defaultKey;

    /// <summary>「标签：值」查找。返回值和命中的那一行（用于给用户看依据）。</summary>
    private static (string Value, string Snippet, double Confidence)? FindLabelValue(
        LabelValueExtractor extractor,
        IReadOnlyList<string> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];

            foreach (var label in extractor.Labels)
            {
                if (string.IsNullOrWhiteSpace(label))
                {
                    continue;
                }

                var position = line.IndexOf(label, StringComparison.OrdinalIgnoreCase);
                if (position < 0)
                {
                    continue;
                }

                var rest = line[(position + label.Length)..].TrimStart(' ', '\t', ':', '：', '=', '＝', '-', '—');

                if (!string.IsNullOrWhiteSpace(rest))
                {
                    // 同一行取到值：置信度高。但如果剩下的还是"标签式"内容（含冒号），
                    // 多半是抓到了错误的行，降一档置信度让用户留意。
                    var confidence = rest.Contains(':') || rest.Contains('：') ? 0.6 : 0.9;
                    return (rest, line.Trim(), confidence);
                }

                if (!extractor.TakeNextLine)
                {
                    continue;
                }

                for (var j = i + 1; j < lines.Count; j++)
                {
                    if (!string.IsNullOrWhiteSpace(lines[j]))
                    {
                        return (lines[j].Trim(), line.Trim(), 0.7);
                    }
                }
            }
        }

        return null;
    }

    private static string Clean(string value, string stripSuffix)
    {
        var result = value.Trim().TrimEnd('|', '｜', ';', '；');

        if (!string.IsNullOrWhiteSpace(stripSuffix) && result.EndsWith(stripSuffix, StringComparison.Ordinal))
        {
            result = result[..^stripSuffix.Length].Trim();
        }

        return result;
    }
}

/// <summary>
/// 文本归一化。PDF 抽出来的文本里全角数字/标点很常见（尤其国内仪器软件），
/// 不归一化就会让"批号：１２３"这种值带着全角字符进记录。
/// </summary>
public static class TextNormalizer
{
    public static IReadOnlyList<string> ToLines(string text)
    {
        var normalized = Normalize(text);

        return normalized
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n')
            .Select(line => line.Trim())
            .ToList();
    }

    public static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);

        foreach (var ch in text)
        {
            builder.Append(ch switch
            {
                >= '０' and <= '９' => (char)('0' + (ch - '０')),   // 全角数字
                >= 'Ａ' and <= 'Ｚ' => (char)('A' + (ch - 'Ａ')),   // 全角大写
                >= 'ａ' and <= 'ｚ' => (char)('a' + (ch - 'ａ')),   // 全角小写
                '：' => ':',
                '＝' => '=',
                '　' => ' ',                                        // 全角空格
                '（' => '(',
                '）' => ')',
                '％' => '%',
                '．' => '.',
                '，' => ',',
                _ => ch,
            });
        }

        return builder.ToString();
    }

    /// <summary>把提取到的文本转成数字（去掉千分位、单位、空白）。失败返回 null。</summary>
    public static decimal? TryParseDecimal(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var cleaned = new string(value.Where(c => char.IsDigit(c) || c is '.' or '-' or '+').ToArray());

        return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;
    }
}
