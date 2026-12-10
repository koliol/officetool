using System.Text.Json;
using Dzjlb.Core.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// APSS（LiQuilaz 颗粒计数器）系列平均报告的抽取。
///
/// 夹具是按真实报告的文本层抄下来的：系列头部 → 若干 Sample # 块 →
/// Series Averages 通道表。这份版式最容易踩的两个坑都写在用例里：
/// 「同一行有两个标签」和「通道行 ≠ 一行一个样品」。
/// </summary>
public class ApssExtractionTests
{
    /// <summary>两个系列的典型报告：H2O（1 个样本）与 QL1203（5 个样本）。</summary>
    private const string SampleReport = """
        7/27/2021 5:53:06PM
        Series Average Data Report
        Counts per container
        Sampler: Syringe LiQuilaz-E20 Calibrated 6/27/2019 3:24:40PM

        Series Date & Time Configuration User
        7/27/2021 4:40:21PM water CP xu meng
        Project name H2O
        Sample name water
        Containers Pooled 1 Container Volume 10.00 milliliter
        Dilution Factor 1 Instrument ID
        Limits

        Sample # Sample Date & Time Interval seconds Volume milliliter Flow Rate vol/minute
        1 (discarded) 7/27/2021 4:40:57PM 30.07 10.02 20.00
        Sample Value DC Light volts
        15.96 8.14
        Channel Size Cumulative Data Differential Data Status
        2.000 15.96 11.97 N/A
        5.000 3.99 2.99 N/A
        10.000 1.00 0.00 N/A
        15.000 1.00 1.00 N/A
        25.000 0.00 0.00 N/A

        Series Averages Samples Processed 1
        Includes all non-discarded samples in the series
        Average Average
        Cumulative Differential
        Channel Size Counts Counts Status
        2.000 15.96 11.97 N/A
        5.000 3.99 2.99 N/A
        10.000 1.00 0.00 N/A
        15.000 1.00 1.00 N/A
        25.000 0.00 0.00 N/A

        7/27/2021 5:53:06PM
        Sampler: Syringe LiQuilaz-E20 Calibrated 6/27/2019 3:24:40PM

        Series Date & Time Configuration User
        7/27/2021 4:48:28PM QL1203 5ml xu meng
        Project name QL1203
        Sample name 20210705 1#
        Containers Pooled 1 Container Volume 5.00 milliliter
        Dilution Factor 1 Instrument ID
        Limits

        Series Averages Samples Processed 5
        Includes all non-discarded samples in the series
        Average Average
        Cumulative Differential
        Channel Size Counts Counts Status
        2.000 7.20 6.40 N/A
        5.000 0.80 0.60 N/A
        10.000 0.20 0.20 N/A
        25.000 0.00 0.00 N/A
        """;

    private static ExtractionRuleSet Rule => ExtractionRule.Parse(BuiltInContent.ApssRule);

    private static List<Dictionary<string, string>> Rows(ExtractionOutcome outcome)
    {
        var field = outcome.Fields.Single(f => f.FieldKey == "items");
        return field.Value.Deserialize<List<Dictionary<string, string>>>()!;
    }

    [Fact]
    public void 应逐系列抽出一行_且取累积平均列()
    {
        var outcome = ExtractionEngine.Run(Rule, SampleReport);
        var rows = Rows(outcome);

        Assert.Equal(2, rows.Count);

        var first = rows[0];
        Assert.Equal("H2O", first["projectNo"]);
        Assert.Equal("water", first["sampleName"]);
        Assert.Equal("7/27/2021 4:40:21PM", first["seriesDate"]);
        Assert.Equal("1", first["containers"]);
        Assert.Equal("10.00", first["volume"]);
        Assert.Equal("1", first["dilution"]);
        Assert.Equal("1", first["samples"]);

        // 第 2 列（累积）而不是第 3 列（差分）：15.96 / 1.00 / 0.00
        Assert.Equal("15.96", first["ge2"]);
        Assert.Equal("1.00", first["ge10"]);
        Assert.Equal("0.00", first["ge25"]);

        var second = rows[1];
        Assert.Equal("QL1203", second["projectNo"]);
        Assert.Equal("20210705 1#", second["sampleName"]);
        Assert.Equal("5", second["samples"]);
        Assert.Equal("7.20", second["ge2"]);
        Assert.Equal("0.20", second["ge10"]);
    }

    /// <summary>
    /// 真实报告里踩出来的两个坑，一起固化：
    /// 1. 计数超过 1000 会带千分位（8,510.00），不认逗号会截成 "8"；
    /// 2. 一个系列跨页时，下一页会重复系列头，通道行被页眉/页脚切断。
    /// 这条夹具逐行抄自 lot-20210705.pdf 第 6–7 页。
    /// </summary>
    [Fact]
    public void 千分位与跨页断裂不应污染数值()
    {
        var report = """
            Series Date & Time Configuration User
            7/27/2021 5:02:35PM QL1203 5ml xu meng
            Project name QL1203
            Sample name 20210705 4#
            Containers Pooled 1 Container Volume 2.00 milliliter
            Dilution Factor 1 Instrument ID
            Limits
            Sample # Sample Date & Time Interval seconds Volume milliliter Flow Rate vol/minute
            1 (discarded) 7/27/2021 5:02:47PM 6.05 2.02 20.00
            Sample Value DC Light volts
            8,284.96 8.12
            Channel Size Cumulative Data Differential Data Status
            2.000 8,284.96 6,180.50 N/A
            5.000 2,104.46 1,619.50 N/A
            xu meng Page 6 of 9

            7/27/2021 5:53:06PM
            Sampler: Syringe LiQuilaz-E20 Calibrated 6/27/2019 3:24:40PM
            Series Date & Time Configuration User
            7/27/2021 5:02:35PM QL1203 5ml xu meng
            Project name QL1203
            Sample name 20210705 4#
            Containers Pooled 1 Container Volume 2.00 milliliter
            Dilution Factor 1 Instrument ID
            Limits
            10.000 484.96 344.13 N/A
            15.000 140.83 116.03 N/A
            25.000 24.79 24.79 N/A
            Sample # Sample Date & Time Interval seconds Volume milliliter Flow Rate vol/minute
            2 7/27/2021 5:03:05PM 6.00 2.00 20.00
            Sample Value DC Light volts
            8,510.00 8.11
            Channel Size Cumulative Data Differential Data Status
            2.000 8,510.00 6,296.00 N/A
            10.000 583.00 408.00 N/A
            25.000 26.00 26.00 N/A
            Series Averages Samples Processed 1
            Includes all non-discarded samples in the series
            Average Average
            Cumulative Differential
            Channel Size Counts Counts Status
            2.000 8,510.00 6,296.00 N/A
            5.000 2,214.00 1,631.00 N/A
            10.000 583.00 408.00 N/A
            15.000 175.00 149.00 N/A
            25.000 26.00 26.00 N/A
            """;

        var row = Assert.Single(Rows(ExtractionEngine.Run(Rule, report)));

        Assert.Equal("8510.00", row["ge2"]);
        Assert.Equal("583.00", row["ge10"]);
        Assert.Equal("26.00", row["ge25"]);
        Assert.Equal("20210705 4#", row["sampleName"]);
        Assert.Equal("2.00", row["volume"]);
    }

    [Fact]
    public void 通道不全时应留空而不是报错()
    {
        // 只到 10μm，没有 25μm 的通道行
        var report = """
            Series Date & Time Configuration User
            7/27/2021 4:48:28PM QL1203 5ml xu meng
            Project name QL1203
            Sample name 20210705 1#
            Containers Pooled 3 Container Volume 5.00 milliliter
            Dilution Factor 2 Instrument ID
            Series Averages Samples Processed 3
            Channel Size Counts Counts Status
            2.000 7.20 6.40 N/A
            10.000 0.20 0.20 N/A
            """;

        var rows = Rows(ExtractionEngine.Run(Rule, report));

        var row = Assert.Single(rows);
        Assert.Equal("7.20", row["ge2"]);
        Assert.Equal("0.20", row["ge10"]);
        Assert.False(row.ContainsKey("ge25"));
        Assert.Equal("2", row["dilution"]);
        Assert.Equal("3", row["containers"]);
    }

    [Fact]
    public void 没有系列平均块时应返回空且给出原因()
    {
        // 只有逐容器原始数据、没有 Series Averages：不能拿原始值冒充平均值
        var report = """
            Project name QL1203
            Sample name 20210705 1#
            Channel Size Cumulative Data Differential Data Status
            2.000 15.96 11.97 N/A
            10.000 1.00 0.00 N/A
            25.000 0.00 0.00 N/A
            """;

        var outcome = ExtractionEngine.Run(Rule, report);

        Assert.DoesNotContain(outcome.Fields, f => f.FieldKey == "items");
        Assert.Contains(outcome.Warnings, w => w.Contains("items", StringComparison.Ordinal));
    }

    [Fact]
    public void 仪器编号与校准时间应能从头部抽出()
    {
        var outcome = ExtractionEngine.Run(Rule, SampleReport);

        Assert.Equal("E20", outcome.Fields.Single(f => f.FieldKey == "instrumentId").Value.GetString());
        Assert.Equal(
            "6/27/2019 3:24:40PM",
            outcome.Fields.Single(f => f.FieldKey == "calibratedAt").Value.GetString());
    }

    [Fact]
    public void 规则里的目标字段必须都能在模板里找到()
    {
        var schema = FormSchema.Validate(BuiltInContent.ApssTemplateSchema).Schema;
        Assert.NotNull(schema);

        var index = schema!.FieldIndex();

        foreach (var target in Rule.Targets)
        {
            Assert.True(index.ContainsKey(target.Field), $"模板缺少字段：{target.Field}");
        }
    }

    /// <summary>
    /// 表格列的 key 是规则与模板之间的隐式契约：规则抽到 ge10、模板列却叫 ge_10，
    /// 值会被静默丢弃（ExtractionService 按模板字段过滤）。这里把它变成断言。
    /// </summary>
    [Fact]
    public void 规则抽出的表格列必须都在模板的表格列里()
    {
        var rows = Rows(ExtractionEngine.Run(Rule, SampleReport));
        Assert.NotEmpty(rows);

        var schema = FormSchema.Validate(BuiltInContent.ApssTemplateSchema).Schema!;
        var items = schema.FieldIndex()["items"];
        var columnKeys = items.Columns.Select(c => c.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var key in rows[0].Keys)
        {
            Assert.True(columnKeys.Contains(key), $"模板表格缺少列：{key}");
        }
    }

    [Fact]
    public void 所有内置规则都应能被解析_模板都应合法()
    {
        foreach (var definition in BuiltInContent.Definitions)
        {
            var schema = FormSchema.Validate(definition.TemplateSchema).Schema;

            Assert.NotNull(schema);

            // 只播种模板、暂未配规则的内置项（如糖型记录）跳过规则校验
            if (string.IsNullOrWhiteSpace(definition.RuleCode))
            {
                continue;
            }

            var rule = ExtractionRule.Parse(definition.RuleJson);

            Assert.Equal(definition.TemplateCode, rule.TemplateCode);

            var index = schema!.FieldIndex();

            foreach (var target in rule.Targets)
            {
                Assert.True(
                    index.ContainsKey(target.Field),
                    $"{definition.TemplateCode} 的规则目标 {target.Field} 在模板里不存在");
            }
        }
    }
}
