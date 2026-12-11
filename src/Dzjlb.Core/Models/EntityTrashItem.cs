namespace Dzjlb.Core.Models;

/// <summary>
/// 实体回收站条目（记录 / 模板 / 规则）。
///
/// 与文件回收站 <see cref="TrashItem"/> 是两件事：那个管共享盘上的文件，
/// 这个管数据库里的三类实体。类名与表名都必须区分开 ——
/// 混用会导致 EF 把两者的列合到同一张表上，症状是「no such column」。
/// </summary>
public class EntityTrashItem
{
    public int Id { get; set; }

    /// <summary>record / template / rule。</summary>
    public string Kind { get; set; } = string.Empty;

    public int OriginalId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>整行快照（JSON），恢复时按它重新插入。</summary>
    public string PayloadJson { get; set; } = "{}";

    public DateTime DeletedAt { get; set; }

    public string? DeletedBy { get; set; }

    /// <summary>到期清除时间 = 删除时间 + 30 天。</summary>
    public DateTime PurgeAfter { get; set; }
}
