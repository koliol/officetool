# 交接摘要（2026-12-11）

> 给新会话用：读完这一页即可接上，不必回看对话。

## 一、系统定位（已确认，不要再改方向）

不是合规 ELN，而是**记录打印器 + 结果计算器**：
开始实验 → 生成记录 → **空白打印** → 粘贴纸质 → 上传结果文件 → 识别计算 → **打印结果页** → 粘贴。

派生规则：单元格级留白（表头/标签照打）、结果页不带记录号、模块可在记录内增减但模板不动、
识别结果只给最终表格不给中间态。

## 二、已完成（线上 `80fce00`，测试 350 全绿）

| 能力 | 说明 |
|---|---|
| 模板归属 | `Scope=Platform/Project` + `ProjectId`，列表按项目过滤（迁移 0008） |
| 规则范围 | `ScopeJson` 四维 + `Priority`；`RuleScopeMatcher` 打分选规则，并列则 409 |
| 记录模块开关 | `EnabledModulesJson` + 快照裁剪 + 结构修订（迁移 0009/0010） |
| 打印 | 页头页脚水印已去；`printBlank` 留白；横线宽度按类型分档（文字/rpm 宽、μl/℃/min 窄） |
| 仪器台账 | 表 + 迁移 0011 + 接口 + 管理页（无删除，只有停用） |
| 导入 | 模板 `POST /api/form-templates/import`、规则 `POST /api/admin/extraction-rules/import`，**均幂等** |
| 去内置化 | 启动播种已注释；库中模板 3 个、规则 1 条，全部 `IsBuiltIn=false` |

## 三、导入包

`import-package/`（**已 gitignore，不进公开仓库**）：3 个模板 + 1 条规则 + manifest。
格式即"导入模板样板"，可直接用于 `下载导入模板` 功能。

已验：清库（6→0/4→0）→ 导入（3 个 201 v1）→ 规则（200）。备份：`/tmp/dzjlb-before-clear-20261211-101123.db`。

## 四、待做（按依赖顺序）

1. **统一导入 API** `/api/import/{kind}`：项目/检项/模板/规则/仪器五类共用，
   `{ items: [...] }` 批量，逐条返回失败原因（部分成功要保留成功的），幂等按业务键。
   — 业务键：项目=名称、检项=项目+检项名、模板/规则=code、仪器=型号+编号。
   — 引用不存在的项目时该条失败，**不自动建项目**。
2. **导入 UI**：五处按钮 + 批量弹窗 + 下载导入模板。
3. **仪器增强**：返回按钮、`Alias` 常用名、`InstrumentDetector` 表（一机多检测器）、
   记录多选、打印用 `-` 连接。
4. **回收站**：见 `docs/design/trash-and-hard-delete.md`（快照式、内置项拒绝删除、30 天清理、不做临期提醒）。
5. 规则 scope 目前全为空（通配）——自动选规则实际未生效，需按项目/检项补 scope。

## 五、四个坑（重踩成本高）

1. **前端本机构建不可信**：`npm run build` 输出乱码（DLP 干扰），以 CI 为准。
2. **播种代码已注释但类还在**：`BuiltInContentSeeder` 仅供测试构造，切勿在 Program.cs 恢复调用。
3. **DLP 按写入进程加密**：node/curl 写文件会被加密（头 `87 7d 1c`），python/编辑器正常。
   只读查看不会加密。
4. **`dotnet ef` 不可用**（缺 hostfxr）：迁移一律手写 SQL，编号顺延（下一份 0012）。

## 六、迁移清单

0008 模板归属 · 0009 记录模块 · 0010 修订结构 · 0011 仪器台账 · 下一份为 0012。

## 七、验证方式

- 后端：`dotnet test Dzjlb.sln -c Release`（350 条）
- 前端：推上去看 CI
- 生产：`/api/health` + `docker logs dzjlb | grep -E 'Applying migration|已内置'`

## 八、2026-12-11 追加进展

**已上线并实测**
- 统一导入 `/api/import/{kind}`（projects/checks/templates/rules/instruments），批量 + 部分成功 + 幂等；
- 导入模板下载 `GET /api/import/{kind}/sample`（给可导入的示例，不是字段文档）；
- 导入 UI：`ImportPanel` 组件，已挂到 模板库 / 规则页 / 仪器台账；
- 仪器增强：`Alias` 常用名、`InstrumentDetector` 表（迁移 0012）、`/options` 增 aliases+detectors、
  多选检测器打印用 `-` 连接；
- DI 漏注册导致全 500 的坑已修，并开启 `ValidateOnBuild`（漏注册在启动时报错）。

**已验证的事实**
- 检项的名称同时是目录代号，**只能 ASCII**（SEC / NGLYCAN），中文名要放记录标题；
- 服务器 `git pull` 偶发 TLS 失败，加 `-c http.version=HTTP/1.1` 可解；
- `docker compose up -d --build` 有时不重建，需 `--force-recreate`。

**未完成**
- 回收站：已尝试实现（快照式 `EntityTrashItem` + 服务 + 端点 + 迁移 0013），
  但本地测试出现 `no such column "PurgeAfter"`（11 条 AccessControlTests 失败），
  原因未定位即整批回退。**排查方向**：`EntityTrashItem` 与既有文件回收站 `TrashItem`
  的表名映射冲突（EF 对 `TrashItem` 按实体名复数得 `TrashItems`），
  建议下一轮先给两者都显式 `ToTable`，再看迁移与 EnsureCreated 是否一致；
- 项目 / 检项的导入按钮（后端已支持，UI 未挂）；
- 规则 scope 仍全空（自动选规则实际未生效）。

## 九、2026-12-11 续：回收站已完成

**已上线并端到端验证**
- 实体回收站：`EntityTrashItem` + 迁移 0013 + `/api/trash-items`（列表 / 移入 / 恢复 / 彻底删除）；
- 30 天到期清除：`TrashPurgeWorker` 后台任务（启动 30 秒后先跑一次，之后每小时）；
- 页面 `/admin/trash-items`（管理导航「回收站」）；模板库与规则页各加「删除」按钮（内置项不显示）；
- 实测：移入 200 → 列表可见（剩余 29 天）→ 恢复 409（编码被占用，符合设计）→ 彻底删除 204。

**踩过的三个坑（都很贵）**
1. 新实体若与既有实体同名（`TrashItem`），EF 会把列合到一张表 → `no such column: PurgeAfter`。
   解决：独立类名 + 显式 `ToTable`。
2. 前端 `trashApi` 与文件回收站重名 → 重复声明，构建失败。实体回收站接口命名 `entityTrashApi`。
3. 用 `replace(锚点, ...)` 插入代码时，锚点若是 `async function f()` 的后半段，
   会残留一个孤立的 `async` 并让原函数失去 async；同一补丁重复执行还会造成重复声明。
   **改前端一定要先读原文，插入后立即核对上下文。**

**仍未完成**
- 规则 scope 全空，自动选规则实际不生效；
- 项目/检项导入按钮已挂到记录中心（未在更显眼处）；
- 模板 `optionsFrom` 的打印留白（型号打值、编号留白）仍需按模板配置。

## 十、规则 scope 已生效（示例：QL2637）

**范围的真实来源是 `ExtractionRuleScopes` 表**，不是规则上的 `ScopeJson`（历史遗留、从未写入）。
此前自动选规则按 ScopeJson 解析，等于把所有规则当通配，实际退化成"按优先级瞎挑"。
已改为读 scopes 表：一条规则多条范围逐条转候选，检项级比项目级更具体；无范围的是平台规则（通配）。

**示例配置**：规则 `insoluble_particles` → 范围 `QL2637`（项目级，checkId = null）。

**实测（线上）**
| 记录所属 | 结果 |
|---|---|
| QL2637 | 选中规则，报「还没有上传任何原始文件」（后续步骤失败，说明选择已通过） |
| test001 | 400「没有与当前项目/检项匹配的提取规则」 |

**怎么用**
- 管理 → 提取规则 → 生效范围：选项目（不选检项 = 整个项目生效；选检项 = 只对该检项生效）；
- 一条规则可加多条范围；不同规则范围重叠且同样具体时会要求人工指定，不会随便挑。
