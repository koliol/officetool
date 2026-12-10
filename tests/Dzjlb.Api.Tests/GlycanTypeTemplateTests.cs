using Dzjlb.Core.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// 糖型分析记录模板（依据《糖型模板.docx》）。
///
/// 派生合计的口径来自 SOP 5.1：
/// 总非F糖＝不含 F 的糖型（允许与其他合计重复计数）；总G糖＝G 后数字 ≥1 且 ≠ S 后数字；
/// 总Man糖＝除 Man3 外的 Man 糖；总SA糖＝含 S 的糖型。
/// 模板用 sumrows 显式列出成员，测试就把"成员集合"钉住——
/// 改成员就是改受监管的计算口径，必须让测试失败一次。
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
    public void 结果表应为固定糖型行_样品横排()
    {
        var items = Schema.FieldIndex()["items"];

        Assert.True(items.HasFixedRows);
        Assert.Equal(13, items.Rows.Count);
        Assert.Contains("G0F", items.Rows);
        Assert.Contains("Others", items.Rows);

        // 样品横排：三列可空，标签固定
        Assert.Equal(3, items.Columns.Count);
        Assert.Equal("s1", items.Columns[0].Key);
    }

    [Fact]
    public void 四个派生合计的成员必须与SOP口径一致()
    {
        var computed = Schema.FieldIndex()["items"].Computed
            .ToDictionary(c => c.Label, c => c.Rows ?? []);

        Assert.Equal(new[] { "Man5" }, computed["总Man糖"]);
        Assert.Equal(new[] { "G0-GlcNac", "G0", "Man5", "G1", "G1'" }, computed["总非F糖"]);
        Assert.Equal(new[] { "G1", "G1'", "G1F", "G1F'", "G2F", "G2FS1" }, computed["总G糖"]);
        Assert.Equal(new[] { "G2FS1", "G2FS2" }, computed["总SA糖"]);
    }

    /// <summary>
    /// 用《糖型模板.docx》里的那组结果值验算：口径对了，三行必须分别落在 3.418 / 7.839 / 16.720。
    /// 这比"配置里写了什么"更能证明口径本身没错——G2FS2 有没有算进总G糖，结果差 0.101。
    /// </summary>
    [Fact]
    public void 用模板示例值验算派生合计()
    {
        var values = new Dictionary<string, decimal>
        {
            ["G0-GlcNac"] = 0.603m,
            ["G0F-GlcNac"] = 1.174m,
            ["G0"] = 3.082m,
            ["G0F"] = 72.851m,
            ["Man5"] = 3.418m,
            ["G1"] = 0.525m,
            ["G1'"] = 0.210m,
            ["G1F"] = 10.543m,
            ["G1F'"] = 4.156m,
            ["G2F"] = 1.074m,
            ["G2FS1"] = 0.211m,
            ["G2FS2"] = 0.102m,
            ["Others"] = 2.048m,
        };

        var computed = Schema.FieldIndex()["items"].Computed
            .Where(c => !c.Label.Contains("修约", StringComparison.Ordinal))
            .ToDictionary(c => c.Label, c => c.Rows!.Sum(r => values[r]));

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
