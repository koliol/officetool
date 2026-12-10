using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dzjlb.Api.Data.Migrations
{
    /// <summary>
    /// 模板归属与提取规则适用范围。
    ///
    /// 模板：Platform（全项目可用）/ Project（仅该项目），项目模板不再混进别人的选择列表。
    /// 规则：四维范围 + 优先级 —— 同一份结果可能有多条规则能解析，
    /// 靠"命中维度数 + priority"决定谁生效，而不是谁先建谁赢。
    ///
    /// 手写迁移的原因见 0005 文件头（脚手架对本仓库的序号式 Id 报错）。
    /// 默认值：既有模板全部视为 Platform（保持现状，不会突然消失），
    /// 既有规则 scope 为空、priority 0（与改动前行为一致）。
    /// </summary>
    [DbContext(typeof(Dzjlb.Api.Data.AppDbContext))]
    [Migration("0008_AddScopeAndPriority")]
    public partial class AddScopeAndPriority : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "ALTER TABLE \"FormTemplates\" ADD COLUMN \"Scope\" TEXT NOT NULL DEFAULT 'Platform';");

            migrationBuilder.Sql(
                "ALTER TABLE \"FormTemplates\" ADD COLUMN \"ProjectId\" INTEGER NULL;");

            migrationBuilder.Sql(
                "ALTER TABLE \"ExtractionRuleDefinitions\" ADD COLUMN \"ScopeJson\" TEXT NOT NULL DEFAULT '{}';");

            migrationBuilder.Sql(
                "ALTER TABLE \"ExtractionRuleDefinitions\" ADD COLUMN \"Priority\" INTEGER NOT NULL DEFAULT 0;");

            migrationBuilder.Sql(
                "CREATE INDEX IF NOT EXISTS \"IX_FormTemplates_Scope_ProjectId\" " +
                "ON \"FormTemplates\" (\"Scope\", \"ProjectId\");");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS \"IX_FormTemplates_Scope_ProjectId\";");
            migrationBuilder.Sql("ALTER TABLE \"FormTemplates\" DROP COLUMN \"Scope\";");
            migrationBuilder.Sql("ALTER TABLE \"FormTemplates\" DROP COLUMN \"ProjectId\";");
            migrationBuilder.Sql("ALTER TABLE \"ExtractionRuleDefinitions\" DROP COLUMN \"ScopeJson\";");
            migrationBuilder.Sql("ALTER TABLE \"ExtractionRuleDefinitions\" DROP COLUMN \"Priority\";");
        }
    }
}
