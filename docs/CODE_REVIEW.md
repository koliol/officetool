# DZJLB 代码审查报告

> 审查日期：2026-12-14 · 审查角色：火眼眼（Code Reviewer）
> 审查范围：`src/` 全部后端与桌面端、`web/src` 前端、`tests/` 测试；以 `README.md`、`docs/HANDOFF.md`、`docs/STATUS.md`、`docs/design/*` 为背景基线。
> 关注维度：正确性、安全性、可维护性、性能、测试覆盖。

---

## 一、总体印象

这是一份**质量明显高于同类内网工具**的代码库。作者明显有"把最容易静默失效的地方钉死"的工程直觉：身份票与库状态逐请求一致性校验、权限缓存的大小写陷阱与纪元失效、"最后一个超管不能锁死"、路径的双层逃逸防护、上传的原子落盘、提取的"建议式 + 全程审计"。注释不是复述代码，而是解释**为什么这么写**和**不这么写会出什么事故**——这是很成熟的维护习惯。测试也很扎实（43 个测试文件、751 个断言，含"反射有效性自检"和"匿名端点白名单钉死"这类元测试）。

**核心 concern 集中在一点：服务层的授权判定覆盖不一致。** 大部分服务把判权放在服务层（正确的做法），但有三个较新的服务/控制器（实体回收站、项目信息、仪器台账）完全绕过了这套机制。在**关闭鉴权的内网可信形态**下这不是问题；但在**启用鉴权的多用户部署**（项目已完整实现 SSO + 四级 ACL，显然是针对这种形态）下，这是可利用的越权（OWASP A01）。下文 🔴 项均以此为前提。

| 级别 | 数量 | 主题 |
|---|---|---|
| 🔴 Blocker | 3 | 三个服务/控制器的服务层授权缺失（越权） |
| 🟡 Suggestion | 6 | 登录限流、正则超时、协议路径白名单、CORS、提交语义与文档不一致、重试/内存细节 |
| 💭 Nit | 3 | 未使用局部变量、记录号生成、令牌密码字符偏置 |
| ✅ 亮点 | 12 | 见第六节 |

---

## 二、🔴 Blockers（必须修复）

### 🔴 1. 实体回收站：全部操作无授权校验，可越权删除/恢复任意记录、模板、规则

**位置**：`src/Dzjlb.Api/Services/EntityTrashService.cs`（全文）、`src/Dzjlb.Api/Controllers/TrashItemsController.cs`（全文）

**现象**：服务构造函数只注入 `AppDbContext` 与 `RequestContext`（仅用于记 `DeletedBy`/`UpdatedBy` 审计名），**没有任何 `IAccessControlService` 依赖**，也没有 `Require*`/`LevelOf`/`IsSystemAdmin` 判定。任何已认证用户（哪怕无任何 ACL 条目）都可以：

- `MoveTemplateAsync`（L28）/ `MoveRuleAsync`（L55）/ `MoveRecordAsync`（L69）：把任意实体移入回收站；
- `RestoreAsync`（L109）：恢复任意条目；
- `PurgeAsync`（L224）：彻底删除任意条目（不可恢复）；
- `ListAsync`（L89）：列出全部回收站条目，无可见性过滤。

**为什么这是问题**：项目里有一套**现成的正确范本**——文件回收站 `TrashService` 有 `RequireTrashAccessAsync`（要求 Manage 级，L35-48）和列表 scope 过滤（L120-124）。实体回收站新加时没套用。更具体的危害：`FormRecordService.VoidAsync`（L491-497）要求 **Manage 级** 才能作废记录，而 `MoveRecordAsync` 只拦"已提交"状态（L74），一个有 Write 权限的普通用户可以直接把**别人检项下的草稿记录**删掉，绕过作废的管理级门槛。前端把这些端点挂在 `admin: true` 页面（`TrashItemsView.vue`），但前端守卫不构成服务端防护——直接调用 API 即可绕过。

**建议**：
- 服务注入 `IAccessControlService` + `RequestContext`，参照 `TrashService.RequireTrashAccessAsync` 为 Move/Restore/Purge 增加判权（记录按 `record.CheckId` 判 Manage；模板/规则用 `RequireTemplateMaintainerAsync` 同档的 RuleManage）；
- `ListAsync` 按 `current.NeedsCheckFilter` / `AllowedScopes` 过滤，与文件回收站一致；
- 补一组越权测试：普通用户对上述方法的调用应抛 `AccessDeniedException`。

---

### 🔴 2. 项目信息：读写全部无授权、无可见性过滤，共享参数可被任意用户篡改

**位置**：`src/Dzjlb.Api/Services/ProjectInfoService.cs`（`GetMatrixAsync` L20、`CreateFieldAsync` L51、`SaveValuesAsync` L96、`ImportAsync` L165）、`src/Dzjlb.Api/Controllers/ProjectInfoController.cs`（全文）

**现象**：服务只注入 `AppDbContext` 与 `RequestContext`（仅审计用途），四个公开方法**零判权**；`GetMatrixAsync` 返回**所有项目**的信息矩阵，未按当前用户可见项目裁剪。任何已登录用户可新增列、修改任意项目的任意信息值、批量导入。

**为什么这是问题**：这里存的是消光系数、密度一类**会被下游用于检测结果计算的参数**（需求文档 D1/D2 提到计算引擎会用到这类值）。一个只读用户就能篡改它们，属于数据完整性风险，后果比"看到不该看的数据"更严重。前端 `/database/project-info` 标了 `admin: true`，同样只是 UI 守卫。该服务**没有任何对应测试文件**，越权不会被现有测试发现。

**建议**：写操作要求系统管理员或 Manage 级（新建列/导入建议直接限超管）；`GetMatrixAsync` 按 `access.AllowedCheckIds` 对应的项目集合过滤；补越权与可见性测试。

---

### 🔴 3. 仪器台账：CRUD 与导入分支无授权，任何登录用户可改全公司设备档案

**位置**：`src/Dzjlb.Api/Controllers/InstrumentsController.cs`（`Create` L97、`Update` L131、`SyncDetectorsAsync` L169）、`src/Dzjlb.Api/Services/ImportService.cs`（`ImportInstrumentAsync` L251）

**现象**：`InstrumentsController` 直接依赖 `AppDbContext`，`Create`/`Update` 无任何判权；任何已认证用户可增删改仪器型号、编号、常用名、检测器、适用检项。统一导入里其余四类都有下游判权（项目→超管、检项→项目 Manage、模板→RuleManage、规则→RuleManage），**唯独 `ImportInstrumentAsync` 直接写库绕过判权**。`tests/Dzjlb.Api.Tests/InstrumentsTests.cs` 无任何权限相关断言。

**为什么这是问题**：仪器信息与提取规则的 instrumentKind 匹配、记录字段填写直接关联（HANDOFF 第十节：规则命中看项目/检项，仪器用于下拉与打印）。篡改设备档案会污染记录语义与规则选择。

**建议**：`Create`/`Update` 要求 RuleManage 或系统管理员；`ImportInstrumentAsync` 改为委托给一个有判权的仪器服务（与其余四类导入对齐）；在 `InstrumentsTests` 增加越权用例。

> 关于以上三项的统一建议：与其逐个补丁，更稳妥的是抽一个服务层判权入口（如 `RequireManageAsync(checkId)` / `RequireRuleManageAsync()`），让三个服务复用，并在 `EndpointSecurityTests` 之外**新增一组"服务层操作授权"测试**，防止下一個新服务再次漏判。

---

## 三、🟡 Suggestions（应修复）

### 🟡 4. 登录接口无限流、无失败锁定、无失败审计
`AuthController.Login`（L137-171）与 `UserDirectory.ValidateLocalAsync`（L137）对密码尝试次数没有任何限制。引导生成的超管初始密码会打印在启动日志中（`EnsureBootstrapAdminAsync` L197-199），若日志可被更多人员读取，暴力破解成本进一步降低。
**建议**：加基于 `IP + 用户名` 的失败计数与短时锁定（内存计数即可，无需新表），失败写审计日志；成功/失败均记录来源 IP（`RequestContext` 已具备可信代理解析能力）。

### 🟡 5. 提取规则正则无超时保护（ReDoS）
`src/Dzjlb.Core/Services/ExtractionRule.cs`：`Compile`（L283）及 `new Regex` / `Regex.Match` / `Regex.IsMatch`（L618、771、776、1097、1108、1114）均为 `new Regex(pattern, RegexOptions.CultureInvariant)`，**未设置 matchTimeout**。规则来自导入包，可能含灾难性回溯模式（如 `(a+)+$`）；规则是共享服务，一次长文本解析可长时间占满 API 进程 CPU。
**建议**：统一用带 `TimeSpan` 超时的构造（如 `new Regex(pattern, options, TimeSpan.FromSeconds(1))`），导入校验阶段用 `Regex.TryMatch` 兜底，超时转成 `InvalidRuleException` 并给出可诊断信息。

### 🟡 6. 桌面协议 `dzjlb://open?path=` 无根目录白名单
`ProtocolUriParser.Parse`（L48-138）对路径做了严格的语法校验（协议名、控制字符、百分号转义），但**未校验路径是否位于配置的数据根内**；`Program.RunOpen`（L65）把结果交给 `FileLauncher.TryOpen`（`FileLauncher.cs` L22，`UseShellExecute=true`）直接用 Shell 打开。任意网页可用 `<a href="dzjlb://open?path=C:\...\evil.exe">` 诱导插件以当前用户权限打开本地文件或程序。
**缓解因素**：需用户主动点击，内网场景，Windows 自定义协议本身信任模型较弱。
**建议**：打开前把 `path` 规范化并与配置的 `ClientDataRoot`/`ClientTemplatesRoot`（或仅允许 UNC）比对，拒绝越界路径；解析器测试已覆盖格式，补几条"越界路径"用例即可。

### 🟡 7. CORS 全放行
`Program.cs` L336-340：`AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()`。配合 Bearer 令牌（若被前端 JS 持有）与 API 性质，跨站页面可构造请求。Cookie 为 `SameSite=Lax` 已挡住跨站 Cookie，内网场景风险有限；`STATUS.md` 也把 IP 白名单列为二期。
**建议**：收窄为配置的允许来源列表；若短期不改，至少在部署文档里明确"不要从此形态暴露到公网"。

### 🟡 8. "提交后不可改"的文档承诺与实现不一致
`README.md` L8/L142 写"提交后不可改，只能作废重开"；但 `FormRecordService.SaveDraftAsync`（L407-431）实现了"已提交保存 = 修订快照"，`SubmitAsync`（L463-466）也明确提示"如需更正直接在记录页修改，系统会保留修订快照"。`docs/design/experiment-record-requirements.md` B3 说"记录内可改内容"。
**为什么值得修**：如果有人依据 README 的"不可篡改"承诺做审计或合规判断，会与实现产生实质冲突。这是**文档缺陷**而非代码缺陷（当前实现更实用）。
**建议**：更新 README 该表述为"提交后仍可修订，每次修改保留改前快照；不可回到草稿、不可删除已提交记录（须先作废）"。

### 🟡 9. `NextRecordNoAsync` 全量拉取 + 无锁发号
`FormRecordService.NextRecordNoAsync`（L728-750）取同前缀全部记录到内存解析尾号，再靠唯一索引 + 5 次重试兜并发。单项目单日量小，风险低；但数据增长后会退化为全表扫描，且尾段非数字的记录被静默跳过。
**建议**：改用 SQL 侧 `MAX(CAST(...))`（注意 SQLite 转换语义）或独立的发号表 + 事务，避免全量拉取。

---

## 四、💭 Nits（可选）

- 💭 **未使用的局部变量**：`FormRecordService.AddFileAsync` L539、`DeleteFileAsync` L601 的 `var level = RequireLevel(...)` 赋值后从未使用。直接调用 `RequireLevel(...)` 即可，消除编译警告。
- 💭 **令牌/密码字符偏置**：`UserDirectory.GeneratePassword` L218 用 `bytes[i] % alphabet.Length`（alphabet 长 56，256 % 56 ≠ 0），存在极轻微模偏置；16 字符强度下可忽略。追求严谨可用拒绝采样。
- 💭 **`UniqueFileName` 上限**：`FormRecordService` L762 循环到 998 即抛冲突；对于"同目录同文件名后缀"的边界场景略紧，建议改为 `while` 递增无硬上限（或明确文档化上限）。

---

## 五、测试覆盖观察

- **强项**：751 个断言覆盖提取规则引擎、路径安全、权限解析、记录状态机、上传分阶段落盘等核心路径；`EndpointSecurityTests` 用反射 + 集合相等把匿名端点白名单钉死，并有"反射确实扫到东西"的自检——这是很棒的防退化设计。
- **缺口**：正是三个 🔴 越权点——`EntityTrashService`、`ProjectInfoService` 无测试文件，`InstrumentsTests` 无权限断言。现有测试偏向"功能是否正确"，缺少"越权是否被拒"这一类安全断言。
- **建议**：补一组**跨角色越权测试**（普通用户 / 只读用户 / 无授权用户分别对上述服务写操作的调用应被拒），与白名单测试形成互补。

---

## 六、亮点（值得保留与推广）

1. **票↔库一致性**：`SecurityStamp` 派生值 + `OnValidatePrincipal` 每请求回查（`Program.cs` L162-193），停用/改密/撤超管**立即生效**，而非等 Cookie 自然过期。
2. **防账号枚举**：登录失败统一 `invalid_credentials`（`AuthController` L154-156）；SSO 撞本地账户显式拒绝（`UpsertAdUserAsync` L47-55），堵住"同名接管超管"。
3. **ACL 细节**：缓存键大小写归一化后仍核对真实登录名（`AccessControl` L219）、全局失效用纪元换键（L279-296）、组禁用联动授权失效（`BuildAsync` L309-321）。
4. **超管自救**：`RefuseIfSelfLockoutAsync`（`AdminService` L954）拒绝把最后一个可用超管锁死。
5. **路径安全双层**：`PathGuard` 字符串前缀校验 + 逐段符号链接逃逸检查（L102-147），并放行"指回根内"的合法 junction。
6. **令牌安全**：SHA-256 存储、明文只返回一次、吊销即时清正向缓存、改密全量吊销（`ApiTokens`）。
7. **异常语义**：`ApiExceptionMiddleware` 把领域异常映射到 400/403/404/409/413/502/503，生产环境不回传内部细节（L49-50）。
8. **上传原子性**：`StagedUpload` 先写 `.part`、以磁盘真实大小复核、`MoveFile(overwrite:false)` 转正，失败清理——杜绝半截文件被同步误认。
9. **提取建议式设计**：只产候选值、必须人工确认、每次解析落审计、原文截断（`ExtractionService`）。
10. **规则 scope 正确落地**：从 `ExtractionRuleScopes` 表读取、检项级覆盖项目级、并列需人工指定（对应 HANDOFF 第十节的踩坑修复）。
11. **启动期自愈**：DI `ValidateOnBuild`（`Program.cs` L320-324）、存储根可写探测、EnsureCreated 旧库自动 Baseline。
12. **工程细节**：未知 `/api/*` 显式 JSON 404 不被 SPA 吞、SPA 回退端点显式 `AllowAnonymous`（`Program.cs` L444-451）——这类注释里记录的"真实踩过的坑"非常有价值。

---

## 七、建议的修复顺序

1. **先堵三个越权**（🔴 1/2/3）：抽公共判权入口 → 三个服务接入 → 补越权测试。这是唯一"可利用"的一类问题。
2. **补测试防线**：为上述服务增加跨角色授权测试，避免新服务再次漏判。
3. **收敛外网面**：正则超时（🟡5）、协议路径白名单（🟡6）、CORS 收窄（🟡7）、登录限流（🟡4）。
4. **文档与清理**：更新 README 提交语义（🟡8）、处理 3 个 nit。

> 边界说明：本报告基于静态代码审查与项目文档，未运行 `dotnet test` 或实机压测。🔴 项的实际影响以"启用鉴权的多用户部署"为前提；在 `Auth:Enabled=false` 的内网可信形态下，这些端点按设计本就全放行。所有结论均可按上文文件/行号复核。
