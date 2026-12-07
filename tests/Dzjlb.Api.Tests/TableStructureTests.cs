using System.Text.Json;
using Dzjlb.Core.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// 表格结构升级：两级表头、固定行标签、自动计算行。
///
/// 驱动这些改动的真实版式是 SEC 系统适用性表：
/// 表头「单体峰保留时间 / 单体峰(%) / 理论板数 / 拖尾因子」下面固定 3 行进针数据，
/// 再跟「平均值 / RSD(%) / RSD 单向修约(%)」三行；第二个表是
/// 「HMWs(%) / 单体(%) / LMWs(%)」两组并列（修约前 / 修约后）。
/// 旧模型只有扁平列 + 自由行，这种表根本表达不出来。
/// </summary>
public class TableStructureTests
{
    private const string SecSchema = """
    {
      "sections": [
        {
          "key": "result",
          "title": "结果及结论",
          "fields": [
            {
              "key": "systemSuitability",
              "label": "系统适用性",
              "type": "table",
              "rowLabels": ["1", "2", "3", "平均值", "RSD(%)", "RSD 单向修约(%)"],
              "columns": [
                { "key": "injection", "label": "质控样品进针数", "type": "text", "group": "" },
                { "key": "retention", "label": "单体峰保留时间", "type": "number", "group": "" },
                { "key": "monomerPct", "label": "单体峰(%)", "type": "number", "group": "" },
                { "key": "plates", "label": "理论板数", "type": "number", "group": "" },
                { "key": "tailing", "label": "拖尾因子", "type": "number", "group": "" }
              ],
              "computedRows": [
                { "label": "RSD(%)", "op": "rsd", "columns": ["retention", "monomerPct"] }
              ]
            },
            {
              "key": "samples",
              "label": "样品结果",
              "type": "table",
              "columns": [
                { "key": "name", "label": "样品名", "type": "text", "group": "" },
                { "key": "hmws1", "label": "HMWs(%)", "type": "number", "group": "修约前" },
                { "key": "monomer1", "label": "单体(%)", "type": "number", "group": "修约前" },
                { "key": "lmws1", "label": "LMWs(%)", "type": "number", "group": "修约前" },
                { "key": "hmws2", "label": "HMWs(%)", "type": "number", "group": "修约后" },
                { "key": "monomer2", "label": "单体(%)", "type": "number", "group": "修约后" },
                { "key": "lmws2", "label": "LMWs(%)", "type": "number", "group": "修约后" }
              ]
            }
          ]
        }
      ]
    }
    """;

    private static FormDefinition Schema => FormSchema.Validate(SecSchema).Schema!;

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Fact]
    public void 固定行与计算行应被解析出来()
    {
        var field = Schema.FieldIndex()["systemSuitability"];

        Assert.True(field.HasFixedRows);
        Assert.Equal(6, field.Rows.Count);
        Assert.Equal("RSD 单向修约(%)", field.Rows[5]);

        var computed = Assert.Single(field.Computed);
        Assert.Equal("rsd", computed.Op);
        Assert.Equal(2, computed.Columns.Count);
    }

    [Fact]
    public void 列的分组应被解析出来且原样保留顺序()
    {
        var field = Schema.FieldIndex()["samples"];

        Assert.False(field.HasFixedRows);
        Assert.Equal("修约前", field.Columns[1].Group);
        Assert.Equal("修约后", field.Columns[4].Group);
        Assert.Equal("", field.Columns[0].Group);
    }

    [Fact]
    public void 计算行引用不存在的列应被拒绝()
    {
        const string json = """
        {
          "sections": [ { "key": "s", "title": "分区", "fields": [
            { "key": "t", "label": "表", "type": "table",
              "columns": [ { "key": "a", "label": "A", "type": "number" } ],
              "computedRows": [ { "label": "平均值", "op": "avg", "columns": ["nope"] } ] } ] } ]
        }
        """;

        var result = FormSchema.Validate(json);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("nope"));
    }

    [Fact]
    public void 计算行口径必须在白名单内()
    {
        const string json = """
        {
          "sections": [ { "key": "s", "title": "分区", "fields": [
            { "key": "t", "label": "表", "type": "table",
              "columns": [ { "key": "a", "label": "A", "type": "number" } ],
              "computedRows": [ { "label": "标准差", "op": "stdev", "columns": ["a"] } ] } ] } ]
        }
        """;

        var result = FormSchema.Validate(json);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("stdev"));
    }

    [Fact]
    public void 固定行表格提交时行数必须对齐()
    {
        var schema = Schema;

        // 少了三行（只填 1、2 两行）
        var shortData = Json("""
        { "systemSuitability": [ {"injection":"1","retention":"2.5"}, {"injection":"2","retention":"2.6"} ], "samples": [] }
        """);

        var errors = RecordDataValidator.Validate(schema, shortData, requireComplete: true);
        Assert.Contains(errors, e => e.Contains("应有 6 行"));
    }

    [Fact]
    public void 固定行表格按行标签行数填满即可通过()
    {
        var schema = Schema;

        var rows = string.Join(",", Enumerable.Range(1, 3)
            .Select(i => $$"""{"injection":"{{i}}","retention":"2.5{{i}}","monomerPct":"99.1","plates":"12000","tailing":"1.1"}"""));

        var data = Json($$"""
        { "systemSuitability": [ {{rows}} ], "samples": [] }
        """);

        var errors = RecordDataValidator.Validate(schema, data, requireComplete: false);
        Assert.Empty(errors);
    }
}
