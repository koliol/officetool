using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dzjlb.Api.Data.Migrations
{
    /// <summary>
    /// 仪器加「适用检项」：空 = 通用，填了就只在这些检项的下拉里出现。
    /// 只加一列 CSV，不建关联表 —— 检项数量在几十级，CSV 足够，
    /// 而且导入导出时一眼能看懂，不需要联表。
    /// </summary>
    [DbContext(typeof(Dzjlb.Api.Data.AppDbContext))]
    [Migration("0017_AddInstrumentCheckScope")]
    public partial class AddInstrumentCheckScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "ALTER TABLE \"Instruments\" ADD COLUMN \"CheckScope\" TEXT NOT NULL DEFAULT '';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE \"Instruments\" DROP COLUMN \"CheckScope\";");
        }
    }
}
