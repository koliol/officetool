using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dzjlb.Api.Data.Migrations
{
    /// <summary>
    /// 项目与检项的中文显示名。
    ///
    /// 为什么不直接改 Name：Name 是编码，参与目录路径（Templates\QL2637\INSOLUBLE）、
    /// 记录号（QL2637-INSOLUBLE-20261211-01）与导入/接口的键。改成中文会让历史数据
    /// 与磁盘目录全部对不上。所以另加一列，界面显示中文名，底层一切不变。
    ///
    /// 留空即"没有中文名"，界面回退显示编码 —— 老数据不需要回填。
    /// </summary>
    [DbContext(typeof(Dzjlb.Api.Data.AppDbContext))]
    [Migration("0015_AddDisplayNames")]
    public partial class AddDisplayNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "ALTER TABLE \"Projects\" ADD COLUMN \"DisplayName\" TEXT NOT NULL DEFAULT '';");

            migrationBuilder.Sql(
                "ALTER TABLE \"Checks\" ADD COLUMN \"DisplayName\" TEXT NOT NULL DEFAULT '';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE \"Projects\" DROP COLUMN \"DisplayName\";");
            migrationBuilder.Sql("ALTER TABLE \"Checks\" DROP COLUMN \"DisplayName\";");
        }
    }
}
