# SOP 检验方法异同点对比工具

基于 DLP 加密的两所「各项目SOP情况列表」汇总表，经 COM 解密后入库，提供多项目并列异同点对比。

## 使用

服务已启动，浏览器访问：**http://127.0.0.1:8765/**

重新启动（如服务已停止）：

```bash
cd D:/WorkBoddy/DZJLB/tools/sop-compare
python server.py --port 8765
```

## 前端操作（紧凑视图）

1. 「检项（单选）」下拉：选择一个检项；
2. 「对比项目（多选）」下拉：Ctrl/Shift 多选项目（按一所/二所分组），可用「全选 / 清空」；
3. 点击「对比」：按方法值分行展示——**相同参数合并为一行**（行内列出采用该参数的所有项目），**不同参数各占一行**；无/不涉及的项目也单列一行。

结果表每行包含：参数（方法值，原始表述不同时附注）、类别标签、项目数与占比、采用该参数的项目清单（按所着色）。

接口：
- `POST /api/group`：`{project_ids:[...], item_ids:[单个]}`，返回按方法值分组的聚合结果（当前页面使用）；
- `POST /api/compare`：`{project_ids:[...], item_ids:[...], mode:'all'|'diff'}`，返回逐检项 × 项目的矩阵对比（保留备用）。

分组规则：
- 方法编号取 MET 编号、平台方法取归一化值、项目自有方法取原始名称、无/不涉及统一合并；
- 一行内项目数 > 1 即表示这些项目该项参数相同。

## 数据规模

- 项目 127 个（一所 63、二所 64）
- 检项 19 个（两所检项已归一化，如「装量」与「装量/装量差异」合并）
- 方法记录 1965 条，蛋白质含量详情 40 条

## 文件说明

| 文件 | 作用 |
|------|------|
| `export_com.ps1` | Excel COM 只读解密导出两张汇总表 → `data/raw_export.json` |
| `build_db.py` | 解析原始 JSON，方法值分类（平台方法/方法编号/项目自有/无/其他）→ `data/sop.db` |
| `server.py` | 标准库 HTTP 服务，提供 `/api/meta`、`/api/projects`、`/api/group`、`/api/compare` 与静态页面 |
| `web/index.html` | 紧凑型前端对比页面（检项单选 + 项目多选 + 按方法值分行聚合） |

## 数据更新

当汇总表内容变更后，按顺序重新执行：

```powershell
& 'D:\WorkBoddy\DZJLB\tools\sop-compare\export_com.ps1'   # PowerShell（需 BOM 编码）
```
```bash
python build_db.py
```

然后重启服务。注意 `export_com.ps1` 必须保存为 **UTF-8 with BOM**，否则 Windows PowerShell 5.1 会将中文路径解析为 ANSI 而找不到文件。

## 安全说明

- 全程只读打开源表（Excel COM 第三参数 `$true`），未对原始加密文件做任何写入；
- 生成的 JSON / SQLite / 脚本文件均回读校验过文件头，确认未被 DLP 加密。
