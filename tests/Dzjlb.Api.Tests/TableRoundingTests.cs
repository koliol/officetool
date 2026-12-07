using Dzjlb.Core.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// 计算行的修约口径（单向修约 / 四舍六入五成双）。
///
/// 修约本身在前端渲染时计算（结果不落库），这里只验证**模板能不能正确表达**：
/// 口径写错必须在保存模板时就被拒绝，否则打印出来的是一个没人知道含义的数字。
/// </summary>
public class TableRoundingTests
{
    private const string SchemaWith = """
    {
      "sections": [ { "key": "s", "title": "分区", "fields": [
        { "key": "t", "label": "表", "type": "table",
          "columns": [ { "key": "a", "label": "A", "type": "number" } ],
          "computedRows": [
            { "label": "RSD 单向修约(%)", "op": "rsd", "columns": ["a"], "rounding": "up", "decimals": 2 }
          ] } ] } ]
    }
    """;

    [Fact]
    public void 单向修约口径与小位数应被解析()
    {
        var schema = FormSchema.Validate(SchemaWith).Schema!;
        var row = Assert.Single(schema.FieldIndex()["t"].Computed);

        Assert.Equal("up", row.Rounding);
        Assert.Equal(2, row.Decimals);
    }

    [Fact]
    public void 未写修约时默认为不修约且小位数自动()
    {
        const string json = """
        {
          "sections": [ { "key": "s", "title": "分区", "fields": [
            { "key": "t", "label": "表", "type": "table",
              "columns": [ { "key": "a", "label": "A", "type": "number" } ],
              "computedRows": [ { "label": "平均值", "op": "avg", "columns": ["a"] } ] } ] } ]
        }
        """;

        var row = Assert.Single(FormSchema.Validate(json).Schema!.FieldIndex()["t"].Computed);

        Assert.Equal("none", row.Rounding);
        Assert.Equal(-1, row.Decimals);
    }

    [Fact]
    public void 修约口径不在白名单内应被拒绝()
    {
        const string json = """
        {
          "sections": [ { "key": "s", "title": "分区", "fields": [
            { "key": "t", "label": "表", "type": "table",
              "columns": [ { "key": "a", "label": "A", "type": "number" } ],
              "computedRows": [
                { "label": "平均值", "op": "avg", "columns": ["a"], "rounding": "banker" }
              ] } ] } ]
        }
        """;

        var result = FormSchema.Validate(json);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("banker"));
    }

    [Fact]
    public void 小位数超出范围应被拒绝()
    {
        const string json = """
        {
          "sections": [ { "key": "s", "title": "分区", "fields": [
            { "key": "t", "label": "表", "type": "table",
              "columns": [ { "key": "a", "label": "A", "type": "number" } ],
              "computedRows": [
                { "label": "平均值", "op": "avg", "columns": ["a"], "decimals": 9 }
              ] } ] } ]
        }
        """;

        var result = FormSchema.Validate(json);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("decimals"));
    }
}
