namespace Dzjlb.Core.Services;

/// <summary>提取规则的适用范围。留空的维度表示「不限制」。</summary>
public sealed record RuleScope(
    string? ProjectCode = null,
    string? ItemCode = null,
    string? InstrumentKind = null,
    string? ReportKind = null)
{
    public static readonly RuleScope Empty = new();

    /// <summary>非空维度数：越多越具体。</summary>
    public int Specificity => new[] { ProjectCode, ItemCode, InstrumentKind, ReportKind }
        .Count(v => !string.IsNullOrWhiteSpace(v));
}

/// <summary>待选规则：编码 + 适用范围 + 优先级。</summary>
public sealed record RuleCandidate(string Code, RuleScope Scope, int Priority = 0);

/// <summary>匹配结果。Ties 非空表示"并列，需用户选一次"。</summary>
public sealed record RuleMatchResult(
    RuleCandidate? Best,
    IReadOnlyList<RuleCandidate> Ties,
    IReadOnlyList<RuleCandidate> Matched);

/// <summary>
/// 按四维适用范围挑规则。
///
/// 为什么要打分而不是"先建先用"：同一份结果常常有多条规则能解析（平台规则 + 项目规则），
/// 谁是"更具体的那条"必须能解释——维度命中数可解释，创建时间不可解释。
///
/// 并列时不静默取第一条：选错规则的效果是"数据填进去了，但填错地方"，
/// 界面上完全看不出来，只能靠人事后发现。所以返回 Ties 交给用户选一次。
/// </summary>
public static class RuleScopeMatcher
{
    public static RuleMatchResult Match(IEnumerable<RuleCandidate> candidates, RuleScope context)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(context);

        var matched = candidates
            .Where(c => Matches(c.Scope, context))
            .OrderByDescending(c => c.Scope.Specificity)
            .ThenByDescending(c => c.Priority)
            .ToList();

        if (matched.Count == 0)
        {
            return new RuleMatchResult(null, [], []);
        }

        var best = matched[0];
        var ties = matched
            .Where(c => c.Scope.Specificity == best.Scope.Specificity && c.Priority == best.Priority)
            .ToList();

        return ties.Count > 1
            ? new RuleMatchResult(null, ties, matched)
            : new RuleMatchResult(best, [], matched);
    }

    /// <summary>
    /// 逐维匹配：规则里写了的维度必须与上下文一致；上下文缺该维度时视为不匹配
    /// （不能因为"用户没说项目"就让项目规则命中——那等于放宽了条件）。
    /// </summary>
    private static bool Matches(RuleScope scope, RuleScope context) =>
        Dim(scope.ProjectCode, context.ProjectCode) &&
        Dim(scope.ItemCode, context.ItemCode) &&
        Dim(scope.InstrumentKind, context.InstrumentKind) &&
        Dim(scope.ReportKind, context.ReportKind);

    private static bool Dim(string? ruleValue, string? contextValue)
    {
        if (string.IsNullOrWhiteSpace(ruleValue))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(contextValue))
        {
            return false;
        }

        return string.Equals(ruleValue.Trim(), contextValue.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
