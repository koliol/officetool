using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dzjlb.Api.Data.Migrations
{
    /// <summary>
    /// 项目常用信息：列定义 + 项目值。
    ///
    /// 不做成 Project 的固定字段，是因为这类信息会持续增加（分子量、等电点……），
    /// 每加一项改一次表结构，迁移会失控。列定义让"新增一列"变成一次数据插入。
    ///
    /// 初始两列：消光系数（mL/(mg·cm)）、密度（g/mL）。
    /// </summary>
    [DbContext(typeof(Dzjlb.Api.Data.AppDbContext))]
    [Migration("0014_AddProjectInfo")]
    public partial class AddProjectInfo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "CREATE TABLE IF NOT EXISTS \"ProjectInfoFields\" (" +
                "\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_ProjectInfoFields\" PRIMARY KEY AUTOINCREMENT, " +
                "\"Key\" TEXT NOT NULL DEFAULT '', " +
                "\"Name\" TEXT NOT NULL DEFAULT '', " +
                "\"Unit\" TEXT NOT NULL DEFAULT '', " +
                "\"DataType\" TEXT NOT NULL DEFAULT 'number', " +
                "\"SortOrder\" INTEGER NOT NULL DEFAULT 0, " +
                "\"IsActive\" INTEGER NOT NULL DEFAULT 1, " +
                "\"CreatedAt\" TEXT NOT NULL DEFAULT '0001-01-01 00:00:00');");

            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_ProjectInfoFields_Key\" ON \"ProjectInfoFields\" (\"Key\");");

            migrationBuilder.Sql(
                "CREATE TABLE IF NOT EXISTS \"ProjectInfoValues\" (" +
                "\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_ProjectInfoValues\" PRIMARY KEY AUTOINCREMENT, " +
                "\"ProjectId\" INTEGER NOT NULL, " +
                "\"FieldId\" INTEGER NOT NULL, " +
                "\"Value\" TEXT NOT NULL DEFAULT '', " +
                "\"UpdatedAt\" TEXT NOT NULL DEFAULT '0001-01-01 00:00:00', " +
                "\"UpdatedBy\" TEXT NULL);");

            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_ProjectInfoValues_ProjectId_FieldId\" " +
                "ON \"ProjectInfoValues\" (\"ProjectId\", \"FieldId\");");

            // 初始两列。用 INSERT OR IGNORE：重复执行不会报错，也不会覆盖用户改过的名字/单位。
            migrationBuilder.Sql(
                "INSERT OR IGNORE INTO \"ProjectInfoFields\" (\"Key\", \"Name\", \"Unit\", \"DataType\", \"SortOrder\", \"IsActive\", \"CreatedAt\") " +
                "VALUES ('extinction', '消光系数', 'mL/(mg·cm)', 'number', 10, 1, '2026-12-11 00:00:00');");

            migrationBuilder.Sql(
                "INSERT OR IGNORE INTO \"ProjectInfoFields\" (\"Key\", \"Name\", \"Unit\", \"DataType\", \"SortOrder\", \"IsActive\", \"CreatedAt\") " +
                "VALUES ('density', '密度', 'g/mL', 'number', 20, 1, '2026-12-11 00:00:00');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS \"ProjectInfoValues\";");
            migrationBuilder.Sql("DROP TABLE IF EXISTS \"ProjectInfoFields\";");
        }
    }
}
