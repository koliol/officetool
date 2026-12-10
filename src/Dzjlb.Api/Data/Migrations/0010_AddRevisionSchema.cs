using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dzjlb.Api.Data.Migrations
{
    /// <summary>
    /// 修订快照补上结构：模块可事后增减，修订里只存数据的话，
    /// 事后无法回答「那一版这条记录该有哪些模块」，追溯等于只剩一半。
    /// 默认 '{}' 让老修订保持"未记录结构"的语义，不假装知道当时的结构。
    /// </summary>
    [DbContext(typeof(Dzjlb.Api.Data.AppDbContext))]
    [Migration("0010_AddRevisionSchema")]
    public partial class AddRevisionSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "ALTER TABLE \"RecordRevisions\" ADD COLUMN \"SchemaJson\" TEXT NOT NULL DEFAULT '{}';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE \"RecordRevisions\" DROP COLUMN \"SchemaJson\";");
        }
    }
}
