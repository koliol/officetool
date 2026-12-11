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

    /// <summary>
    /// 下载导入模板：每个类型给一条**可直接改的示例**，而不是一堆字段说明。
    /// 示例能直接导入成功，用户改起来最快；纯文档式的模板没人读。
    /// </summary>
    [HttpGet("{kind}/sample")]
    public JsonResult Sample(string kind)
    {
        object sample = kind.ToLowerInvariant() switch
        {
            "projects" => new { items = new[] { new { name = "QL2637" } } },

            "checks" => new { items = new[] { new { project = "QL2637", code = "NGLYCAN" } } },

            "templates" => new
            {
                items = new[]
                {
                    new
                    {
                        code = "GLYCAN_TYPE_QL2637",
                        name = "QL2637 糖型分析记录",
                        category = "理化检验",
                        description = "由 QL2637 N 糖谱 SOP 生成",
                        isEnabled = true,
                        scope = "Project",
                        projectId = (int?)null,
                        schema = new
                        {
                            sections = new[]
                            {
                                new { key = "procedure", title = "方法与过程", fields = Array.Empty<object>() },
                                new { key = "result", title = "结果", fields = Array.Empty<object>() },
                            },
                        },
                    },
                },
            },

            "rules" => new
            {
                items = new[]
                {
                    new
                    {
                        code = "glycan_empower_QL2637",
                        name = "QL2637 糖型（Empower 峰表）",
                        category = "理化检验",
                        description = "",
                        isEnabled = true,
                        rule = new { templateCode = "GLYCAN_TYPE_QL2637", targets = Array.Empty<object>() },
                    },
                },
            },

            "instruments" => new
            {
                items = new[]
                {
                    new { model = "Waters e2695", serialNo = "E2695-01", remark = "1 号机", isActive = true },
                },
            },

            _ => throw new BadRequestException($"不支持的导入类型：{kind}"),
        };

        return new JsonResult(sample);
    }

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
