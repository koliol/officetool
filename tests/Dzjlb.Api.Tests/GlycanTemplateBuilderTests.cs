using System.Text.Json;
using Dzjlb.Core.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// 按项目生成糖型模板：清单来自项目 SOP，合计成员按命名规则自动归类。
/// 这里用《糖型模板.docx》那 13 个糖型做基准，外加一份含 SA 的项目清单，
/// 校验"该项目的列与合计"确实随清单变化。
/// </summary>
public class GlycanTemplateBuilderTests
{
    private static readonly string[] BaseGlycans =
    [
        "G0-GlcNac", "G0F-GlcNac", "G0", "G0F", "Man5",
        "G1", "G1'", "G1F", "G1F'", "G2F", "G2FS1", "G2FS2",
    ];

    private static (string Label, List<string> Members)[] Totals(JsonElement table)
    {
        return table.GetProperty("columns").EnumerateArray()
            .Where(c => c.TryGetProperty("computed", out _))
            .Where(c => !c.GetProperty("label").GetString()!.Contains('修'))
            .Select(c => (
                c.GetProperty("label").GetString()!,
                c.GetProperty("computed").GetProperty("columns").EnumerateArray()
                    .Select(k => k.GetString()!).ToList()))
            .ToArray();
    }

    [Fact]
    public void 清单应生成样品列_糖型列_Others与合计()
    {
        var json = GlycanTemplateBuilder.BuildResultTableJson(BaseGlycans);
        using var doc = JsonDocument.Parse(json);
        var table = doc.RootElement;

        var labels = table.GetProperty("columns").EnumerateArray()
            .Select(c => c.GetProperty("label").GetString()!).ToList();

        Assert.Equal("样品", labels[0]);
        Assert.Contains("G2FS1", labels);
        Assert.Contains("Others", labels);
        Assert.Contains("总G糖", labels);
        Assert.Contains("总SA糖", labels);
        Assert.Contains("总G糖（修约）", labels);
    }

    [Fact]
    public void 合计成员应按命名规则归类()
    {
        var json = GlycanTemplateBuilder.BuildResultTableJson(BaseGlycans);
        using var doc = JsonDocument.Parse(json);
        var totals = Totals(doc.RootElement).ToDictionary(t => t.Label, t => t.Members);

        Assert.Equal(["man5"], totals["总Man糖"]);
        Assert.Equal(["g0glcnac", "g0", "man5", "g1", "g1p"], totals["总非F糖"]);

        // G2FS2 的 G2 与 S2 相等 -> 不计入总G糖；G2FS1 计入
        Assert.Equal(["g1", "g1p", "g1f", "g1fp", "g2f", "g2fs1"], totals["总G糖"]);
        Assert.Equal(["g2fs1", "g2fs2"], totals["总SA糖"]);
    }

    /// <summary>加入 SA 系列后，总SA糖的成员随之变化——这正是"按项目"的意义。</summary>
    [Fact]
    public void 含唾液酸的项目应生成对应的总SA糖成员()
    {
        var withSialic = BaseGlycans.Concat(["G1S1", "G2S1", "G2S2"]).ToArray();

        var json = GlycanTemplateBuilder.BuildResultTableJson(withSialic);
        using var doc = JsonDocument.Parse(json);
        var totals = Totals(doc.RootElement).ToDictionary(t => t.Label, t => t.Members);

        Assert.Equal(["g2fs1", "g2fs2", "g1s1", "g2s1", "g2s2"], totals["总SA糖"]);

        // G1S1 的 G1 与 S1 相等 -> 不计入总G糖；G2S1 的 G2≠S1 -> 计入
        Assert.Contains("g2s1", totals["总G糖"]);
        Assert.DoesNotContain("g1s1", totals["总G糖"]);
    }

    [Fact]
    public void 没有该类别糖型时不应生成空合计行()
    {
        var onlyFucosylated = new[] { "G0F", "G1F" };

        var json = GlycanTemplateBuilder.BuildResultTableJson(onlyFucosylated);
        using var doc = JsonDocument.Parse(json);
        var labels = doc.RootElement.GetProperty("columns").EnumerateArray()
            .Select(c => c.GetProperty("label").GetString()!).ToList();

        Assert.DoesNotContain("总Man糖", labels);
        Assert.DoesNotContain("总SA糖", labels);
        Assert.Contains("总G糖", labels);
    }

    [Fact]
    public void 列key冲突应报错而不是静默覆盖()
    {
        var bad = new[] { "G0F", "G0-F" };

        var ex = Assert.Throws<ArgumentException>(() => GlycanTemplateBuilder.BuildResultTableJson(bad));

        Assert.Contains("重复", ex.Message);
    }

    [Fact]
    public void 生成的表格应能被表单校验接受()
    {
        var table = GlycanTemplateBuilder.BuildResultTableJson(BaseGlycans);

        var schema = $$"""
        {
          "sections": [
            {
              "key": "r",
              "title": "结果",
              "fields": [ {{table}} ]
            }
          ]
        }
        """;

        var result = FormSchema.Validate(schema);

        Assert.True(result.IsValid, string.Join("；", result.Errors));
    }
}
