using System.Text.Json;
using Dzjlb.Core.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// 记录数据的服务端校验。草稿与提交两种严格程度是 ELN 的关键差别：
/// 中途必须能保存半成品，提交则必须齐全。
/// </summary>
public class RecordDataValidatorTests
{
    /// <summary>
    /// 校验器语义的夹具：刻意不引用内置模板。
    /// 内置模板会随业务模板改版（v1→v2 就把字段全换了），而这些用例考的是
    /// 「必填、类型、选项、行数」这些校验规则本身，不该被模板改版牵连。
    /// </summary>
    private const string ProductSchemaJson = """
    {
      "title": "校验夹具",
      "sections": [
        {
          "key": "basic",
          "title": "基本信息",
          "fields": [
            { "key": "productName", "label": "样品名称", "type": "text", "required": true },
            { "key": "batchNo", "label": "批号", "type": "text", "required": true },
            { "key": "specification", "label": "规格", "type": "text" },
            { "key": "testDate", "label": "检验日期", "type": "date", "required": true },
            { "key": "instrumentNo", "label": "仪器编号", "type": "text" },
            { "key": "method", "label": "检验方法", "type": "select", "required": true, "options": [ "显微计数法", "光阻法" ] }
          ]
        },
        {
          "key": "results",
          "title": "测定结果",
          "fields": [
            {
              "key": "items",
              "label": "逐样品测定结果",
              "type": "table",
              "required": true,
              "minRows": 1,
              "columns": [
                { "key": "sampleNo", "label": "样品编号", "type": "text" },
                { "key": "ge10", "label": "≥10μm", "type": "number" },
                { "key": "ge25", "label": "≥25μm", "type": "number" },
                { "key": "conclusion", "label": "单项结论", "type": "select", "options": [ "符合", "不符合" ] }
              ]
            }
          ]
        },
        {
          "key": "conclusion",
          "title": "结论与签署",
          "fields": [
            { "key": "result", "label": "总体结论", "type": "select", "required": true, "options": [ "符合规定", "不符合规定" ] },
            { "key": "analyst", "label": "检验人", "type": "text" },
            { "key": "reviewer", "label": "复核人", "type": "text" },
            { "key": "remark", "label": "备注", "type": "textarea" }
          ]
        }
      ]
    }
    """;

    private static FormDefinition Schema =>
        FormSchema.Validate(ProductSchemaJson).Schema!;

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Fact]
    public void 空数据在草稿状态应放行()
    {
        Assert.Empty(RecordDataValidator.Validate(Schema, Json("{}"), requireComplete: false));
    }

    [Fact]
    public void 空数据在提交时应指出缺哪些必填项()
    {
        var errors = RecordDataValidator.Validate(Schema, Json("{}"), requireComplete: true);

        Assert.Contains(errors, e => e.Contains("样品名称"));
        Assert.Contains(errors, e => e.Contains("批号"));
        Assert.Contains(errors, e => e.Contains("检验日期"));
        Assert.Contains(errors, e => e.Contains("检验方法"));
        Assert.Contains(errors, e => e.Contains("逐样品测定结果"));
        Assert.Contains(errors, e => e.Contains("总体结论"));
    }

    [Fact]
    public void 下拉值不在选项内应报错()
    {
        var errors = RecordDataValidator.Validate(
            Schema,
            Json("""{ "method": "目测法" }"""),
            requireComplete: false);

        Assert.Contains(errors, e => e.Contains("检验方法") && e.Contains("目测法"));
    }

    [Fact]
    public void 数字列填了非数字应报错()
    {
        var errors = RecordDataValidator.Validate(
            Schema,
            Json("""{ "items": [ { "sampleNo": "1", "ge10": "十二", "ge25": "3" } ] }"""),
            requireComplete: false);

        Assert.Contains(errors, e => e.Contains("≥10μm") && e.Contains("数字"));
    }

    [Fact]
    public void 数字以字符串形式提交应被接受()
    {
        // 表单原生 input 拿到的就是字符串，前端不做转换也必须能存
        var errors = RecordDataValidator.Validate(
            Schema,
            Json("""{ "items": [ { "sampleNo": "1", "ge10": "12", "ge25": "3.5" } ] }"""),
            requireComplete: false);

        Assert.Empty(errors);
    }

    [Fact]
    public void 提交时表格行数不足应报错()
    {
        var errors = RecordDataValidator.Validate(
            Schema,
            Json("""{ "items": [] }"""),
            requireComplete: true);

        Assert.Contains(errors, e => e.Contains("逐样品测定结果"));
    }

    [Fact]
    public void 日期格式非法应报错()
    {
        var errors = RecordDataValidator.Validate(
            Schema,
            Json("""{ "testDate": "二〇二六年" }"""),
            requireComplete: false);

        Assert.Contains(errors, e => e.Contains("检验日期"));
    }

    [Fact]
    public void 填写完整的记录应通过提交校验()
    {
        const string data = """
        {
          "productName": "注射用头孢曲松钠",
          "batchNo": "20260901",
          "testDate": "2026-11-06",
          "method": "光阻法",
          "items": [ { "sampleNo": "1", "ge10": "12", "ge25": "3", "conclusion": "符合" } ],
          "result": "符合规定"
        }
        """;

        Assert.Empty(RecordDataValidator.Validate(Schema, Json(data), requireComplete: true));
    }
}

/// <summary>
/// 多选下拉（select + multiple）。
/// 值是数组，每一项都必须在 options 内；空数组视为"没填"，
/// 提交时若必填则报缺项 —— 与单选的空串语义一致。
/// </summary>
public class MultiSelectValidatorTests
{
    private const string SchemaJson = """
    {
      "sections": [
        {
          "key": "basic",
          "title": "基本信息",
          "fields": [
            {
              "key": "tags",
              "label": "检测类别",
              "type": "select",
              "multiple": true,
              "required": true,
              "options": ["出厂检验", "型式检验", "委托检验"]
            },
            { "key": "name", "label": "样品名称", "type": "text", "required": true }
          ]
        }
      ]
    }
    """;

    private static FormDefinition Schema => FormSchema.Validate(SchemaJson).Schema!;

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Fact]
    public void 多选合法取值应通过()
    {
        const string data = """
        { "tags": ["出厂检验", "型式检验"], "name": "样品" }
        """;

        Assert.Empty(RecordDataValidator.Validate(Schema, Json(data), requireComplete: true));
    }

    [Fact]
    public void 多选里混入非法项应报错()
    {
        const string data = """
        { "tags": ["出厂检验", "不存在的选项"], "name": "样品" }
        """;

        var errors = RecordDataValidator.Validate(Schema, Json(data), requireComplete: true);
        Assert.Contains(errors, e => e.Contains("不存在的选项"));
    }

    [Fact]
    public void 多选必填但为空数组提交应报缺项()
    {
        const string data = """
        { "tags": [], "name": "样品" }
        """;

        var errors = RecordDataValidator.Validate(Schema, Json(data), requireComplete: true);
        Assert.Contains(errors, e => e.Contains("检测类别"));
    }

    [Fact]
    public void multiple标志应从原始schema解析出来()
    {
        var field = Schema.FieldIndex()["tags"];
        Assert.True(field.Multiple);

        var single = FormSchema.Validate(BuiltInContent.InsolubleParticlesTemplateSchema).Schema!
            .FieldIndex()["method"];
        Assert.False(single.Multiple);
    }
}
