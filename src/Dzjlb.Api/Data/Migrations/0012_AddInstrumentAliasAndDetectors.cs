using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dzjlb.Api.Data.Migrations
{
    /// <summary>
    /// 仪器台账增强：常用名 + 检测器。
    ///
    /// 常用名：编号是给资产系统看的，现场口头说的是「三号机」；
    /// 下拉里两个都给，选起来才不费劲。
    ///
    /// 检测器单独一张表而不是一个字段：一台仪器常同时带 UV 与 RI（或多波长），
    /// 用一个文本字段存「2489;2998」会让"哪些检测器在用"统计不出来。
    /// </summary>
    [DbContext(typeof(Dzjlb.Api.Data.AppDbContext))]
    [Migration("0012_AddInstrumentAliasAndDetectors")]
    public partial class AddInstrumentAliasAndDetectors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "ALTER TABLE \"Instruments\" ADD COLUMN \"Alias\" TEXT NOT NULL DEFAULT '';");

            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS "InstrumentDetectors" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_InstrumentDetectors" PRIMARY KEY AUTOINCREMENT,
                    "InstrumentId" INTEGER NOT NULL,
                    "Name" TEXT NOT NULL DEFAULT '',
                    "IsActive" INTEGER NOT NULL DEFAULT 1
                );
                """);

            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_InstrumentDetectors_InstrumentId_Name\" " +
                "ON \"InstrumentDetectors\" (\"InstrumentId\", \"Name\");");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS \"InstrumentDetectors\";");
            migrationBuilder.Sql("ALTER TABLE \"Instruments\" DROP COLUMN \"Alias\";");
        }
    }
}
