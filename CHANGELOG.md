# 更新日志

本文件记录 DZJLB（检验记录 / ELN）的版本变化。
格式参照 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，版本号遵循语义化版本。

---

## [Unreleased]

本轮不动业务逻辑，只补「能不能被验证」这件事。

### 工程

- **新增 CI**（`.github/workflows/ci.yml`）：每次推送跑后端 restore / build / test
  全解决方案，并在干净 node 环境真实构建前端（`npm ci && npm run build`，产出
  `wwwroot` 制品）。此前仓库零 CI，前端从未在真实 node 环境构建过。
- **桌面三项目纳入解决方案**：`Dzjlb.Desktop` / `Dzjlb.Desktop.Core` /
  `Dzjlb.Desktop.Core.Tests` 此前不在 `Dzjlb.sln` 内，`dotnet build` 与 `dotnet test`
  都看不见它们——桌面插件的编译错误要等 `scripts/build-plugin.sh` 打到才暴露，
  其中 **76 项单元测试从未执行**。测试基线由 209 项升至 **285 项**（Core 80 +
  Api 129 + Desktop.Core 76）。代价是解决方案构建多带一个 self-contained win-x64
  项目（实测约 +15s），已在该 csproj 注释中写明。
- **行尾规范化**：历史 blob 里 0003 迁移、`ModelSnapshot` 与 6 个 `.py` 是 CRLF，
  与 `.gitattributes` 的 `eol=lf` 冲突，导致任何一次克隆都「刚检出就 9 个 modified」。
  补 `* text=auto eol=lf` 与 `.cs/.csproj/.props/.vue/.yml` 等漏项后全库 renormalize。
- 新增 `.editorconfig`，编辑器侧与仓库侧口径一致。
- 修 `PathGuardTests` 两处 `CS8604` 可空引用告警，Release 构建零告警。

### 迁移工具链

- **恢复 `dotnet ef migrations add`**：根因是 EF Core 8 的脚手架用 `id.Substring(15)`
  取迁移名（假定 ID 为 14 位时间戳 + 下划线），而 `0003_AddAuth` 只有 12 字符，
  于是 0005 之后只能手写、`ModelSnapshot` 停在 Auth 之前的模型。
  改法：0003 的 ID 与类名改为 `AddAuthSchema`（16 字符），并在
  `DatabaseInitializer` 于 `Migrate()` 之前把已部署实例的
  `__EFMigrationsHistory` 旧行改写为新 ID——只动账本、不动数据，且幂等。
  不改写会让 EF 认为 0003 未应用并重跑 `AddColumn`，升级直接失败。
- **`ModelSnapshot` 按当前模型重建**：实体从 12 个补到 19 个（新增
  FormTemplates / FormRecords / RecordFiles / RecordRevisions /
  ExtractionRuleDefinitions / ExtractionRuleScopes / ExtractionRuns）。
  验证方式：重建后再跑 `migrations add`，生成的迁移 Up/Down 均为空。
- 新增测试「旧迁移 ID 应在 Migrate 前改写为新 ID 而非重跑建表」，
  模拟 0003_AddAuth 时代的账本升级，断言不重复建表且 Auth 表仍在。

### 文档

- `README` / `docs/STATUS.md` 的测试数（189 → 285）、迁移范围（0001–0006 →
  0001–0007）与过期待办同步；新增「十、工程基线」记录本地环境约束：
  终端侧文档加密驱动会把 `node.exe` 写出的文件落盘加密，导致本机无法构建前端。

---

## [1.0.0] - 2026-12-07

首个 DZJLB 正式版本：产品形态从「模板文件管理」转为 **ELN（电子实验记录）**。
原 OfficeTool 文件管理能力保留为「历史文件」只读入口，已有数据不迁移、不删除。

### 新增

**在线模板与记录**
- 表单设计器：分区 → 字段 → 表格列三级结构，字段类型覆盖单行文本 / 多行文本 / 数字 /
  日期 / 日期时间 / 下拉（含多选）/ 勾选 / 表格 / 混合块；实时预览，服务端权威校验。
- 模板版本化：结构真变化才升版本；记录持有**创建时的 schema 快照**，
  模板日后升级不影响历史记录的渲染与校验。
- 记录：草稿可半成品保存 → 提交前全量校验 → 提交后成为正式记录；
  记录号 `项目-检项-日期-序号`，唯一索引兜底并发。
- 记录支持**提交后修订**：每次在已提交状态下保存，先留存改前快照、修订号 +1；
  修订历史可查时间、修改人、说明；内容未变不产生空修订。
- 作废：需管理权限 + 必填原因，保留留痕、不可恢复。

**PDF 提取**
- 上传仪器导出的 PDF，按内置规则抽取字段候选值，人工确认后填入记录；
- PdfPig 按视觉行重建文本（中文之间不插空格、表格行不被拼接）；
- 规则引擎只吃纯文本（labelValue / regex / tableRows 三种抽取器 + 全角归一化 +
  结论同义词映射），与 PDF 读取解耦，便于单测；
- 每次解析落审计：状态、命中字段数、命中片段、截断原文。

**提取规则治理**
- 规则是**产品内置资产**，随版本发布；管理员只能启停、编辑 JSON、划分生效范围，
  不再由用户上传；
- 生效范围支持项目级（整项目）与检项级，`CheckId IS NULL` 语义与 ACL 一致；
- 内置「不溶性微粒」模板与规则（幂等播种，可升级，不动用户自建内容）。

**表格能力（对齐真实检验记录版式）**
- 两级表头：列可设「表头分组」，相邻同组列合并成跨列父表头（修约前 / 修约后）；
- 固定行：行标签由模板定义（进针数 1/2/3、平均值…），填写时不可增删行，
  提交校验行数一致；
- 自动计算行：平均值 / RSD / 合计 / 最小值 / 最大值，只对数值列计算、**不落库**、随数据重算；
- 修约口径：不修约 / 四舍六入五成双 / **单向只进不舍 ↑** / 单向只舍不进 ↓，
  可按行设置小数位（`-1` 表示原值输出）。

**打印**
- 独立打印页（`#/print-record?id=N`）：A4 版式、抬头信息表、按 schema 快照渲染只读值、
  签署栏（检验人 / 复核人 / 日期）；打印时隐藏导航与按钮，表格跨页不截断行。

**Excel 粘贴**
- 表格单元格 `Ctrl+V` 直接粘贴 Excel 区域：解析 TSV（兼容引号包裹的多行单元格），
  从当前格填充；自由行表格自动补行，固定行表格只填不扩行并提示忽略行数；
  数字列转数值、勾选列识别 是 / √ / 1 / true。

**权限与账号**
- 权限等级（只读 / 写 / 管理）＋ 用户组 ＋ 项目/检项范围；ACL 过滤下推到 SQL，
  分页 total 正确；
- 本地账号与域账号（Negotiate + LDAP 组解析）双通道；
- 首次登录强制改密（服务端中间件，未改密只放行 `/api/auth/*`）；
- 访问令牌（外部工具/脚本用）、操作日志（含 IP 与 UA）、回收站、历史文件只读页。

### 变更（含不兼容项）

- **项目改名：OfficeTool → DZJLB**。所有识别特征同步更换，避免与文件管理线
  （`officetool-web`）在同一台机器 / NAS 上撞车：
  服务 `Dzjlb`、目录 `C:\Dzjlb` / `C:\DzjlbData`、数据库 `dzjlb.db`、
  Cookie `Dzjlb.Auth`、密钥环应用名 `Dzjlb`、协议 `dzjlb://`、日志 `dzjlb-*.log`、
  镜像/容器/卷 `dzjlb`、群晖目录 `/volume1/docker/dzjlb`。
- **提交后不再冻结**：改为可修改 + 修订留痕（原「只能作废重开」取消）。
- 默认品牌名去掉「ELN」字样，界面统一为「DZJLB 检验记录」。
- 顶栏重构为三层：胶囊导航（记录中心 / 模板库 / 历史文件 / 回收站）、
  「管理」下拉（用户 / 组 / 授权 / 提取规则）、账号菜单（令牌 / 改密 / 退出）。

### 修复

- 上传体积上限统一：删除端点上写死的 200MB，改由过滤器按 `Upload:MaxSizeMB` 施加，
  超限一律 **413**（原先会先过端点限制再被服务器拒，用户拿到无关的 500）。
- 模板列表时间语义：展示「修改时间」却按创建时间筛选/排序；日期区间右端点补到当天最后一刻。
- 首次改密由服务端强制（原先只靠前端弹窗，curl 可绕过）。
- 项目级授权补数据库级唯一约束（`CheckId IS NULL` 的过滤唯一索引 + 迁移 0004）。
- 设计器：选项输入无法回车新增第二项、行尾空格被吞；表格下拉列缺选项输入框导致模板存不了；
  单行文本未占满整行。
- 路由 `navigate()` 丢弃 query 参数，导致「编辑模板 / 打开记录」进的是空白新建页。
- 混合块内嵌控件占位符与控件不匹配时保存被拦并指出具体 key。
- 表格计算行把空格子当 0，未填数据时「平均值」显示 0。
- 部署：`entrypoint.sh` 因 `core.autocrlf` 被转成 CRLF → 容器无限重启（补 `.gitattributes`）；
  Windows 安装脚本 5 个阻断缺陷（UTF-8 BOM、仓库根推导、sc.exe 参数、服务缺少 DOTNET_ROOT、
  升级脚本语法错误）；防火墙规则名改为跟随服务名。
- 群晖构建 `NU1301`：支持 `NUGET_SOURCE` 镜像 + `build.network: host`（宿主机网络）。
- 路径穿越加固：符号链接 / 目录联接逃逸检查；审计 IP 不再无条件采信 `X-Forwarded-For`
  （`Security:TrustedProxies`）；Cookie `Secure` 可配。

### 部署

- 两种形态并存：
  - **Docker**（群晖 / 任意 Linux）：`dzjlb:1.0.0`，健康检查内置，命名卷持久化状态/密钥/日志；
  - **Windows 原生**：`scripts/windows/install.ps1` 一键发布 + 注册 Windows 服务（开机自启、
    崩溃重启）+ 防火墙 + 健康检查；`upgrade.ps1` 自动备份数据库（保留 5 份）；`uninstall.ps1` 默认保留数据。
- 数据库迁移 **0001 – 0007**，空库与旧库（含 `0002` 时代的老库）均顺序应用通过。

### 升级注意

1. 从旧版本（OfficeTool）升级：数据库文件需从 `officetool.db` 改名为 `dzjlb.db`（内容不变），
   详见 `docs/deployment-synology.md` 第七之二节、`docs/deployment-windows-native.md` 迁移一节。
2. 所有用户需**重新登录一次**：Cookie 名与 Data Protection 应用名都变了（账号密码不受影响）。
3. 迁移 `0007` 会给 `FormRecords` 加 `Revision` 列并新建 `RecordRevisions` 表；
   升级前建议按脚本默认行为备份数据库。
4. 若配置过 LDAP 机器账号密码（加密存储），改名后密钥环应用名变化会导致无法解密，
   需在管理界面重新填一次。

### 已知限制

- 扫描件 PDF（无文本层）无法提取数据，需 OCR 或人工填写；
- 中文 PDF 的抽取质量取决于仪器导出时的字体嵌入（ToUnicode）；
- 固定行表格不能临时加行，确需调整请改模板（旧记录按各自快照渲染，不受影响）；
- 计算行只处理数值列；混合块的打印依赖作者在 `content` 里写占位符；
- 迁移文件为手写（脚手架对本仓库的序号式 Id 报错），`ModelSnapshot` 未同步。

---

## 版本索引

| 版本 | 日期 | 说明 |
|---|---|---|
| 1.0.0 | 2026-12-07 | 首个 DZJLB 版本（ELN 主线、双部署、打印/修订/表格/粘贴/修约） |
