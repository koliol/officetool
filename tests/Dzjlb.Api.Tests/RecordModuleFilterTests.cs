using Dzjlb.Core.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// 记录级模块开关：裁剪的是**记录的结构快照**，模板不动。
/// </summary>
public class RecordModuleFilterTests
{
    private const string Schema = """
    {
      "title": "示例",
      "sections": [
        { "key": "procedure", "title": "方法与过程", "fields": [] },
        { "key": "suitability", "title": "系统适用性", "fields": [] },
        { "key": "result", "title": "结果", "fields": [] }
      ]
    }
    """;

    [Fact]
    public void 空启用集表示全部启用_结构不变()
    {
        Assert.Equal(Schema, RecordModuleFilter.Apply(Schema, []));
        Assert.Equal(Schema, RecordModuleFilter.Apply(Schema, null));
    }

    [Fact]
    public void 按启用集裁剪_保留顺序()
    {
        var json = RecordModuleFilter.Apply(Schema, ["result", "procedure"]);
        var modules = RecordModuleFilter.Modules(json);

        Assert.Equal(["procedure", "result"], modules.Select(m => m.Key));
    }

    [Fact]
    public void 模块名大小写不敏感()
    {
        var json = RecordModuleFilter.Apply(Schema, ["SUITABILITY"]);
        var modules = RecordModuleFilter.Modules(json);

        Assert.Equal(["suitability"], modules.Select(m => m.Key));
    }

    /// <summary>
    /// 启用集与模板完全对不上（配置写错 / 模板改版）时保留原结构：
    /// 返回空表会让人以为记录坏了，保留原结构至少数据还在。
    /// </summary>
    [Fact]
    public void 启用集全部无效时保留原结构()
    {
        Assert.Equal(Schema, RecordModuleFilter.Apply(Schema, ["no_such_module"]));
    }

    [Fact]
    public void 坏JSON原样返回而不是抛异常()
    {
        Assert.Equal("{ not json", RecordModuleFilter.Apply("{ not json", ["result"]));
    }

    [Fact]
    public void 能列出模板里的模块供勾选()
    {
        var modules = RecordModuleFilter.Modules(Schema);

        Assert.Equal(3, modules.Count);
        Assert.Equal("系统适用性", modules[1].Title);
    }
}
