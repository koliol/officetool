using Microsoft.AspNetCore.Mvc;
using Dzjlb.Api.Services;

namespace Dzjlb.Api.Controllers;

/// <summary>
/// 实体回收站：记录 / 模板 / 规则的删除与恢复。
/// 删除即入回收站（30 天后自动清除），可随时恢复；业务键被占用时恢复会被拒绝。
/// </summary>
[ApiController]
[Route("api/trash-items")]
public sealed class TrashItemsController(EntityTrashService trash) : ControllerBase
{
    private readonly EntityTrashService _trash = trash;

    [HttpGet]
    public Task<IReadOnlyList<EntityTrashItemDto>> List([FromQuery] string? kind, CancellationToken ct) =>
        _trash.ListAsync(kind, ct);

    /// <summary>把某类实体移入回收站。kind 支持 template / rule / record。</summary>
    [HttpPost("move/{kind}/{id:int}")]
    public async Task<EntityTrashItemDto> Move(string kind, int id, CancellationToken ct)
    {
        var item = kind.ToLowerInvariant() switch
        {
            "template" => await _trash.MoveTemplateAsync(id, ct),
            "rule" => await _trash.MoveRuleAsync(id, ct),
            "record" => await _trash.MoveRecordAsync(id, ct),
            _ => throw new BadRequestException($"不支持的类型：{kind}"),
        };

        return new EntityTrashItemDto(
            item.Id, item.Kind, item.Code, item.Name, item.DeletedAt, item.DeletedBy,
            Math.Max(0, (int)(item.PurgeAfter - DateTime.Now).TotalDays));
    }

    [HttpPost("{id:int}/restore")]
    public async Task<IActionResult> Restore(int id, CancellationToken ct)
    {
        await _trash.RestoreAsync(id, ct);
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Purge(int id, CancellationToken ct)
    {
        await _trash.PurgeAsync(id, ct);
        return NoContent();
    }
}
