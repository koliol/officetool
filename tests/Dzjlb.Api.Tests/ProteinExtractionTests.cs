using System.Text.Json;
using ClosedXML.Excel;
using Dzjlb.Core.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// 蛋白含量（Lunatic xlsx）的抽取：Excel → 拍平文本 → 行式规则。
/// 夹具按真实报告拍平后的形态写（单元格以制表符分隔），
/// 这样测的就是线上那条链路，而不是另造一份"更好解析"的输入。
/// </summary>
public class ProteinExtractionTests
{
    private const string SampleLines =
        "Report\t\t\t\t\t\t\t\t\t\t\t\t\t\n" +
        "Date\t15/10/2025 10:07:50\t\t\t\t\t\t\t\t\t\t\t\t\t\n" +
        "Test performed by\twangyatao\t\t\t\t\t\t\t\t\t\t\t\t\t\n" +
        "Instrument\t401072\t\t\t\t\t\t\t\t\t\t\t\t\t\n" +
        "Experiment name\tQLS2409\t\t\t\t\t\t\t\t\t\t\t\t\t\n" +
        "Plate type\tHigh Lunatic Plate\t\t\t\t\t\t\t\t\t\t\t\t\t\n" +
        "Table\t\t\t\t\t\t\t\t\t\t\t\t\t\n" +
        "Plate ID\tPlate Position\tSample name\tSample group\tPump\t280nm\tConcentration (mg/ml)\tAvg (mg/ml)\tRSD (%)\n" +
        "Plate 1\tH5\tBlank\tSample Group\t0\tN/A\tN/A\tN/A\tN/A\t10\t0.05\tWater (default)\tN/A\tHigh Lunatic Plate\n" +
        "Plate 1\tA6\t20250903P UF/DF pool 0h\tSample Group\t0\t216.581\t141.556\t141.048\t0.322\t15.3\t0.35\tWater (default)\tgeneric protein (default)\tHigh Lunatic Plate\n" +
        "Plate 1\tB6\t20250903P UF/DF pool 0h\tSample Group\t0\t215.588\t140.907\t141.048\t0.322\t15.3\t0.42\tWater (default)\tgeneric protein (default)\tHigh Lunatic Plate\n" +
        "Plate 1\tD6\t20250903P UF/DF pool 2-8oC 2w\tSample Group\t0\t216.024\t141.192\t141.07\t0.076\t15.3\t0.38\tWater (default)\tgeneric protein (default)\tHigh Lunatic Plate\n";

    private static ExtractionRuleSet Rule => ExtractionRule.Parse(BuiltInContent.ProteinRule);

    private static List<Dictionary<string, string>> Rows(ExtractionOutcome outcome) =>
        outcome.Fields.Single(f => f.FieldKey == "items")
            .Value.Deserialize<List<Dictionary<string, string>>>()!;

    [Fact]
    public void 应抽出实验信息与逐孔浓度明细()
    {
        var outcome = ExtractionEngine.Run(Rule, SampleLines);
        var rows = Rows(outcome);

        Assert.Equal(3, rows.Count);

        var first = rows[0];
        Assert.Equal("1", first["plate"]);
        Assert.Equal("A6", first["position"]);
        Assert.Equal("20250903P UF/DF pool 0h", first["sampleName"]);
        Assert.Equal("216.581", first["a280"]);
        Assert.Equal("141.556", first["concentration"]);
        Assert.Equal("141.048", first["average"]);
        Assert.Equal("0.322", first["rsd"]);

        Assert.Equal("QLS2409", outcome.Fields.Single(f => f.FieldKey == "experimentName").Value.GetString());
        Assert.Equal("15/10/2025 10:07:50", outcome.Fields.Single(f => f.FieldKey == "testDate").Value.GetString());
        Assert.Equal("401072", outcome.Fields.Single(f => f.FieldKey == "instrument").Value.GetString());
        Assert.Equal("wangyatao", outcome.Fields.Single(f => f.FieldKey == "operator").Value.GetString());
    }

    [Fact]
    public void Blank孔不应进入结果表()
    {
        var rows = Rows(ExtractionEngine.Run(Rule, SampleLines));

        Assert.DoesNotContain(rows, r => r["sampleName"] == "Blank");
        Assert.DoesNotContain(rows, r => r["a280"] == "N/A");
    }

    /// <summary>
    /// 样品名里带空格是常态（"20250903P UF/DF pool 0h"）。规则用 \t 而不是 \s+，
    /// 一旦有人把分隔符改成空白类，这条就会失败——这正是它存在的意义。
    /// </summary>
    [Fact]
    public void 样品名带空格不应被切错列()
    {
        var row = Rows(ExtractionEngine.Run(Rule, SampleLines))
            .Single(r => r["position"] == "D6");

        Assert.Equal("20250903P UF/DF pool 2-8oC 2w", row["sampleName"]);
        Assert.Equal("141.192", row["concentration"]);
    }

    [Fact]
    public void Excel读取器应把报表拍平成制表符分隔的行()
    {
        using var stream = new MemoryStream();
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.AddWorksheet("Report");
            sheet.Cell(1, 1).Value = "Experiment name";
            sheet.Cell(1, 2).Value = "QLS2409";
            sheet.Cell(2, 1).Value = "Date";
            sheet.Cell(2, 2).Value = new DateTime(2025, 10, 15, 10, 7, 50);
            sheet.Cell(3, 1).Value = "Plate 1";
            sheet.Cell(3, 2).Value = "A6";
            sheet.Cell(3, 3).Value = 141.048;
            workbook.SaveAs(stream);
        }

        var text = XlsxTextReader.ReadText(stream.ToArray());
        var lines = TextNormalizer.ToLines(text);

        Assert.Equal("Experiment name\tQLS2409", lines[0]);
        Assert.Equal("Date\t2025-10-15 10:07:50", lines[1]);
        // 数字用不变文化、不带千分位：否则规则会被本地化设置左右
        Assert.Equal("Plate 1\tA6\t141.048", lines[2]);
    }

    [Fact]
    public void 不支持的文件类型应给出可读原因()
    {
        var ex = Assert.Throws<InvalidDataException>(() =>
            ReportTextReader.ReadText([1, 2, 3], "report.doc"));

        Assert.Contains(".doc", ex.Message, StringComparison.Ordinal);
    }
}
