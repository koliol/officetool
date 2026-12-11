using Microsoft.AspNetCore.Mvc;
using Dzjlb.Api.Contracts;
using Dzjlb.Api.Services;

namespace Dzjlb.Api.Controllers;

/// <summary>
/// 提取规则的**管理侧**接口（仅系统管理员）。
///
/// 规则本身是产品资产，不由用户上传：管理员能做的是
/// 「看有哪些规则 → 启停 → 划生效范围」。
/// </summary>
[ApiController]
[Route("api/admin/extraction-rules")]
public sealed class AdminExtractionRulesController(ExtractionRuleAdminService rules) : ControllerBase
{
    private readonly ExtractionRuleAdminService _rules = rules;

    [HttpGet]
    public Task<IReadOnlyList<AdminExtractionRuleDto>> List(CancellationToken ct) => _rules.ListAsync(ct);

    [HttpPost]
    public async Task<ActionResult<AdminExtractionRuleDto>> Create(
        [FromBody] CreateRuleRequest request,
        CancellationToken ct)
    {
        var created = await _rules.CreateAsync(request.Code, request.Definition, ct);
        return Ok(created);
    }

    /// <summary>
    /// 扁平契约导入：与模板导入（/api/form-templates/import）保持一致，
    /// 都接受 `{ code, name, category, description, rule, isEnabled }`。
    ///
    /// 为什么另开一个端点而不是改原来的 Create：原契约把元数据包在 definition 里，
    /// 导入包若按模板的方式组织就会整批失败。两套并存，导入侧统一走这里。
    /// </summary>
    [HttpPost("import")]
    public async Task<ActionResult<AdminExtractionRuleDto>> Import(
        [FromBody] ImportRuleRequest request,
        CancellationToken ct)
    {
        var definition = new SaveRuleDefinitionRequest(
            request.Name,
            request.Category,
            request.Description,
            request.Rule,
            request.IsEnabled ?? true);

        // 幂等：同 code 已存在则更新为新版本，与模板导入一致。
        // 不幂等的话，规则改一次就要手工删一次旧的，导入包也就没法反复重跑。
        var existing = (await _rules.ListAsync(ct))
            .FirstOrDefault(r => string.Equals(r.Code, request.Code, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            return Ok(await _rules.UpdateAsync(existing.Id, definition, ct));
        }

        var created = await _rules.CreateAsync(request.Code, definition, ct);

        return Ok(created);
    }

    [HttpPut("{id:int}")]
    public Task<AdminExtractionRuleDto> Update(
        int id,
        [FromBody] SaveRuleDefinitionRequest request,
        CancellationToken ct) =>
        _rules.UpdateAsync(id, request, ct);

    [HttpPost("{id:int}/enabled")]
    public Task<AdminExtractionRuleDto> SetEnabled(int id, [FromQuery] bool value, CancellationToken ct) =>
        _rules.SetEnabledAsync(id, value, ct);

    /// <summary>整体替换生效范围（前端每次提交完整集合）。</summary>
    [HttpPut("{id:int}/scopes")]
    public Task<AdminExtractionRuleDto> ReplaceScopes(
        int id,
        [FromBody] SaveRuleScopesRequest request,
        CancellationToken ct) =>
        _rules.ReplaceScopesAsync(id, request, ct);
}

/// <summary>扁平导入契约。`rule` 为规则本体对象（非字符串）。</summary>
public sealed record ImportRuleRequest(
    string Code,
    string Name,
    string? Category,
    string? Description,
    System.Text.Json.JsonElement Rule,
    bool? IsEnabled);
