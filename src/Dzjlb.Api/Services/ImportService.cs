using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Dzjlb.Api.Contracts;
using Dzjlb.Api.Data;
using Dzjlb.Core.Models;

namespace Dzjlb.Api.Services;

/// <summary>单条导入结果。</summary>
public sealed record ImportItemResult(int Index, string Key, string Action, string? Message);

/// <summary>批量导入结果。部分成功也保留成功的——整批回滚会让人反复试错。</summary>
public sealed record ImportResult(
    string Kind,
    int Total,
    int Created,
    int Updated,
    IReadOnlyList<ImportItemResult> Failed);

/// <summary>
/// 五类实体的统一导入：项目 / 检项 / 模板 / 规则 / 仪器。
///
/// 幂等按业务键：项目=名称、检项=项目+检项名、模板=code、规则=code、仪器=型号+编号。
/// 引用不存在的项目时该条失败并说明原因，**不自动建项目** ——
/// 自动补建是最容易悄悄造出重复项目的地方，而重复项目在下游表现为"记录找不到"。
///
/// 逐条 try/catch：一条失败不影响其余，失败原因原样带回给用户。
/// </summary>
public sealed class ImportService(
    AppDbContext db,
    FormTemplateService templates,
    ExtractionRuleAdminService rules,
    ProjectCatalogService catalog)
{
    private readonly AppDbContext _db = db;
    private readonly FormTemplateService _templates = templates;
    private readonly ExtractionRuleAdminService _rules = rules;
    private readonly ProjectCatalogService _catalog = catalog;

    public static readonly IReadOnlyList<string> Kinds = ["projects", "checks", "templates", "rules", "instruments"];

    public async Task<ImportResult> ImportAsync(string kind, JsonElement items, CancellationToken ct = default)
    {
        if (items.ValueKind != JsonValueKind.Array)
        {
            throw new BadRequestException("导入内容必须是数组：{\"items\": [...]}。");
        }

        var failed = new List<ImportItemResult>();
        var created = 0;
        var updated = 0;
        var index = 0;

        foreach (var item in items.EnumerateArray())
        {
            var key = KeyOf(kind, item);

            try
            {
                var action = kind switch
                {
                    "projects" => await ImportProjectAsync(item, ct),
                    "checks" => await ImportCheckAsync(item, ct),
                    "templates" => await ImportTemplateAsync(item, ct),
                    "rules" => await ImportRuleAsync(item, ct),
                    "instruments" => await ImportInstrumentAsync(item, ct),
                    _ => throw new BadRequestException($"不支持的导入类型：{kind}"),
                };

                if (action == "created") created++; else updated++;
            }
            catch (Exception ex) when (ex is BadRequestException or ConflictException or NotFoundException
                                          or Dzjlb.Core.Exceptions.InvalidNameException
                                          or Dzjlb.Core.Exceptions.InvalidRuleException)
            {
                failed.Add(new ImportItemResult(index, key, "failed", ex.Message));
            }

            index++;
        }

        return new ImportResult(kind, index, created, updated, failed);
    }

    private static string KeyOf(string kind, JsonElement item) => kind switch
    {
        "projects" => Str(item, "name") ?? string.Empty,
        "checks" => $"{Str(item, "project")}/{Str(item, "code") ?? Str(item, "name")}",
        "templates" or "rules" => Str(item, "code") ?? string.Empty,
        "instruments" => $"{Str(item, "model")}/{Str(item, "serialNo")}",
        _ => string.Empty,
    };

    private static string? Str(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool? Bool(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    /// <summary>检项范围规范化：大写逗号串；未给该键时返回 null（保留/留空由调用方决定）。</summary>
    private static string? NormalizeInstrumentScope(string? scope) =>
        scope is null
            ? null
            : string.Join(',', scope
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => x.ToUpperInvariant())
                .Distinct());

    private static JsonElement Obj(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) ? value : default;

    private async Task<string> ImportProjectAsync(JsonElement item, CancellationToken ct)
    {
        var name = (Str(item, "name") ?? string.Empty).Trim();

        if (name.Length == 0)
        {
            throw new BadRequestException("项目名不能为空。");
        }

        var display = (Str(item, "displayName") ?? Str(item, "display_name") ?? Str(item, "中文名") ?? string.Empty).Trim();

        var existing = await _db.Projects.FirstOrDefaultAsync(p => p.Name == name, ct);

        if (existing is not null)
        {
            // 已存在：只补中文名，不覆盖已有值（用户可能在界面上改过）
            if (display.Length > 0 && string.IsNullOrWhiteSpace(existing.DisplayName))
            {
                existing.DisplayName = display;
                await _db.SaveChangesAsync(ct);
            }

            return "updated";
        }

        await _catalog.CreateAsync(new CreateProjectRequest(name, display), ct);
        return "created";
    }

    private async Task<string> ImportCheckAsync(JsonElement item, CancellationToken ct)
    {
        var project = (Str(item, "project") ?? string.Empty).Trim();

        // 检项的"名称"同时是目录代号，只允许 ASCII（如 SEC / NGLYCAN）。
        // 中文显示名放在记录标题里，放这里会直接建目录失败。
        var name = (Str(item, "code") ?? Str(item, "name") ?? string.Empty).Trim();

        if (project.Length == 0 || name.Length == 0)
        {
            throw new BadRequestException("检项必须给出 project 与 code（编码仅 ASCII）。");
        }

        var projectExists = await _db.Projects.AnyAsync(p => p.Name == project, ct);

        if (!projectExists)
        {
            // 不自动建项目：否则一条写错项目名的导入会凭空造出一个新项目
            throw new BadRequestException($"项目「{project}」不存在，请先导入项目。");
        }

        var display = (Str(item, "displayName") ?? Str(item, "display_name") ?? Str(item, "中文名") ?? string.Empty).Trim();

        var existing = await _db.Checks
            .Include(c => c.Project)
            .FirstOrDefaultAsync(c => c.Name == name && c.Project!.Name == project, ct);

        if (existing is not null)
        {
            if (display.Length > 0 && string.IsNullOrWhiteSpace(existing.DisplayName))
            {
                existing.DisplayName = display;
                await _db.SaveChangesAsync(ct);
            }

            return "updated";
        }

        await _catalog.CreateCheckAsync(project, new CreateCheckRequest(name, display), ct);
        return "created";
    }

    private async Task<string> ImportTemplateAsync(JsonElement item, CancellationToken ct)
    {
        var code = (Str(item, "code") ?? string.Empty).Trim();
        var name = (Str(item, "name") ?? string.Empty).Trim();
        var schema = Obj(item, "schema");

        if (code.Length == 0 || name.Length == 0)
        {
            throw new BadRequestException("模板必须给出 code 与 name。");
        }

        if (schema.ValueKind != JsonValueKind.Object)
        {
            throw new BadRequestException("模板必须给出 schema 对象。");
        }

        var request = new SaveFormTemplateRequest(
            code, name,
            Str(item, "category"),
            Str(item, "description"),
            schema,
            Bool(item, "isEnabled"),
            Str(item, "scope"),
            item.TryGetProperty("projectId", out var pid) && pid.ValueKind == JsonValueKind.Number
                ? pid.GetInt32()
                : null,
            Str(item, "checkCode"));

        var (_, wasCreated) = await _templates.ImportAsync(request, ct);

        return wasCreated ? "created" : "updated";
    }

    private async Task<string> ImportRuleAsync(JsonElement item, CancellationToken ct)
    {
        var code = (Str(item, "code") ?? string.Empty).Trim();
        var name = (Str(item, "name") ?? string.Empty).Trim();
        var rule = Obj(item, "rule");

        if (code.Length == 0 || name.Length == 0)
        {
            throw new BadRequestException("规则必须给出 code 与 name。");
        }

        if (rule.ValueKind != JsonValueKind.Object)
        {
            throw new BadRequestException("规则必须给出 rule 对象。");
        }

        var definition = new SaveRuleDefinitionRequest(
            name, Str(item, "category"), Str(item, "description"), rule, Bool(item, "isEnabled"));

        var existing = (await _rules.ListAsync(ct))
            .FirstOrDefault(r => string.Equals(r.Code, code, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            await _rules.UpdateAsync(existing.Id, definition, ct);
            return "updated";
        }

        await _rules.CreateAsync(code, definition, ct);
        return "created";
    }

    private async Task<string> ImportInstrumentAsync(JsonElement item, CancellationToken ct)
    {
        var model = (Str(item, "model") ?? string.Empty).Trim();
        var serial = (Str(item, "serialNo") ?? string.Empty).Trim();

        if (model.Length == 0 || serial.Length == 0)
        {
            throw new BadRequestException("仪器必须给出 model 与 serialNo。");
        }

        var remark = Str(item, "remark")?.Trim() ?? string.Empty;
        var active = Bool(item, "isActive") ?? true;
        var scope = NormalizeInstrumentScope(Str(item, "checkScope") ?? Str(item, "check_scope"));

        var existing = await _db.Instruments.FirstOrDefaultAsync(i => i.Model == model && i.SerialNo == serial, ct);

        if (existing is not null)
        {
            existing.Remark = remark;
            existing.IsActive = active;
            if (scope is not null) existing.CheckScope = scope;
            existing.UpdatedAt = DateTime.Now;
            await _db.SaveChangesAsync(ct);
            return "updated";
        }

        _db.Instruments.Add(new Instrument
        {
            Model = model,
            SerialNo = serial,
            Remark = remark,
            IsActive = active,
            CheckScope = scope ?? string.Empty,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now,
        });

        await _db.SaveChangesAsync(ct);
        return "created";
    }
}
