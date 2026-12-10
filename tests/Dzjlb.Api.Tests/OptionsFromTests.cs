using Dzjlb.Core.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// 下拉字段的选项来源：可以写死，也可以声明「来自仪器台账」。
/// 台账来源是必须支持的——写死选项意味着每添一台仪器都要改所有模板。
/// </summary>
public class OptionsFromTests
{
    private static string Schema(string optionSource) => $$"""
    {
      "sections": [
        {
          "key": "s", "title": "x",
          "fields": [
            { "key": "instrumentNo", "label": "仪器编号", "type": "select", {{optionSource}} }
          ]
        }
      ]
    }
    """;

    [Fact]
    public void 只有optionsFrom没有写死选项也应通过校验()
    {
        var result = FormSchema.Validate(Schema("\"optionsFrom\": \"instruments.no\""));

        Assert.True(result.IsValid, string.Join("；", result.Errors));
        Assert.Equal("instruments.no", result.Schema!.FieldIndex()["instrumentNo"].OptionsFrom);
    }

    [Fact]
    public void 既无options也无optionsFrom应报错()
    {
        var result = FormSchema.Validate(Schema("\"placeholder\": \"x\""));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("options") && e.Contains("optionsFrom"));
    }

    [Fact]
    public void 不支持的台账来源应报错而不是静默忽略()
    {
        var result = FormSchema.Validate(Schema("\"optionsFrom\": \"projects.names\""));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("optionsFrom"));
    }

    [Fact]
    public void 写死选项仍然可用()
    {
        var result = FormSchema.Validate(Schema("\"options\": [\"A\", \"B\"]"));

        Assert.True(result.IsValid, string.Join("；", result.Errors));
    }
}
