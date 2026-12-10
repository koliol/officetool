using Dzjlb.Core.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// 规则四维匹配：项目 / 检项 / 仪器 / 报告类型。
/// 打分依据"维度命中数"，不是创建顺序——顺序不可解释，命中数可以。
/// </summary>
public class RuleScopeMatcherTests
{
    private static RuleCandidate C(string code, RuleScope scope, int priority = 0) => new(code, scope, priority);

    [Fact]
    public void 空范围是通配_任何上下文都能命中()
    {
        var result = RuleScopeMatcher.Match(
            [C("platform", RuleScope.Empty)],
            new RuleScope(ProjectCode: "QL2637", ItemCode: "n_glycan"));

        Assert.Equal("platform", result.Best?.Code);
        Assert.Empty(result.Ties);
    }

    [Fact]
    public void 维度更多的规则优先()
    {
        var result = RuleScopeMatcher.Match(
        [
            C("platform", RuleScope.Empty),
            C("project", new RuleScope(ProjectCode: "QL2637")),
            C("project_item", new RuleScope(ProjectCode: "QL2637", ItemCode: "n_glycan")),
        ],
        new RuleScope(ProjectCode: "QL2637", ItemCode: "n_glycan"));

        Assert.Equal("project_item", result.Best?.Code);
        Assert.Equal(3, result.Matched.Count);
    }

    [Fact]
    public void 上下文缺少维度时_更具体的规则不得命中()
    {
        // 上下文没说项目，项目规则就不该命中——否则等于放宽了条件
        var result = RuleScopeMatcher.Match(
            [C("project", new RuleScope(ProjectCode: "QL2637")), C("platform", RuleScope.Empty)],
            new RuleScope(ItemCode: "n_glycan"));

        Assert.Equal("platform", result.Best?.Code);
        Assert.Single(result.Matched);
    }

    [Fact]
    public void 同维度数时按优先级取高者()
    {
        var result = RuleScopeMatcher.Match(
        [
            C("low", new RuleScope(ProjectCode: "QL2637"), priority: 10),
            C("high", new RuleScope(ProjectCode: "QL2637"), priority: 200),
        ],
        new RuleScope(ProjectCode: "QL2637"));

        Assert.Equal("high", result.Best?.Code);
    }

    [Fact]
    public void 维度与优先级都相同时并列_交给用户选()
    {
        var result = RuleScopeMatcher.Match(
        [
            C("a", new RuleScope(ProjectCode: "QL2637"), priority: 100),
            C("b", new RuleScope(ProjectCode: "QL2637"), priority: 100),
        ],
        new RuleScope(ProjectCode: "QL2637"));

        Assert.Null(result.Best);
        Assert.Equal(2, result.Ties.Count);
        Assert.Equal(["a", "b"], result.Ties.Select(t => t.Code).OrderBy(c => c));
    }

    [Fact]
    public void 没有规则命中时返回空而不是抛异常()
    {
        var result = RuleScopeMatcher.Match(
            [C("other", new RuleScope(ProjectCode: "QL9999"))],
            new RuleScope(ProjectCode: "QL2637"));

        Assert.Null(result.Best);
        Assert.Empty(result.Matched);
    }

    [Fact]
    public void 维度比较忽略大小写与首尾空白()
    {
        var result = RuleScopeMatcher.Match(
            [C("r", new RuleScope(ReportKind: " Empower_Peak "))],
            new RuleScope(ReportKind: "empower_peak"));

        Assert.Equal("r", result.Best?.Code);
    }
}
