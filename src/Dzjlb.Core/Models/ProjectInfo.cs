namespace Dzjlb.Core.Models;

/// <summary>
/// 项目常用信息的列定义。
///
/// 为什么做成"列定义 + 值"两张表，而不是给 Project 加固定字段：
/// 项目常用信息会持续增加（消光系数、密度之后还有分子量、等电点……），
/// 每加一项就改表结构，迁移会越堆越多。列定义让新增信息变成一次数据插入。
/// </summary>
public class ProjectInfoField
{
    public int Id { get; set; }

    /// <summary>稳定键（英文），导入与接口用它，改名不影响数据。</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>显示名，如「消光系数」。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>单位，如 mL/(mg·cm)、g/mL。</summary>
    public string Unit { get; set; } = string.Empty;

    /// <summary>number | text。决定界面用什么控件。</summary>
    public string DataType { get; set; } = "number";

    /// <summary>列顺序，小的在前。</summary>
    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; }
}

/// <summary>某个项目在某列上的值。为空表示未填，不写零值。</summary>
public class ProjectInfoValue
{
    public int Id { get; set; }

    public int ProjectId { get; set; }

    public int FieldId { get; set; }

    public string Value { get; set; } = string.Empty;

    public DateTime UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }

    public Project? Project { get; set; }

    public ProjectInfoField? Field { get; set; }
}
