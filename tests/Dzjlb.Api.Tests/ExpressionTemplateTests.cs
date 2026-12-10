using System.Text.Json;
using Dzjlb.Core.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// 表达量记录模板（ProA-HPLC）：一个模板承载四个平台变体。
///
/// 两个新能力在这里验收：
/// 1. `visibleWhen` —— 选中哪个平台/参比品方式，只显示对应那段规程；
/// 2. 计算列（外标法）—— 表达量由峰面积比、参比浓度、稀释倍数与消光比算出。
/// </summary>
public class ExpressionTemplateTests
{
    private static FormDefinition Schema =>
        FormSchema.Validate(BuiltInContent.ExpressionTemplateSchema).Schema!;

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Fact]
    public void 模板应能通过校验()
    {
        var result = FormSchema.Validate(BuiltInContent.ExpressionTemplateSchema);

        Assert.True(result.IsValid, string.Join("；", result.Errors));
    }

    [Fact]
    public void 平台与参比品应通过条件显隐切换规程()
    {
        // 现场取字段：FieldIndex 会把混排块摊平成内嵌控件，块本身不在索引里
        var blocks = Schema.Sections.SelectMany(s => s.Fields).ToDictionary(f => f.Key);

        Assert.Equal("platform", blocks["instrumentP1"].VisibleWhen!.Field);
        Assert.Equal(new[] { "平台2" }, blocks["instrumentP2"].VisibleWhen!.Values);
        Assert.Equal(new[] { "平台1" }, blocks["gradientP1"].VisibleWhen!.Values);
        Assert.Equal(new[] { "已有参比品" }, blocks["step1Existing"].VisibleWhen!.Values);
        Assert.Equal(new[] { "需制备参比品" }, blocks["step1Prepare"].VisibleWhen!.Values);
    }

    [Fact]
    public void 表达量应为外标法计算列()
    {
        var expression = Schema.FieldIndex()["items"].Columns
            .Single(c => c.Key == "expression");

        Assert.True(expression.IsComputed);

        var computation = expression.Computation!;
        Assert.Equal("externalstandard", computation.Op);
        Assert.Equal("peakArea", computation.PeakArea);
        Assert.Equal("dilution", computation.Dilution);
        Assert.Equal("^Rf", computation.RefMatch);          // 参比品行以 Rf 开头
        Assert.Equal("refConcentration", computation.RefConcentrationField);
    }

    /// <summary>
    /// 隐藏的字段不参与必填校验：选平台 1 时，平台 2 才需要的 Lunatic 编号不能报必填，
    /// 否则用户面对一个看不见的"必填项"根本无从下手。
    /// </summary>
    [Fact]
    public void 隐藏平台的字段不应触发必填()
    {
        var data = Json("""
        {
          "platform": "平台1",
          "refMode": "已有参比品",
          "refConcentration": 7.895,
          "instrumentNo": "E2695-01",
          "refLot": "R2026-01",
          "items": [
            { "sampleName": "Rf.Std.7.895mg/ml", "peakArea": "1200", "dilution": "1" },
            { "sampleName": "项目1样品1", "peakArea": "600", "dilution": "1" }
          ]
        }
        """);

        var errors = RecordDataValidator.Validate(Schema, data, requireComplete: true);

        Assert.DoesNotContain(errors, e => e.Contains("Lunatic"));
        Assert.DoesNotContain(errors, e => e.Contains("参比品取样体积"));
    }

    [Fact]
    public void 切到平台2后才校验Lunatic编号()
    {
        var data = Json("""
        {
          "platform": "平台2",
          "refMode": "需制备参比品",
          "refConcentration": 7.895,
          "instrumentNo": "E2695-01",
          "items": [
            { "sampleName": "Rf.Std.7.895mg/ml", "peakArea": "1200", "dilution": "1" }
          ]
        }
        """);

        var errors = RecordDataValidator.Validate(Schema, data, requireComplete: true);

        Assert.Contains(errors, e => e.Contains("Lunatic 编号"));
    }

    /// <summary>计算列引用了不存在的列时必须报错，否则界面上只会显示一片空白。</summary>
    [Fact]
    public void 计算列引用不存在的列应被拒绝()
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
                  "columns": [
                    { "key": "area", "label": "峰面积", "type": "number" },
                    {
                      "key": "e", "label": "表达量", "type": "number",
                      "computed": {
                        "op": "externalstandard",
                        "peakArea": "noSuchColumn",
                        "refColumn": "area",
                        "refMatch": "^Rf",
                        "refConcentration": "c"
                      }
                    }
                  ]
                }
              ]
            }
          ]
        }
        """;

        var result = FormSchema.Validate(bad);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("noSuchColumn"));
    }
}
