using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dzjlb.Api.Data.Migrations
{
    /// <summary>
    /// 模板加「归属检项」：模板库按「平台/项目 → 检项」分文件夹，
    /// 新建记录时只允许调用「本项目 + 本检项」和「平台 + 本检项」的模板。
    ///
    /// 既有行默认空串（未归属检项），由迁移后的一次性回填脚本补上；
    /// 空值期间新建记录会被服务端拒绝匹配（宁可拒绝，也不让错模板混进记录）。
    /// </summary>
    [DbContext(typeof(Dzjlb.Api.Data.AppDbContext))]
    [Migration("0018_AddTemplateCheckCode")]
    public partial class AddTemplateCheckCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "ALTER TABLE \"FormTemplates\" ADD COLUMN \"CheckCode\" TEXT NOT NULL DEFAULT '';");

            migrationBuilder.Sql(
                "CREATE INDEX IF NOT EXISTS \"IX_FormTemplates_Scope_ProjectId_CheckCode\" " +
                "ON \"FormTemplates\" (\"Scope\", \"ProjectId\", \"CheckCode\");");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS \"IX_FormTemplates_Scope_ProjectId_CheckCode\";");
            migrationBuilder.Sql("ALTER TABLE \"FormTemplates\" DROP COLUMN \"CheckCode\";");
        }
    }
}
