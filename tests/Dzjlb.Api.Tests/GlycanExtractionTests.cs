using System.Text.Json;
using Dzjlb.Core.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// N 糖谱（Empower 峰表）的抽取。
///
/// 夹具保留真实报告的三个特征：峰表**双栏并排**、无名峰**没有名字**、
/// 不同处理方法的**列数不同**（四列含面积 / 三列只有占比）。
/// 这三点决定了不能按固定列切。
/// </summary>
public class GlycanExtractionTests
{
    /// <summary>四列峰表（Peak Name / RT / Area / %Area），双栏并排，含无名峰，占比带两位小数。</summary>
    private const string FourColumnReport = """
        Sample Name: S1 Acquired By: tester
        Sample Type: Unknown Sample Set Name: N Glycan UPLC 20240412
        Vial: 1:A,2 Acq. Method Set: N Glycan UPLCTwo
        Injection Volume: 10.00 ul Channel Name: ACQUITY FLR ChA
        Date Acquired: 4/13/2024 12:19:48 PM CST
        200.00
        150.00
        100.00
        50.00
        0.00
        0.00 10.00 20.00 30.00 40.00 50.00
        Minutes
        Peak Name RT Area % Area Peak Name RT Area % Area
        1 6.799 72574 0.02 19 G1F' 23.995 11505124 3.16
        2 8.179 17487 0.00 20 G1S1-GlcNAc 25.590 529858 0.15
        3 8.651 47872 0.01 21 26.840 4934006 1.35
        4 G0F 15.631 33562620 9.51 22 G2 26.150 19593228 5.55
        """;

    private static ExtractionRuleSet Rule => ExtractionRule.Parse(BuiltInContent.GlycanRule);

    private static List<Dictionary<string, string>> Rows(ExtractionOutcome outcome) =>
        outcome.Fields.Single(f => f.FieldKey == "items")
            .Value.Deserialize<List<Dictionary<string, string>>>()!;

    [Fact]
    public void 四列双栏峰表_应抽出命名糖型并把无名峰合并()
    {
        var rows = Rows(ExtractionEngine.Run(Rule, FourColumnReport));

        var named = rows.Where(r => r["peakName"] != "未命名峰合计").ToList();
        Assert.Equal(4, named.Count);

        // 双栏：左栏 G0F、右栏 G1F' 都要取到
        Assert.Contains(named, r => r["peakName"] == "G0F" && r["areaPct"] == "9.51");
        Assert.Contains(named, r => r["peakName"] == "G1F'" && r["rt"] == "23.995");
        Assert.Contains(named, r => r["peakName"] == "G1S1-GlcNAc" && r["areaPct"] == "0.15");

        var aggregate = rows.Single(r => r["peakName"] == "未命名峰合计");

        // 无名峰 = 1(0.02) + 2(0.00) + 3(0.01) + 21(1.35)
        Assert.Equal("1.38", aggregate["areaPct"]);
        Assert.Equal("5071939", aggregate["area"]);
        Assert.Equal("S1", aggregate["sampleName"]);
    }

    /// <summary>
    /// 同一实验室的另一种形态：四列但占比是整数（35 / 22），不是两位小数。
    /// 早期版本只认小数占比，会把整份报告判成"没有峰"。
    /// </summary>
    [Fact]
    public void 四列峰表_整数占比也应识别()
    {
        var report = """
            Sample Name: 20241001s Acquired By: zhushibo
            Peak Name RT Area % Area
            1 0SA 34.639 49023432 35
            2 1SA 44.341 49072546 35
            3 2SA 52.933 30885313 22
            4 3SA 60.195 7698737 6
            5 69.030 1639053 1
            """;

        var rows = Rows(ExtractionEngine.Run(Rule, report));
        var named = rows.Where(r => r["peakName"] != "未命名峰合计").ToList();

        Assert.Equal(4, named.Count);
        Assert.Contains(named, r => r["peakName"] == "0SA" && r["areaPct"] == "35" && r["area"] == "49023432");

        var aggregate = rows.Single(r => r["peakName"] == "未命名峰合计");
        Assert.Equal("1.00", aggregate["areaPct"]);
    }

    /// <summary>三列峰表（表头没有 Area 列），占比带小数——20250106 那一批就是这种。</summary>
    [Fact]
    public void 三列峰表_面积缺列时不应判成没有峰()
    {
        var report = """
            Sample Name: 20160202S Acquired By: zhushibo
            Peak Name RT % Area
            50 G3FS2 47.140 0.036
            51 G3FS2' 47.558 0.013
            52 G3FS3 46.042 0.062
            53 G3FS3' 46.301 0.168
            54 46.767 0.261
            """;

        var rows = Rows(ExtractionEngine.Run(Rule, report));
        var named = rows.Where(r => r["peakName"] != "未命名峰合计").ToList();

        Assert.Equal(4, named.Count);
        Assert.Contains(named, r => r["peakName"] == "G3FS3" && r["areaPct"] == "0.062");

        // 没有面积列就不能凭空给 0，否则会被当成"面积为零的峰"
        Assert.All(named, r => Assert.Equal(string.Empty, r["area"]));

        var aggregate = rows.Single(r => r["peakName"] == "未命名峰合计");
        Assert.Equal("0.26", aggregate["areaPct"]);
        Assert.Equal(string.Empty, aggregate["area"]);
    }

    [Fact]
    public void 坐标轴刻度不应被当成峰()
    {
        var rows = Rows(ExtractionEngine.Run(Rule, FourColumnReport));

        // 轴上的 200.00 / 150.00 若被当成保留时间，会出现 rt ≥ 100 的行
        Assert.DoesNotContain(rows, r => decimal.TryParse(r["rt"], out var rt) && rt >= 100m);
    }

    [Fact]
    public void 同一样品多次进样应加序号区分()
    {
        var report = """
            Sample Name: 20241001s Acquired By: zhushibo
            Peak Name RT Area % Area
            1 0SA 34.639 49023432 35
            Sample Name: 20241001s Acquired By: zhushibo
            Peak Name RT Area % Area
            1 0SA 34.636 53652833 35
            """;

        var rows = Rows(ExtractionEngine.Run(Rule, report));
        var samples = rows.Select(r => r["sampleName"]).Distinct().ToList();

        Assert.Equal(2, samples.Count);
        Assert.Contains("20241001s", samples);
        Assert.Contains("20241001s (#2)", samples);
    }

    [Fact]
    public void 报告头信息应能抽出()
    {
        var outcome = ExtractionEngine.Run(Rule, FourColumnReport);

        Assert.Equal("N Glycan UPLC 20240412", outcome.Fields.Single(f => f.FieldKey == "sampleSetName").Value.GetString());
        Assert.Equal("N Glycan UPLCTwo", outcome.Fields.Single(f => f.FieldKey == "acqMethod").Value.GetString());
        Assert.Equal("10.00 ul", outcome.Fields.Single(f => f.FieldKey == "injectionVolume").Value.GetString());
        Assert.Equal("tester", outcome.Fields.Single(f => f.FieldKey == "operator").Value.GetString());
    }
}
