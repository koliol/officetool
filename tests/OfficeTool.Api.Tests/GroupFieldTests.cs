using System.Text.Json;
using OfficeTool.Core.Services;
using Xunit;

namespace OfficeTool.Api.Tests;

/// <summary>
/// 分组容器（type=group）：容器本身不存值，子字段的值写在记录顶层；
/// 只允许一层嵌套。
/// </summary>
public class GroupFieldTests
{
    private const string SchemaJson = """
    {
      "sections": [
        {
          "key": "s1",
          "title": "分区",
          "fields": [
            {
              "key": "extra",
              "label": "补充信息",
              "type": "group",
              "fields": [
                { "key": "remark", "label": "备注", "type": "textarea", "required": true },
                { "key": "grade", "label": "等级", "type": "select", "options": ["A", "B"] }
              ]
            },
            { "key": "sampleName", "label": "样品名称", "type": "text", "required": true }
          ]
        }
      ]
    }
    """;

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Fact]
    public void 分组子字段应摊平进字段索引()
    {
        var schema = FormSchema.Validate(SchemaJson).Schema!;
        var index = schema.FieldIndex();

        Assert.True(index.ContainsKey("remark"));
        Assert.True(index.ContainsKey("grade"));
        Assert.False(index.ContainsKey("extra"));   // 容器本身不是数据字段
    }

    [Fact]
    public void 子字段为空的分组应被拒绝()
    {
        const string json = """
        { "sections": [ { "key": "s1", "title": "分区", "fields": [ { "key": "g1", "label": "空分组", "type": "group", "fields": [] } ] } ] }
        """;

        var result = FormSchema.Validate(json);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("至少需要一个子字段"));
    }

    [Fact]
    public void 不允许分组再嵌套分组()
    {
        const string json = """
        {
          "sections": [
            {
              "key": "s1",
              "title": "分区",
              "fields": [
                {
                  "key": "outer",
                  "label": "外层",
                  "type": "group",
                  "fields": [
                    {
                      "key": "inner",
                      "label": "内层",
                      "type": "group",
                      "fields": [ { "key": "x", "label": "X", "type": "text" } ]
                    }
                  ]
                }
              ]
            }
          ]
        }
        """;

        var result = FormSchema.Validate(json);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("不能再嵌套分组"));
    }

    [Fact]
    public void 分组子字段的必填在提交时生效()
    {
        var schema = FormSchema.Validate(SchemaJson).Schema!;

        var draft = RecordDataValidator.Validate(
            schema,
            Json("""{ "sampleName": "样品" }"""),
            requireComplete: false);
        Assert.Empty(draft);

        var submit = RecordDataValidator.Validate(
            schema,
            Json("""{ "sampleName": "样品" }"""),
            requireComplete: true);
        Assert.Contains(submit, e => e.Contains("备注"));
    }

    [Fact]
    public void 分组子字段取非值应报错()
    {
        var schema = FormSchema.Validate(SchemaJson).Schema!;

        var errors = RecordDataValidator.Validate(
            schema,
            Json("""{ "sampleName": "样品", "remark": "正常", "grade": "C" }"""),
            requireComplete: true);

        Assert.Contains(errors, e => e.Contains("等级") && e.Contains("不在可选项内"));
    }
}
