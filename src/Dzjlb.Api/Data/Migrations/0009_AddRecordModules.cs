using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dzjlb.Api.Data.Migrations
{
    /// <summary>
    /// 记录级模块开关：记录存「启用了哪些模块」。
    ///
    /// 与快照配套使用：TemplateSchemaJson 是按启用集裁剪后的结构，
    /// EnabledModulesJson 是这次裁剪的依据。只存其中一个都会说不清
    /// "这条记录当时到底该有哪些模块"。
    ///
    /// 默认 '[]' 表示全部启用，老记录沿用此语义，行为不变。
    /// </summary>
    [DbContext(typeof(Dzjlb.Api.Data.AppDbContext))]
    [Migration("0009_AddRecordModules")]
    public partial class AddRecordModules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "ALTER TABLE \"FormRecords\" ADD COLUMN \"EnabledModulesJson\" TEXT NOT NULL DEFAULT '[]';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE \"FormRecords\" DROP COLUMN \"EnabledModulesJson\";");
        }
    }
}
