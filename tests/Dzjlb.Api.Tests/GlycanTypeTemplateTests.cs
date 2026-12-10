using Dzjlb.Core.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// 糖型分析记录模板（依据《糖型模板.docx》）。
///
/// 结构与纸质记录**转置**：一行一个样品、糖型做成列。
/// 原因是"一次可能做非常多样品"——固定样品列会在第 4 个样品起就用不了，
/// 而样品的数量是业务上唯一真正不受限的维度。
///
/// 派生合计的口径来自 SOP 5.1（显式列出成员，可在模板里审核）。
/// </summary>
public class GlycanTypeTemplateTests
{
    private static FormDefinition Schema =>
        FormSchema.Validate(BuiltInContent.GlycanTypeTemplateSchema).Schema!;

    [Fact]
    public void 模板应能通过校验()
    {
        var result = FormSchema.Validate(BuiltInContent.GlycanTypeTemplateSchema);

        Assert.True(result.IsValid, string.Join("；", result.Errors));
        Assert.NotNull(result.Schema);
    }

    [Fact]
    public void 结果表应一行一个样品_样品数不限()
    {
        var items = Schema.FieldIndex()["items"];

        // 自由行 = 用户可无限加样品
        Assert.False(items.HasFixedRows);
        Assert.Equal("sampleName", items.Columns[0].Key);

        // 13 个糖型 + 4 个合计 + 4 个修约
        Assert.Equal(22, items.Columns.Count);
    }

    [Fact]
    public void 四个派生合计的成员必须与SOP口径一致()
    {
        var computed = Schema.FieldIndex()["items"].Columns
            .Where(c => c.Computation is not null)
            .ToDictionary(c => c.Label, c => c.Computation!.SumColumns ?? []);

        Assert.Equal(new[] { "man5" }, computed["总Man糖"]);
        Assert.Equal(new[] { "g0GlcNac", "g0", "man5", "g1", "g1p" }, computed["总非F糖"]);
        Assert.Equal(new[] { "g1", "g1p", "g1f", "g1fp", "g2f", "g2fs1" }, computed["总G糖"]);
        Assert.Equal(new[] { "g2fs1", "g2fs2" }, computed["总SA糖"]);
    }

    /// <summary>
    /// 用《糖型模板.docx》里的那组结果值验算：口径对了，三行必须落在 3.418 / 7.839 / 16.720。
    /// G2FS2 有没有算进总G糖，结果差 0.101 —— 这种错在界面上看不出来，只能靠断言。
    /// </summary>
    [Fact]
    public void 用模板示例值验算派生合计()
    {
        var values = new Dictionary<string, decimal>
        {
            ["g0GlcNac"] = 0.603m,
            ["g0fGlcNac"] = 1.174m,
            ["g0"] = 3.082m,
            ["g0f"] = 72.851m,
            ["man5"] = 3.418m,
            ["g1"] = 0.525m,
            ["g1p"] = 0.210m,
            ["g1f"] = 10.543m,
            ["g1fp"] = 4.156m,
            ["g2f"] = 1.074m,
            ["g2fs1"] = 0.211m,
            ["g2fs2"] = 0.102m,
            ["others"] = 2.048m,
        };

        var computed = Schema.FieldIndex()["items"].Columns
            .Where(c => c.Computation is not null && !c.Label.Contains("修约", StringComparison.Ordinal))
            .ToDictionary(c => c.Label, c => c.Computation!.SumColumns!.Sum(k => values[k]));

        Assert.Equal(3.418m, computed["总Man糖"]);
        Assert.Equal(7.838m, computed["总非F糖"]);
        Assert.Equal(16.719m, computed["总G糖"]);      // 含 G2FS1、不含 G2FS2
        Assert.Equal(0.313m, computed["总SA糖"]);
    }

    [Fact]
    public void 系统适用性表应为固定三针并带平均值与RSD()
    {
        var suitability = Schema.FieldIndex()["suitabilityItems"];

        Assert.Equal(3, suitability.Rows.Count);
        Assert.Equal(
            new[] { "平均值", "RSD(%)", "RSD 修约(%)" },
            suitability.Computed.Select(c => c.Label).ToArray());
    }

    /// <summary>sumrows 只能用在固定行表格上，且引用的行必须真实存在。</summary>
    [Fact]
    public void 非法sumrows应被拒绝()
    {
        var bad = """
        {
          "sections": [
            {
              "key": "s1",
              "title": "x",
              "fields": [
                {
                  "key": "t",
                  "label": "表",
                  "type": "table",
                  "rowLabels": ["A", "B"],
                  "columns": [ { "key": "v", "label": "值", "type": "number" } ],
                  "computedRows": [ { "label": "合计", "op": "sumrows", "rows": ["A", "Z"] } ]
                }
              ]
            }
          ]
        }
        """;

        var result = FormSchema.Validate(bad);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("不存在的行") && e.Contains("Z"));
    }
}
