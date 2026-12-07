using System.Text.Json;
using OfficeTool.Core.Services;
using Xunit;

namespace OfficeTool.Api.Tests;

/// <summary>
/// 混合块（type=mixed）：一段文字 + 内嵌控件。
/// 文字里的 {{key}} 是控件占位；控件值写在记录顶层，块本身不存值；
/// 只允许一层（混合块里不能再放混合块）。
/// </summary>
public class MixedBlockTests
{
    private const string SchemaJson = """
    {
      "sections": [
        {
          "key": "s1",
          "title": "分区",
          "fields": [
            {
              "key": "statement",
              "label": "检验说明",
              "type": "mixed",
              "content": "本次检验依据 {{method}} 方法完成，结论 {{conclusion}}，操作人 {{operator}}。",
              "fields": [
                {
                  "key": "method",
                  "label": "检验方法",
                  "type": "select",
                  "options": ["光阻法", "显微计数法"]
                },
                { "key": "conclusion", "label": "结论", "type": "checkbox" },
                { "key": "operator", "label": "操作人", "type": "text", "required": true }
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
    public void 混合块内容与内嵌控件应被解析()
    {
        var schema = FormSchema.Validate(SchemaJson).Schema!;
        var block = schema.Sections[0].Fields[0];

        Assert.True(block.IsMixed);
        Assert.Contains("{{method}}", block.Content);
        Assert.Equal(3, block.Fields.Count);
    }

    [Fact]
    public void 内嵌控件应摊平进字段索引()
    {
        var index = FormSchema.Validate(SchemaJson).Schema!.FieldIndex();

        Assert.True(index.ContainsKey("method"));
        Assert.True(index.ContainsKey("conclusion"));
        Assert.True(index.ContainsKey("operator"));
        Assert.False(index.ContainsKey("statement"));   // 混合块本身不是数据字段
    }

    [Fact]
    public void 没有内嵌控件的混合块应被拒绝()
    {
        const string json = """
        {
          "sections": [
            {
              "key": "s1",
              "title": "分区",
              "fields": [
                { "key": "m1", "label": "空块", "type": "mixed", "content": "只有文字", "fields": [] }
              ]
            }
          ]
        }
        """;

        var result = FormSchema.Validate(json);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("至少需要一个内嵌控件"));
    }

    [Fact]
    public void 不允许混合块再嵌套混合块()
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
                  "type": "mixed",
                  "content": "{{inner}}",
                  "fields": [
                    {
                      "key": "inner",
                      "label": "内层",
                      "type": "mixed",
                      "content": "{{x}}",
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
        Assert.Contains(result.Errors, e => e.Contains("不能再嵌套混合块"));
    }

    [Fact]
    public void 内嵌控件的必填在提交时生效()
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
        Assert.Contains(submit, e => e.Contains("操作人"));
    }

    [Fact]
    public void 内嵌控件取值非法应报错()
    {
        var schema = FormSchema.Validate(SchemaJson).Schema!;

        var errors = RecordDataValidator.Validate(
            schema,
            Json("""{ "sampleName": "样品", "method": "不存在的办法", "conclusion": true, "operator": "张三" }"""),
            requireComplete: true);

        Assert.Contains(errors, e => e.Contains("检验方法") && e.Contains("不在可选项内"));
    }
}
