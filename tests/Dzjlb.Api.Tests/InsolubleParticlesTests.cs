using System.Text.Json;
using Dzjlb.Core.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// 不溶性微粒（正式记录模板 v2）：水检测与供试品两张表。
///
/// 核心口径：「超纯水结果有时和样品在一个 PDF 里，有时不在一个 PDF 里」。
/// 因此规则按样品名分流，两种文件形态都必须能正确落表。
/// </summary>
public class InsolubleParticlesTests
{
    /// <summary>一段报告：先水系列，再两个供试品系列。</summary>
    private const string MixedReport = """
        Series Date & Time Configuration User
        7/27/2021 4:40:21PM water CP xu meng
        Project name H2O
        Sample name water
        Containers Pooled 1 Container Volume 25.00 milliliter
        Dilution Factor 1 Instrument ID
        Series Averages Samples Processed 5
        Channel Size Counts Counts Status
        2.000 7.20 6.40 N/A
        10.000 0.20 0.20 N/A
        25.000 0.00 0.00 N/A

        Series Date & Time Configuration User
        7/27/2021 4:48:28PM QL1203 5ml xu meng
        Project name QL1203
        Sample name 20210705 1#
        Containers Pooled 1 Container Volume 5.00 milliliter
        Dilution Factor 1 Instrument ID
        Series Averages Samples Processed 3
        Channel Size Counts Counts Status
        2.000 388.75 300.00 N/A
        10.000 18.75 15.00 N/A
        25.000 6.25 6.00 N/A

        Series Date & Time Configuration User
        7/27/2021 4:55:13PM QL1203 5ml xu meng
        Project name QL1203
        Sample name 20210705 2#
        Containers Pooled 1 Container Volume 5.00 milliliter
        Dilution Factor 1 Instrument ID
        Series Averages Samples Processed 3
        Channel Size Counts Counts Status
        2.000 8,510.00 6,296.00 N/A
        10.000 583.00 408.00 N/A
        25.000 26.00 26.00 N/A
        """;

    /// <summary>只有水系列的报告：水单独一个文件的情形。</summary>
    private const string WaterOnlyReport = """
        Series Date & Time Configuration User
        6/12/2025 2:32:32PM PSB128 5ml xu meng
        Project name PSB128
        Sample name Water
        Containers Pooled 1 Container Volume 25.00 milliliter
        Dilution Factor 1 Instrument ID
        Series Averages Samples Processed 5
        Channel Size Counts Counts Status
        2.000 31.00 25.00 N/A
        10.000 1.00 1.00 N/A
        25.000 0.00 0.00 N/A
        """;

    private static ExtractionRuleSet Rule => ExtractionRule.Parse(BuiltInContent.InsolubleParticlesRule);

    private static List<Dictionary<string, string>>? Table(ExtractionOutcome outcome, string key) =>
        outcome.Fields.FirstOrDefault(f => f.FieldKey == key)
            ?.Value.Deserialize<List<Dictionary<string, string>>>();

    [Fact]
    public void 水与样品在同一份报告时应分到两张表()
    {
        var outcome = ExtractionEngine.Run(Rule, MixedReport);

        var water = Table(outcome, "waterItems");
        var samples = Table(outcome, "items");

        Assert.NotNull(water);
        Assert.NotNull(samples);

        var waterRow = Assert.Single(water!);
        Assert.Equal("water", waterRow["sampleNo"]);
        Assert.Equal("0.20", waterRow["ge10"]);

        Assert.Equal(2, samples!.Count);
        Assert.Equal("20210705 1#", samples[0]["sampleNo"]);
        Assert.Equal("388.75", samples[0]["ge2"]);
        // 千分位要被吃掉，否则落库的是 "8,510.00" 这种非数值
        Assert.Equal("8510.00", samples[1]["ge2"]);
    }

    [Fact]
    public void 水单独成文件时只填水检测表()
    {
        var outcome = ExtractionEngine.Run(Rule, WaterOnlyReport);

        var water = Table(outcome, "waterItems");
        Assert.NotNull(water);
        Assert.Equal("Water", Assert.Single(water!)["sampleNo"]);

        Assert.Null(Table(outcome, "items"));
        Assert.Contains(outcome.Warnings, w => w.Contains("items", StringComparison.Ordinal));
    }

    /// <summary>
    /// 表格只保留模板里有的列：columns 里映射成空串的 projectNo / volume 等不应该出现在行里，
    /// 否则记录数据会带着一堆界面上看不见的键。
    /// </summary>
    [Fact]
    public void 未映射的系列字段不应进入表格行()
    {
        var outcome = ExtractionEngine.Run(Rule, MixedReport);
        var row = Table(outcome, "items")![0];

        Assert.Equal(
            new[] { "ge10", "ge2", "ge25", "sampleNo" },   // 按 Ordinal 排序：'1' 在 '2' 前
            row.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void 模板应包含水检测_供试品_附加粒径三张表()
    {
        var schema = FormSchema.Validate(BuiltInContent.InsolubleParticlesTemplateSchema).Schema;
        Assert.NotNull(schema);

        var index = schema!.FieldIndex();

        Assert.True(index["waterItems"].IsTable);
        Assert.True(index["items"].IsTable);
        Assert.True(index["extraItems"].IsTable);

        // 水表格是 粒/25ml，供试品是 粒/容器——单位不同，必须都在列定义里写明
        Assert.Equal("粒/25ml", index["waterItems"].Columns.Single(c => c.Key == "ge10").Unit);
        Assert.Equal("粒/容器", index["items"].Columns.Single(c => c.Key == "ge10").Unit);
    }
}
