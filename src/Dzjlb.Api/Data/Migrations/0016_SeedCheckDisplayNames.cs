using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dzjlb.Api.Data.Migrations
{
    /// <summary>
    /// 回填常见检项的中文显示名。
    ///
    /// 只更新 DisplayName 为空的行：用户已经手工填过的不覆盖。
    /// 映射按药典/生物制品常规检验项命名，若贵司叫法不同，界面改一次即可（后续提供编辑入口）。
    /// </summary>
    [DbContext(typeof(Dzjlb.Api.Data.AppDbContext))]
    [Migration("0016_SeedCheckDisplayNames")]
    public partial class SeedCheckDisplayNames : Migration
    {
        private static readonly (string Code, string Cn)[] Map =
        [
            ("APPEARANCE", "外观"),
            ("CONTENT_UNIFORMITY", "含量均匀度"),
            ("DNA", "残留DNA"),
            ("ENDOTOXIN", "细菌内毒素"),
            ("EXPRESSION", "表达量"),
            ("FILL_VOLUME", "装量"),
            ("GROSS_CONTENT", "总含量"),
            ("HCP", "宿主细胞蛋白残留"),
            ("INSOLUBLE", "不溶性微粒"),
            ("MOISTURE", "水分"),
            ("MYCOPLASMA", "支原体"),
            ("NGLYCAN", "糖型分析"),
            ("OSMOLALITY", "渗透压摩尔浓度"),
            ("PH", "pH值"),
            ("PROA", "ProteinA残留"),
            ("PROTEIN_CONTENT", "蛋白含量"),
            ("SIALIC_ACID", "唾液酸"),
            ("VISIBLE_PARTICLES", "可见异物"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (code, cn) in Map)
            {
                migrationBuilder.Sql(
                    "UPDATE \"Checks\" SET \"DisplayName\" = '" + cn + "' " +
                    "WHERE \"Name\" = '" + code + "' AND (\"DisplayName\" IS NULL OR \"DisplayName\" = '');");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 不回滚：中文名属于"补数据"，回滚会让界面重新变成编码，没有收益。
        }
    }
}
