using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dzjlb.Api.Data.Migrations
{
    /// <summary>
    /// 实体回收站：删除记录/模板/规则时存整行快照，30 天后清除。
    /// 快照式而不是软删 —— 软删要求每个查询都加 DeletedAt IS NULL，漏一处等于没删。
    ///
    /// 表名与文件回收站的 TrashItems 必须区分：两者曾经同名，
    /// EF 会把列合并到一张表上，症状是「no such column: PurgeAfter」。
    /// </summary>
    [DbContext(typeof(Dzjlb.Api.Data.AppDbContext))]
    [Migration("0013_AddEntityTrashItems")]
    public partial class AddEntityTrashItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "CREATE TABLE IF NOT EXISTS \"EntityTrashItems\" (" +
                "\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_EntityTrashItems\" PRIMARY KEY AUTOINCREMENT, " +
                "\"Kind\" TEXT NOT NULL DEFAULT '', " +
                "\"OriginalId\" INTEGER NOT NULL DEFAULT 0, " +
                "\"Code\" TEXT NOT NULL DEFAULT '', " +
                "\"Name\" TEXT NOT NULL DEFAULT '', " +
                "\"PayloadJson\" TEXT NOT NULL DEFAULT '{}', " +
                "\"DeletedAt\" TEXT NOT NULL DEFAULT '0001-01-01 00:00:00', " +
                "\"DeletedBy\" TEXT NULL, " +
                "\"PurgeAfter\" TEXT NOT NULL DEFAULT '0001-01-01 00:00:00');");

            migrationBuilder.Sql(
                "CREATE INDEX IF NOT EXISTS \"IX_EntityTrashItems_Kind_DeletedAt\" " +
                "ON \"EntityTrashItems\" (\"Kind\", \"DeletedAt\");");

            migrationBuilder.Sql(
                "CREATE INDEX IF NOT EXISTS \"IX_EntityTrashItems_PurgeAfter\" " +
                "ON \"EntityTrashItems\" (\"PurgeAfter\");");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS \"EntityTrashItems\";");
        }
    }
}
