using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Dzjlb.Api.Data;
using Dzjlb.Core.Models;

namespace Dzjlb.Api.Services;

/// <summary>
/// 实体回收站：删除记录 / 模板 / 规则时把整行快照存起来，30 天后清除。
///
/// 与文件回收站（TrashService）是两件事：那个管共享盘上的文件，这个管数据库实体。
///
/// 内置模板一律拒绝删除（由代码播种，删了下次启动会回来），界面上应是「停用」而非「删除」。
/// 被记录引用的模板同样拒绝：硬删后那些记录的 TemplateCode 会指向不存在的模板。
/// </summary>
public sealed class EntityTrashService(AppDbContext db, RequestContext context)
{
    private readonly AppDbContext _db = db;
    private readonly RequestContext _context = context;

    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public async Task<EntityTrashItem> MoveTemplateAsync(int id, CancellationToken ct = default)
    {
        var template = await _db.FormTemplates.FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw new NotFoundException("模板不存在。");

        if (template.IsBuiltIn)
        {
            throw new ConflictException("内置模板不能删除，请改为停用。");
        }

        var used = await _db.FormRecords.CountAsync(r => r.TemplateCode == template.Code, ct);

        if (used > 0)
        {
            throw new ConflictException($"该模板已被 {used} 条记录使用，删除后这些记录将无法打开，请改为停用。");
        }

        var payload = JsonSerializer.Serialize(new TemplatePayload(
            template.Code, template.Name, template.Category, template.Description,
            template.Version, template.SchemaJson, template.IsEnabled,
            template.Scope, template.ProjectId), Json);

        _db.FormTemplates.Remove(template);

        return await PutAsync("template", template.Id, template.Code, template.Name, payload, ct);
    }

    public async Task<EntityTrashItem> MoveRuleAsync(int id, CancellationToken ct = default)
    {
        var rule = await _db.ExtractionRuleDefinitions.FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new NotFoundException("规则不存在。");

        var payload = JsonSerializer.Serialize(new RulePayload(
            rule.Code, rule.Name, rule.Category, rule.Description,
            rule.Version, rule.RuleJson, rule.IsEnabled, rule.ScopeJson, rule.Priority), Json);

        _db.ExtractionRuleDefinitions.Remove(rule);

        return await PutAsync("rule", rule.Id, rule.Code, rule.Name, payload, ct);
    }

    public async Task<EntityTrashItem> MoveRecordAsync(int id, CancellationToken ct = default)
    {
        var record = await _db.FormRecords.FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new NotFoundException("记录不存在。");

        if (record.Status == RecordStatus.Submitted)
        {
            throw new ConflictException("已提交的记录请先作废再删除。");
        }

        var payload = JsonSerializer.Serialize(new RecordPayload(
            record.RecordNo, record.Title, record.TemplateCode, record.TemplateName,
            record.TemplateVersion, record.TemplateSchemaJson, record.ProjectId, record.CheckId,
            record.DataJson, record.EnabledModulesJson), Json);

        _db.FormRecords.Remove(record);

        return await PutAsync("record", record.Id, record.RecordNo, record.Title, payload, ct);
    }

    public async Task<IReadOnlyList<EntityTrashItemDto>> ListAsync(string? kind, CancellationToken ct = default)
    {
        var query = _db.EntityTrashItems.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(kind))
        {
            query = query.Where(t => t.Kind == kind);
        }

        var now = DateTime.Now;

        return await query
            .OrderByDescending(t => t.DeletedAt)
            .Select(t => new EntityTrashItemDto(
                t.Id, t.Kind, t.Code, t.Name, t.DeletedAt, t.DeletedBy,
                (int)(t.PurgeAfter - now).TotalDays))
            .ToListAsync(ct);
    }

    /// <summary>恢复。业务键已被占用时拒绝，不覆盖也不改名——改名后与用户记忆不符。</summary>
    public async Task RestoreAsync(int id, CancellationToken ct = default)
    {
        var item = await _db.EntityTrashItems.FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw new NotFoundException("回收站条目不存在。");

        switch (item.Kind)
        {
            case "template":
                await RestoreTemplateAsync(item, ct);
                break;

            case "rule":
                await RestoreRuleAsync(item, ct);
                break;

            case "record":
                await RestoreRecordAsync(item, ct);
                break;

            default:
                throw new BadRequestException($"未知的回收站类型：{item.Kind}");
        }

        _db.EntityTrashItems.Remove(item);
        await _db.SaveChangesAsync(ct);
    }

    private async Task RestoreTemplateAsync(EntityTrashItem item, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<TemplatePayload>(item.PayloadJson, Json)
            ?? throw new BadRequestException("快照损坏，无法恢复。");

        if (await _db.FormTemplates.AnyAsync(t => t.Code == payload.Code, ct))
        {
            throw new ConflictException($"编码「{payload.Code}」已被新模板占用，请先处理它再恢复。");
        }

        _db.FormTemplates.Add(new FormTemplate
        {
            Code = payload.Code,
            Name = payload.Name,
            Category = payload.Category,
            Description = payload.Description,
            Version = payload.Version,
            SchemaJson = payload.SchemaJson,
            IsEnabled = payload.IsEnabled,
            IsBuiltIn = false,
            Scope = payload.Scope,
            ProjectId = payload.ProjectId,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now,
            UpdatedBy = _context.UserName,
        });
    }

    private async Task RestoreRuleAsync(EntityTrashItem item, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<RulePayload>(item.PayloadJson, Json)
            ?? throw new BadRequestException("快照损坏，无法恢复。");

        if (await _db.ExtractionRuleDefinitions.AnyAsync(r => r.Code == payload.Code, ct))
        {
            throw new ConflictException($"编码「{payload.Code}」已被新规则占用，请先处理它再恢复。");
        }

        _db.ExtractionRuleDefinitions.Add(new ExtractionRuleDefinition
        {
            Code = payload.Code,
            Name = payload.Name,
            Category = payload.Category,
            Description = payload.Description,
            Version = payload.Version,
            RuleJson = payload.RuleJson,
            IsEnabled = payload.IsEnabled,
            IsBuiltIn = false,
            ScopeJson = payload.ScopeJson,
            Priority = payload.Priority,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now,
            UpdatedBy = _context.UserName,
        });
    }

    private async Task RestoreRecordAsync(EntityTrashItem item, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<RecordPayload>(item.PayloadJson, Json)
            ?? throw new BadRequestException("快照损坏，无法恢复。");

        if (await _db.FormRecords.AnyAsync(r => r.RecordNo == payload.RecordNo, ct))
        {
            throw new ConflictException($"记录号「{payload.RecordNo}」已存在，无法恢复。");
        }

        _db.FormRecords.Add(new FormRecord
        {
            RecordNo = payload.RecordNo,
            Title = payload.Title,
            TemplateId = 0,
            TemplateCode = payload.TemplateCode,
            TemplateName = payload.TemplateName,
            TemplateVersion = payload.TemplateVersion,
            TemplateSchemaJson = payload.TemplateSchemaJson,
            EnabledModulesJson = payload.EnabledModulesJson,
            ProjectId = payload.ProjectId,
            CheckId = payload.CheckId,
            DataJson = payload.DataJson,
            Status = RecordStatus.Draft,
            CreatedBy = _context.UserName,
            UpdatedBy = _context.UserName,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now,
        });
    }

    /// <summary>彻底删除（不等 30 天）。</summary>
    public async Task PurgeAsync(int id, CancellationToken ct = default)
    {
        var item = await _db.EntityTrashItems.FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw new NotFoundException("回收站条目不存在。");

        _db.EntityTrashItems.Remove(item);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>到期清除。启动时与定时任务各跑一次。</summary>
    public async Task<int> PurgeExpiredAsync(CancellationToken ct = default)
    {
        var now = DateTime.Now;
        var expired = await _db.EntityTrashItems.Where(t => t.PurgeAfter <= now).ToListAsync(ct);

        if (expired.Count == 0)
        {
            return 0;
        }

        _db.EntityTrashItems.RemoveRange(expired);
        await _db.SaveChangesAsync(ct);

        return expired.Count;
    }

    private async Task<EntityTrashItem> PutAsync(
        string kind, int originalId, string code, string name, string payload, CancellationToken ct)
    {
        var now = DateTime.Now;

        var item = new EntityTrashItem
        {
            Kind = kind,
            OriginalId = originalId,
            Code = code,
            Name = name,
            PayloadJson = payload,
            DeletedAt = now,
            DeletedBy = _context.UserName,
            PurgeAfter = now.Add(Retention),
        };

        _db.EntityTrashItems.Add(item);
        await _db.SaveChangesAsync(ct);

        return item;
    }

    private sealed record TemplatePayload(
        string Code, string Name, string Category, string Description, int Version,
        string SchemaJson, bool IsEnabled, string Scope, int? ProjectId);

    private sealed record RulePayload(
        string Code, string Name, string Category, string Description, int Version,
        string RuleJson, bool IsEnabled, string ScopeJson, int Priority);

    private sealed record RecordPayload(
        string RecordNo, string Title, string TemplateCode, string TemplateName, int TemplateVersion,
        string TemplateSchemaJson, int ProjectId, int CheckId, string DataJson, string EnabledModulesJson);
}

public sealed record EntityTrashItemDto(
    int Id, string Kind, string Code, string Name, DateTime DeletedAt,
    string? DeletedBy, int DaysLeft);
