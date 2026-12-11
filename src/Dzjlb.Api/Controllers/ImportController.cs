using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Dzjlb.Api.Services;

namespace Dzjlb.Api.Controllers;

/// <summary>
/// 统一导入入口：项目 / 检项 / 模板 / 规则 / 仪器。
///
/// 请求体统一 `{ "items": [ {...} ] }`，逐条返回结果，部分成功保留成功的部分。
/// 与各自的单个导入接口并存：单个接口便于调试，批量接口才是实际使用方式。
/// </summary>
[ApiController]
[Route("api/import")]
public sealed class ImportController(ImportService imports) : ControllerBase
{
    private readonly ImportService _imports = imports;

    /// <summary>可导入的类型与各自的业务键，供前端渲染说明。</summary>
    [HttpGet("kinds")]
    public IReadOnlyList<ImportKindDto> Kinds() =>
    [
        new("projects", "项目", "名称"),
        new("checks", "检项", "项目 + 检项名"),
        new("templates", "模板", "code"),
        new("rules", "规则", "code"),
        new("instruments", "仪器", "型号 + 编号"),
    ];

    [HttpPost("{kind}")]
    public async Task<ImportResult> Import(
        string kind,
        [FromBody] JsonElement body,
        CancellationToken ct = default)
    {
        if (!ImportService.Kinds.Contains(kind, StringComparer.OrdinalIgnoreCase))
        {
            throw new BadRequestException($"不支持的导入类型：{kind}");
        }

        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("items", out var items))
        {
            throw new BadRequestException("请求体必须形如 {\"items\": [...]}。");
        }

        return await _imports.ImportAsync(kind.ToLowerInvariant(), items, ct);
    }
}

public sealed record ImportKindDto(string Kind, string Label, string BusinessKey);
