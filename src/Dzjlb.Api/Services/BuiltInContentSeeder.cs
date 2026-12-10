using Microsoft.EntityFrameworkCore;
using Dzjlb.Api.Data;
using Dzjlb.Core.Models;
using Dzjlb.Core.Services;

namespace Dzjlb.Api.Services;

/// <summary>
/// 内置内容的播种：表单模板 + 提取规则。
///
/// 幂等且可升级：
/// - 库里没有 → 插入；
/// - 有且是内置的、版本比代码里的旧 → 用新版覆盖（升级就能拿到新规则）；
/// - 用户自己改过（IsBuiltIn=false，比如"复制一份再改"）→ 一律不碰。
///
/// 之所以不用 EF 的 HasData：种子内容里有大段 JSON，用迁移快照维护会变成
/// "每次改一个正则就要写一个迁移"，而这类内容本来就不该和表结构绑在一起。
///
/// 内容清单在 <see cref="BuiltInContent.Definitions"/> 里，加一类新仪器的规则
/// 只需要往那个列表里加一条，不用在这里复制一遍流程。
/// </summary>
public static class BuiltInContentSeeder
{
    public static async Task SeedAsync(AppDbContext db, ILogger logger, CancellationToken ct = default)
    {
        var now = DateTime.Now;
        var changed = false;

        foreach (var definition in BuiltInContent.Definitions)
        {
            changed |= await SeedTemplateAsync(db, definition, now, logger, ct);

            // 有的内置模板暂时没有配套规则（如糖型记录：峰表到糖型行的映射待确认），
            // RuleCode 为空就只播种模板，不要凭空造一条没有内容的规则。
            if (!string.IsNullOrWhiteSpace(definition.RuleCode))
            {
                changed |= await SeedRuleAsync(db, definition, now, logger, ct);
            }
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task<bool> SeedTemplateAsync(
        AppDbContext db,
        BuiltInContent.BuiltInDefinition definition,
        DateTime now,
        ILogger logger,
        CancellationToken ct)
    {
        var template = await db.FormTemplates
            .FirstOrDefaultAsync(t => t.Code == definition.TemplateCode, ct);

        if (template is null)
        {
            db.FormTemplates.Add(new FormTemplate
            {
                Code = definition.TemplateCode,
                Name = definition.TemplateName,
                Category = definition.Category,
                Description = definition.TemplateDescription,
                Version = definition.Version,
                SchemaJson = definition.TemplateSchema,
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedAt = now,
                UpdatedAt = now,
                UpdatedBy = "system",
            });

            logger.LogInformation("已内置表单模板：{Name}", definition.TemplateName);
            return true;
        }

        if (template.IsBuiltIn && template.Version < definition.Version)
        {
            template.SchemaJson = definition.TemplateSchema;
            template.Version = definition.Version;
            template.UpdatedAt = now;
            template.UpdatedBy = "system";

            logger.LogInformation(
                "内置表单模板已升级到 v{Version}：{Name}", definition.Version, template.Name);
            return true;
        }

        return false;
    }

    private static async Task<bool> SeedRuleAsync(
        AppDbContext db,
        BuiltInContent.BuiltInDefinition definition,
        DateTime now,
        ILogger logger,
        CancellationToken ct)
    {
        var rule = await db.ExtractionRuleDefinitions
            .FirstOrDefaultAsync(r => r.Code == definition.RuleCode, ct);

        if (rule is null)
        {
            db.ExtractionRuleDefinitions.Add(new ExtractionRuleDefinition
            {
                Code = definition.RuleCode,
                Name = definition.RuleName,
                Category = definition.Category,
                Description = definition.RuleDescription,
                Version = definition.Version,
                RuleJson = definition.RuleJson,
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedAt = now,
                UpdatedAt = now,
                UpdatedBy = "system",
            });

            logger.LogInformation(
                "已内置提取规则：{Name}（需管理员设置生效范围后用户才可用）", definition.RuleName);
            return true;
        }

        if (rule.IsBuiltIn && rule.Version < definition.Version)
        {
            rule.RuleJson = definition.RuleJson;
            rule.Version = definition.Version;
            rule.UpdatedAt = now;
            rule.UpdatedBy = "system";

            logger.LogInformation(
                "内置提取规则已升级到 v{Version}：{Name}", definition.Version, rule.Name);
            return true;
        }

        return false;
    }
}
