using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dzjlb.Api.Data.Migrations
{
    /// <summary>
    /// 支持「提交后修改」：记录加修订号，新增修订快照表。
    ///
    /// 旧行为是提交即冻结，改一个字都要作废重开 —— 现场实际结果是
    /// 一张记录被作废三次、留三条半成品，追溯价值还不如一次留痕改。
    /// 现在每次在已提交状态下保存都会先落一份改前快照（RecordRevisions），
    /// 修订号 +1；作废仍然是独立动作，语义不变。
    ///
    /// 手写迁移的原因见 0005 文件头（脚手架对本仓库的序号式 Id 报错）。
    /// </summary>
    [DbContext(typeof(Dzjlb.Api.Data.AppDbContext))]
    [Migration("0007_AddRecordRevisions")]
    public partial class AddRecordRevisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "ALTER TABLE \"FormRecords\" ADD COLUMN \"Revision\" INTEGER NOT NULL DEFAULT 0;");

            migrationBuilder.Sql(
                """
                CREATE TABLE "RecordRevisions" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_RecordRevisions" PRIMARY KEY AUTOINCREMENT,
                    "RecordId" INTEGER NOT NULL,
                    "Revision" INTEGER NOT NULL,
                    "DataJson" TEXT NOT NULL,
                    "Reason" TEXT NULL,
                    "ChangedBy" TEXT NULL,
                    "ChangedAt" TEXT NOT NULL,
                    CONSTRAINT "FK_RecordRevisions_FormRecords_RecordId"
                        FOREIGN KEY ("RecordId") REFERENCES "FormRecords" ("Id") ON DELETE CASCADE
                );
                """);

            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX \"IX_RecordRevisions_RecordId_Revision\" " +
                "ON \"RecordRevisions\" (\"RecordId\", \"Revision\");");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS \"RecordRevisions\";");
            migrationBuilder.Sql("ALTER TABLE \"FormRecords\" DROP COLUMN \"Revision\";");
        }
    }
}
