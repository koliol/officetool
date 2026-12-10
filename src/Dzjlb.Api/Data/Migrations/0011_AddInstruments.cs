using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dzjlb.Api.Data.Migrations
{
    /// <summary>
    /// 仪器台账：型号 + 编号，全公司共用。
    ///
    /// 模板里的仪器型号/编号要引用这张表，而不是各自写死选项 ——
    /// 写死的话每添一台仪器都要改一遍所有模板，改漏的模板会静默沿用旧清单。
    ///
    /// 唯一性：同一型号下编号唯一（同型号可多台）。编号全局唯一会让
    /// 不同厂家的同名编号（如都叫 SN-01）无法录入，实际不可行。
    /// </summary>
    [DbContext(typeof(Dzjlb.Api.Data.AppDbContext))]
    [Migration("0011_AddInstruments")]
    public partial class AddInstruments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS "Instruments" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_Instruments" PRIMARY KEY AUTOINCREMENT,
                    "Model" TEXT NOT NULL DEFAULT '',
                    "SerialNo" TEXT NOT NULL DEFAULT '',
                    "IsActive" INTEGER NOT NULL DEFAULT 1,
                    "Remark" TEXT NOT NULL DEFAULT '',
                    "CreatedAt" TEXT NOT NULL DEFAULT '0001-01-01 00:00:00',
                    "UpdatedAt" TEXT NOT NULL DEFAULT '0001-01-01 00:00:00',
                    "UpdatedBy" TEXT NULL
                );
                """);

            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Instruments_Model_SerialNo\" " +
                "ON \"Instruments\" (\"Model\", \"SerialNo\");");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS \"Instruments\";");
        }
    }
}
