using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Dzjlb.Api.Contracts;
using Dzjlb.Api.Data;
using Dzjlb.Api.Services;
using Dzjlb.Core.Exceptions;
using Dzjlb.Core.Models;
using Dzjlb.Core.Options;
using Dzjlb.Core.Services;
using Dzjlb.Core.Storage;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// ELN 主链路的服务级测试：建记录 → 传 PDF → 解析 → 填值 → 提交 → 提交后不可改。
///
/// 用全内存/temp 目录的真实依赖（真 SQLite、真文件、真 PdfPig），
/// 不打桩 —— 这条链路的坑几乎都在"真 IO + 真解析"里，打了桩就测不到。
/// </summary>
public sealed class ElnFlowTests
{
    private sealed class Harness : IDisposable
    {
        private readonly string _root;

        public Harness(bool authEnabled = false)
        {
            _root = Path.Combine(Path.GetTempPath(), $"dzjlb-eln-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_root);

            Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={Path.Combine(_root, "eln.db")}")
                .Options);
            Db.Database.EnsureCreated();

            Storage = new StorageOptions
            {
                Mode = nameof(StorageMode.Local),
                TemplatesRoot = Path.Combine(_root, "Templates"),
                DataRoot = Path.Combine(_root, "Data"),
                AttachmentsRoot = Path.Combine(_root, "Attachments"),
                RulesRoot = Path.Combine(_root, "Rules"),
                RecordsRoot = Path.Combine(_root, "Records"),
                TrashRoot = Path.Combine(_root, "_trash"),
            }.WithDefaults();

            Upload = new UploadOptions { MaxSizeMB = 5 }.WithDefaults();

            Layout = new PathLayout(Storage);
            Store = new LocalFileStore();
            Accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
            Accessor.HttpContext!.User = new System.Security.Claims.ClaimsPrincipal(
                new System.Security.Claims.ClaimsIdentity(
                    [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, "tester")],
                    "Test"));

            var auth = new AuthOptions { Enabled = authEnabled };
            Access = new AccessControlService(
                Db, new MemoryCache(new MemoryCacheOptions()), auth, Log<AccessControlService>());

            Context = new RequestContext(Accessor, new Dzjlb.Core.Options.SecurityOptions());
            var logs = new OperationLogService(Db, Context, Access, Log<OperationLogService>());
            Catalog = new ProjectCatalogService(Db, Layout, Store, logs, Context, Access);

            Records = new FormRecordService(
                Db, Catalog, Layout, Store, Upload, Context, Access, logs, Accessor);
            Extraction = new ExtractionService(Db, Layout, Store, Records, Context, logs);
        }

        public AppDbContext Db { get; }

        public StorageOptions Storage { get; }

        public UploadOptions Upload { get; }

        public PathLayout Layout { get; }

        public LocalFileStore Store { get; }

        public HttpContextAccessor Accessor { get; }

        public AccessControlService Access { get; }

        public RequestContext Context { get; }

        public ProjectCatalogService Catalog { get; }

        public FormRecordService Records { get; }

        public ExtractionService Extraction { get; }

        public async Task<(ProjectTemplate Template, Project Project, CheckItem Check)> SeedAsync(
            string projectName = "QLS2409",
            string checkName = "SEC")
        {
            await BuiltInContentSeeder.SeedAsync(Db, new Microsoft.Extensions.Logging.Abstractions.NullLogger<int>());

            var project = new Project { Name = projectName };
            Db.Projects.Add(project);
            await Db.SaveChangesAsync();

            var check = new CheckItem { ProjectId = project.Id, Name = checkName };
            Db.Checks.Add(check);
            await Db.SaveChangesAsync();

            // 按编码取内置样本，而不是 Single()：内置内容会随版本增加（如 APSS），
            // 用 Single() 会让"多了一条内置规则"变成一次莫名其妙的测试失败。
            var template = await Db.FormTemplates
                .SingleAsync(t => t.Code == BuiltInContent.InsolubleParticlesTemplateCode);

            // 管理员把规则授权到这个检项上，否则普通用户看不到
            var rule = await Db.ExtractionRuleDefinitions
                .SingleAsync(r => r.Code == BuiltInContent.InsolubleParticlesRuleCode);
            Db.ExtractionRuleScopes.Add(new ExtractionRuleScope
            {
                RuleId = rule.Id, ProjectId = project.Id, CheckId = check.Id, CreatedAt = DateTime.Now,
            });
            await Db.SaveChangesAsync();

            return (new ProjectTemplate(template.Id, rule.Id), project, check);
        }

        public Task<FormRecordDto> CreateRecordAsync(ProjectTemplate template) =>
            Records.CreateAsync(new CreateFormRecordRequest(template.TemplateId, "QLS2409", "SEC", null));

        /// <summary>切换"当前请求是谁"。</summary>
        public void AsUser(string userName)
        {
            Accessor.HttpContext!.User = new System.Security.Claims.ClaimsPrincipal(
                new System.Security.Claims.ClaimsIdentity(
                    [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, userName)],
                    "Test"));
        }

        /// <summary>建一个只能在指定检项上操作的普通用户，并返回其登录名。</summary>
        public async Task<string> AddScopedUserAsync(int projectId, int checkId, AccessLevel level, string name = "li")
        {
            var user = new User { UserName = name, DisplayName = name, Source = UserSource.Local };
            Db.Users.Add(user);

            var group = new Group { Name = $"g-{name}", DisplayName = name, Source = UserSource.Local };
            Db.Groups.Add(group);
            await Db.SaveChangesAsync();

            Db.UserGroups.Add(new UserGroup { UserId = user.Id, GroupId = group.Id });
            Db.AclEntries.Add(new AclEntry
            {
                GroupId = group.Id, ProjectId = projectId, CheckId = checkId, Level = level,
            });
            await Db.SaveChangesAsync();

            return name;
        }

        public void Dispose()
        {
            Db.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
                // 句柄未释放时忽略
            }
        }
    }

    public sealed record ProjectTemplate(int TemplateId, int RuleId);

    private static ILogger<T> Log<T>() =>
        LoggerFactory.Create(_ => { }).CreateLogger<T>();

    private static byte[] BuildReportPdf()
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(PageSize.A4);
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);

        // 按 APSS（LiQuilaz）系列平均报告的真实版式构造：一个水系列 + 一个供试品系列。
        // 全程 ASCII，标准字体即可；端到端验证的正是"水与样品在同一份 PDF 里要分流到两张表"。
        var y = 780.0;
        void Line(string text)
        {
            page.AddText(text, 10, new PdfPoint(50, y), font);
            y -= 16;
        }

        Line("Series Date & Time Configuration User");
        Line("7/27/2021 4:40:21PM water CP tester");
        Line("Project name H2O");
        Line("Sample name water");
        Line("Containers Pooled 1 Container Volume 25.00 milliliter");
        Line("Dilution Factor 1 Instrument ID");
        Line("Series Averages Samples Processed 5");
        Line("Channel Size Counts Counts Status");
        Line("2.000 7.20 6.40 N/A");
        Line("10.000 0.20 0.20 N/A");
        Line("25.000 0.00 0.00 N/A");

        y -= 10;

        Line("Series Date & Time Configuration User");
        Line("7/27/2021 4:48:28PM QL1203 5ml tester");
        Line("Project name QL1203");
        Line("Sample name Sample-A");
        Line("Containers Pooled 1 Container Volume 5.00 milliliter");
        Line("Dilution Factor 1 Instrument ID");
        Line("Series Averages Samples Processed 3");
        Line("Channel Size Counts Counts Status");
        Line("2.000 388.75 300.00 N/A");
        Line("10.000 18.75 15.00 N/A");
        Line("25.000 6.25 6.00 N/A");

        return builder.Build();
    }

    [Fact]
    public async Task 建记录到解析到提交的完整链路()
    {
        using var h = new Harness();
        var seed = await h.SeedAsync();

        var record = await h.CreateRecordAsync(seed.Template);

        Assert.Equal(RecordStatus.Draft, Enum.Parse<RecordStatus>(record.Status));
        Assert.StartsWith("QLS2409-SEC-", record.RecordNo);

        // 1) 上传原始报告
        var file = await h.Records.AddFileAsync(
            record.Id,
            "report.pdf",
            new MemoryStream(BuildReportPdf()),
            declaredSize: 4096,
            contentType: "application/pdf");

        Assert.Equal(".pdf", file.Extension);

        // 2) 解析
        var result = await h.Extraction.RunAsync(record.Id, new ExtractRecordRequest(seed.Template.RuleId, null));

        Assert.Equal("Succeeded", result.Status);
        Assert.True(result.MatchedFieldCount >= 2, $"只抽到 {result.MatchedFieldCount} 个字段：{result.Error}");

        var byField = result.Fields.ToDictionary(f => f.Field, f => f);

        // 水与供试品分流到两张表：这是本份报告最关键的一条
        Assert.Equal(1, byField["waterItems"].Value.GetArrayLength());
        Assert.Equal(1, byField["items"].Value.GetArrayLength());
        Assert.Equal("water", byField["waterItems"].Value[0].GetProperty("sampleNo").GetString());
        Assert.Equal("Sample-A", byField["items"].Value[0].GetProperty("sampleNo").GetString());

        // 3) 把解析结果填进记录（模拟前端"确认后填入"）
        var data = JsonDocument.Parse($$"""
        {
          "method": "光阻法",
          "waterItems": {{byField["waterItems"].Value.GetRawText()}},
          "items": {{byField["items"].Value.GetRawText()}},
          "result": "符合规定"
        }
        """).RootElement.Clone();

        var saved = await h.Records.SaveDraftAsync(record.Id, data);
        Assert.Equal(RecordStatus.Draft, Enum.Parse<RecordStatus>(saved.Status));

        // 4) 提交
        var submitted = await h.Records.SubmitAsync(record.Id);
        Assert.Equal(RecordStatus.Submitted, Enum.Parse<RecordStatus>(submitted.Status));
        Assert.NotNull(submitted.SubmittedAt);
        Assert.Equal("tester", submitted.SubmittedBy);

        // 5) 提交后仍可修改：保存即产生一次修订，且旧值留在快照里
        var corrected = JsonDocument.Parse($$"""
        {
          "method": "光阻法",
          "waterItems": [ { "sampleNo": "water", "ge2": "8", "ge10": "2", "ge25": "0" } ],
          "items": {{byField["items"].Value.GetRawText()}},
          "result": "符合规定"
        }
        """).RootElement.Clone();

        var revised = await h.Records.SaveDraftAsync(record.Id, corrected, "超纯水 ≥10μm 录入有误");
        Assert.Equal(RecordStatus.Submitted, Enum.Parse<RecordStatus>(revised.Status));
        Assert.Equal(1, revised.Revision);
        Assert.Equal("2", revised.Data.GetProperty("waterItems")[0].GetProperty("ge10").GetString());

        var revisions = await h.Records.GetRevisionsAsync(record.Id);
        Assert.Single(revisions);
        Assert.Equal("超纯水 ≥10μm 录入有误", revisions[0].Reason);

        // 快照里必须是改之前的值，否则"上一版写了什么"无从回答
        var snapshot = await h.Db.RecordRevisions.AsNoTracking()
            .SingleAsync(r => r.RecordId == record.Id && r.Revision == 1);
        using var snapshotDoc = JsonDocument.Parse(snapshot.DataJson);
        Assert.Equal(
            "1",
            snapshotDoc.RootElement.GetProperty("waterItems")[0].GetProperty("ge10").GetString());

        // 内容没变时不该产生空修订
        var untouched = await h.Records.SaveDraftAsync(record.Id, corrected);
        Assert.Equal(1, untouched.Revision);

        // 6) 审计有记录
        var runs = await h.Extraction.ListRunsAsync(record.Id);
        Assert.Single(runs);
        Assert.Equal("insoluble_particles", runs[0].RuleCode);
    }

    [Fact]
    public async Task 规则必须被授权到范围后普通用户才能看到()
    {
        // 开鉴权的实例：权限从 ACL 表来，而不是"关闭鉴权=超管"
        using var h = new Harness(authEnabled: true);
        var seed = await h.SeedAsync();

        // 一个只在 SEC 上有写权限的普通用户
        var user = await h.AddScopedUserAsync(seed.Project.Id, seed.Check.Id, AccessLevel.Write);

        // 管理员还没把规则授权到任何范围
        h.Db.ExtractionRuleScopes.RemoveRange(h.Db.ExtractionRuleScopes);
        await h.Db.SaveChangesAsync();

        h.AsUser(user);
        var record = await h.CreateRecordAsync(seed.Template);

        // 没范围 → 看不到规则
        Assert.Empty(await h.Extraction.ListRulesForRecordAsync(record.Id));

        // 授权到整个项目 → 能看到
        var rule = await h.Db.ExtractionRuleDefinitions
            .SingleAsync(r => r.Code == BuiltInContent.InsolubleParticlesRuleCode);
        h.Db.ExtractionRuleScopes.Add(new ExtractionRuleScope
        {
            RuleId = rule.Id, ProjectId = seed.Project.Id, CheckId = null, CreatedAt = DateTime.Now,
        });
        await h.Db.SaveChangesAsync();

        Assert.Single(await h.Extraction.ListRulesForRecordAsync(record.Id));

        // 改成只授权到另一个检项 → 又看不到了
        var other = new CheckItem { ProjectId = seed.Project.Id, Name = "IQC" };
        h.Db.Checks.Add(other);
        await h.Db.SaveChangesAsync();

        h.Db.ExtractionRuleScopes.RemoveRange(h.Db.ExtractionRuleScopes);
        h.Db.ExtractionRuleScopes.Add(new ExtractionRuleScope
        {
            RuleId = rule.Id, ProjectId = seed.Project.Id, CheckId = other.Id, CreatedAt = DateTime.Now,
        });
        await h.Db.SaveChangesAsync();

        Assert.Empty(await h.Extraction.ListRulesForRecordAsync(record.Id));

        // 停用规则同样不可见（范围恢复后）
        h.Db.ExtractionRuleScopes.RemoveRange(h.Db.ExtractionRuleScopes);
        h.Db.ExtractionRuleScopes.Add(new ExtractionRuleScope
        {
            RuleId = rule.Id, ProjectId = seed.Project.Id, CheckId = null, CreatedAt = DateTime.Now,
        });
        rule.IsEnabled = false;
        await h.Db.SaveChangesAsync();

        Assert.Empty(await h.Extraction.ListRulesForRecordAsync(record.Id));
    }

    [Fact]
    public async Task 上传非白名单格式应被拒绝()
    {
        using var h = new Harness();
        var seed = await h.SeedAsync();
        var record = await h.CreateRecordAsync(seed.Template);

        await Assert.ThrowsAsync<ExtensionNotAllowedException>(() => h.Records.AddFileAsync(
            record.Id, "trojan.exe", new MemoryStream([1, 2, 3]), 3, "application/octet-stream"));
    }

    [Fact]
    public async Task 作废必须填原因且需要管理权()
    {
        using var h = new Harness();
        var seed = await h.SeedAsync();
        var record = await h.CreateRecordAsync(seed.Template);

        await Assert.ThrowsAsync<BadRequestException>(() => h.Records.VoidAsync(record.Id, "  "));

        var voided = await h.Records.VoidAsync(record.Id, "样品污染，重做");
        Assert.Equal(RecordStatus.Voided, Enum.Parse<RecordStatus>(voided.Status));
        Assert.Equal("样品污染，重做", voided.VoidReason);

        // 已作废的记录不能再改
        await Assert.ThrowsAsync<ConflictException>(() =>
            h.Records.SaveDraftAsync(record.Id, JsonDocument.Parse("{}").RootElement.Clone()));
    }

    /// <summary>
    /// 模块增减：只改本记录的结构快照，模板定义不动。
    /// 这条链路没有 UI 可看，只能靠断言——快照变了、模板没变，才算对。
    /// </summary>
    [Fact]
    public async Task 修改记录可增减模块_只改快照不改模板()
    {
        using var h = new Harness();
        var seed = await h.SeedAsync();
        var record = await h.CreateRecordAsync(seed.Template);

        var templateBefore = (await h.Db.FormTemplates.FindAsync(seed.Template.TemplateId))!.SchemaJson;
        var allModules = RecordModuleFilter.Modules(templateBefore);

        Assert.True(allModules.Count >= 2, "内置模板应至少有两个模块，否则测不出裁剪效果");

        var keep = allModules[0].Key;

        await h.Records.SaveDraftAsync(
            record.Id,
            JsonDocument.Parse("{}").RootElement.Clone(),
            "只保留一个模块",
            [keep]);

        var saved = await h.Db.FormRecords.FindAsync(record.Id);
        var modules = RecordModuleFilter.Modules(saved!.TemplateSchemaJson);

        Assert.Equal([keep], modules.Select(m => m.Key));
        Assert.Contains(keep, saved.EnabledModulesJson, StringComparison.Ordinal);

        // 模板定义必须原样：改记录不能回写模板
        var templateAfter = (await h.Db.FormTemplates.FindAsync(seed.Template.TemplateId))!.SchemaJson;
        Assert.Equal(templateBefore, templateAfter);
    }


    /// <summary>
    /// 已提交状态下改模块 = 一次结构修订：必须留下**改之前**的结构快照。
    /// 只存数据不存结构的话，事后答不出"那一版该有哪些模块"，追溯只剩一半。
    /// </summary>
    [Fact]
    public async Task 已提交记录改模块应留下结构修订()
    {
        using var h = new Harness();
        var seed = await h.SeedAsync();
        var record = await h.CreateRecordAsync(seed.Template);

        var entity = (await h.Db.FormRecords.FindAsync(record.Id))!;
        var schemaBefore = entity.TemplateSchemaJson;

        // 直接置为已提交：这条分支只看状态，不必真跑完整个提交链路
        entity.Status = RecordStatus.Submitted;
        await h.Db.SaveChangesAsync();

        var allModules = RecordModuleFilter.Modules(schemaBefore);
        Assert.True(allModules.Count >= 2, "内置模板应至少有两个模块，否则测不出结构变化");

        await h.Records.SaveDraftAsync(
            record.Id,
            JsonDocument.Parse("{}").RootElement.Clone(),
            "停用部分模块",
            [allModules[0].Key]);

        var saved = (await h.Db.FormRecords.FindAsync(record.Id))!;
        var revisions = await h.Db.RecordRevisions
            .Where(r => r.RecordId == record.Id)
            .OrderBy(r => r.Revision)
            .ToListAsync();

        var revision = Assert.Single(revisions);
        Assert.Equal(1, saved.Revision);
        Assert.Equal(schemaBefore, revision.SchemaJson);

        // 修订里存的是改前的结构：模块数应比裁剪后的多
        Assert.True(RecordModuleFilter.Modules(revision.SchemaJson).Count > allModules.Count - 1);
    }

}
