using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Dzjlb.Api.Data;
using Dzjlb.Core.Models;

namespace Dzjlb.Api.Services;

/// <summary>
/// 项目常用信息（消光系数、密度，以及后续新增的列）。
///
/// 列是数据不是代码：新增一列只需插一条列定义，不用改表结构、不用发版。
/// 值按（项目, 列）唯一定位；留空表示未填，不写零值——零和"没填"在下游含义完全不同。
/// </summary>
public sealed class ProjectInfoService(AppDbContext db, RequestContext context)
{
    private readonly AppDbContext _db = db;
    private readonly RequestContext _context = context;

    public async Task<ProjectInfoMatrix> GetMatrixAsync(CancellationToken ct = default)
    {
        var fields = await _db.ProjectInfoFields.AsNoTracking()
            .Where(f => f.IsActive)
            .OrderBy(f => f.SortOrder).ThenBy(f => f.Id)
            .ToListAsync(ct);

        var projects = await _db.Projects.AsNoTracking()
            .OrderBy(p => p.Name)
            .ToListAsync(ct);

        var values = await _db.ProjectInfoValues.AsNoTracking().ToListAsync(ct);

        var rows = projects.Select(p => new ProjectInfoRowDto(
            p.Id,
            p.Name,
            p.DisplayName,
            values.Where(v => v.ProjectId == p.Id)
                .ToDictionary(
                    v => fields.FirstOrDefault(f => f.Id == v.FieldId)?.Key ?? string.Empty,
                    v => v.Value)
                .Where(kv => kv.Key.Length > 0)
                .ToDictionary(kv => kv.Key, kv => kv.Value)))
            .ToList();

        return new ProjectInfoMatrix(
            fields.Select(ToFieldDto).ToList(),
            rows);
    }

    /// <summary>新增一列。key 由调用方给（英文稳定键），缺省时用 name 的拼音/直译不好保证唯一，所以要求必填。</summary>
    public async Task<ProjectInfoFieldDto> CreateFieldAsync(
        SaveProjectInfoFieldRequest request,
        CancellationToken ct = default)
    {
        var name = (request.Name ?? string.Empty).Trim();

        if (name.Length == 0)
        {
            throw new BadRequestException("列名不能为空。");
        }

        var key = (request.Key ?? string.Empty).Trim();

        if (key.Length == 0)
        {
            // 没给 key 就用 name 兜底：中文 key 也能用（导入按 name 匹配即可），
            // 只是不建议——key 是给接口和导入脚本用的稳定标识。
            key = name;
        }

        if (await _db.ProjectInfoFields.AnyAsync(f => f.Key == key, ct))
        {
            throw new ConflictException($"列标识已存在：{key}，请换一个。");
        }

        var sort = request.SortOrder ?? (await _db.ProjectInfoFields.MaxAsync(f => (int?)f.SortOrder, ct) ?? 0) + 10;

        var field = new ProjectInfoField
        {
            Key = key,
            Name = name,
            Unit = (request.Unit ?? string.Empty).Trim(),
            DataType = string.Equals(request.DataType, "text", StringComparison.OrdinalIgnoreCase) ? "text" : "number",
            SortOrder = sort,
            IsActive = true,
            CreatedAt = DateTime.Now,
        };

        _db.ProjectInfoFields.Add(field);
        await _db.SaveChangesAsync(ct);

        return ToFieldDto(field);
    }

    /// <summary>保存某个项目的一行值。只写传入的列，未传的保持原样。</summary>
    public async Task SaveValuesAsync(
        int projectId,
        IReadOnlyDictionary<string, string?> values,
        CancellationToken ct = default)
    {
        if (!await _db.Projects.AnyAsync(p => p.Id == projectId, ct))
        {
            throw new NotFoundException("项目不存在。");
        }

        var fields = await _db.ProjectInfoFields
            .Where(f => f.IsActive)
            .ToListAsync(ct);

        var existing = await _db.ProjectInfoValues
            .Where(v => v.ProjectId == projectId)
            .ToListAsync(ct);

        foreach (var (key, raw) in values)
        {
            var field = fields.FirstOrDefault(f => f.Key == key || f.Name == key);

            if (field is null)
            {
                // 未知列直接跳过而不是报错：前端可能传了刚停用的列
                continue;
            }

            var text = Normalize(field, raw);
            var row = existing.FirstOrDefault(v => v.FieldId == field.Id);

            if (text.Length == 0)
            {
                if (row is not null)
                {
                    _db.ProjectInfoValues.Remove(row);
                }

                continue;
            }

            if (row is null)
            {
                _db.ProjectInfoValues.Add(new ProjectInfoValue
                {
                    ProjectId = projectId,
                    FieldId = field.Id,
                    Value = text,
                    UpdatedAt = DateTime.Now,
                    UpdatedBy = _context.UserName,
                });
            }
            else
            {
                row.Value = text;
                row.UpdatedAt = DateTime.Now;
                row.UpdatedBy = _context.UserName;
            }
        }

        await _db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// 导入：`{ "items": [ { "project": "QL2637", "消光系数": "1.42", "密度": "1.05" } ] }`
    ///
    /// 键可以是列 key，也可以是列显示名——用户从 Excel 整理的表格通常是中文表头。
    /// 未知表头直接忽略：Excel 里常带「备注」之类与系统无关的列，为此报错会让整批失败。
    /// </summary>
    public async Task<ProjectInfoImportResult> ImportAsync(JsonElement body, CancellationToken ct = default)
    {
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("items", out var items)
            || items.ValueKind != JsonValueKind.Array)
        {
            throw new BadRequestException("导入内容应为 {\"items\": [ ... ]}。");
        }

        var fields = await _db.ProjectInfoFields.Where(f => f.IsActive).ToListAsync(ct);
        var projects = await _db.Projects.ToListAsync(ct);

        var created = 0;
        var updated = 0;
        var failed = new List<ProjectInfoImportFailure>();
        var index = 0;

        foreach (var item in items.EnumerateArray())
        {
            var name = item.TryGetProperty("project", out var p) && p.ValueKind == JsonValueKind.String
                ? (p.GetString() ?? string.Empty).Trim()
                : string.Empty;

            var project = projects.FirstOrDefault(x => x.Name == name);

            if (project is null)
            {
                failed.Add(new ProjectInfoImportFailure(index, name, $"项目「{name}」不存在，请先导入项目。"));
                index++;
                continue;
            }

            var values = new Dictionary<string, string?>();
            var touched = 0;

            foreach (var property in item.EnumerateObject())
            {
                if (property.Name is "project")
                {
                    continue;
                }

                var field = fields.FirstOrDefault(f => f.Key == property.Name || f.Name == property.Name);

                if (field is null)
                {
                    continue;
                }

                values[field.Key] = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString(),
                    JsonValueKind.Number => property.Value.GetRawText(),
                    JsonValueKind.Null => null,
                    _ => property.Value.ToString(),
                };

                touched++;
            }

            if (touched == 0)
            {
                failed.Add(new ProjectInfoImportFailure(index, name, "没有匹配到任何已知列。"));
                index++;
                continue;
            }

            var before = await _db.ProjectInfoValues.CountAsync(v => v.ProjectId == project.Id, ct);

            await SaveValuesAsync(project.Id, values, ct);

            if (before == 0)
            {
                created++;
            }
            else
            {
                updated++;
            }

            index++;
        }

        return new ProjectInfoImportResult(index, created, updated, failed);
    }

    /// <summary>数字列统一成不变文化的文本：避免 1,42 这种本地化小数点在导入导出间来回出错。</summary>
    private static string Normalize(ProjectInfoField field, string? raw)
    {
        var text = (raw ?? string.Empty).Trim();

        if (text.Length == 0)
        {
            return string.Empty;
        }

        if (field.DataType != "number")
        {
            return text;
        }

        if (double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return number.ToString("0.##########", CultureInfo.InvariantCulture);
        }

        // 解析不了就原样存：宁可留着让用户看见，也不要静默丢弃
        return text;
    }

    private static ProjectInfoFieldDto ToFieldDto(ProjectInfoField field) =>
        new(field.Id, field.Key, field.Name, field.Unit, field.DataType, field.SortOrder);
}

public sealed record ProjectInfoFieldDto(
    int Id, string Key, string Name, string Unit, string DataType, int SortOrder);

public sealed record ProjectInfoRowDto(
    int ProjectId, string Project, string ProjectDisplay, IReadOnlyDictionary<string, string> Values);

public sealed record ProjectInfoMatrix(
    IReadOnlyList<ProjectInfoFieldDto> Fields, IReadOnlyList<ProjectInfoRowDto> Rows);

public sealed record SaveProjectInfoFieldRequest(
    string? Key, string? Name, string? Unit, string? DataType, int? SortOrder);

public sealed record ProjectInfoImportFailure(int Index, string Project, string Message);

public sealed record ProjectInfoImportResult(
    int Total, int Created, int Updated, IReadOnlyList<ProjectInfoImportFailure> Failed);
