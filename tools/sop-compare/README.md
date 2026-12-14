# SOP 检验方法异同点对比工具

基于 DLP 加密的两所「各项目SOP情况列表」汇总表，经 COM 解密后入库，提供多项目并列异同点对比。

## 使用

服务已启动，浏览器访问：**http://127.0.0.1:8765/**

重新启动（如服务已停止）：

```bash
cd D:/WorkBoddy/DZJLB/tools/sop-compare
python server.py --port 8765
```

## 前端操作

1. 左侧「选择项目」：按所筛选或搜索项目号/负责人，勾选多个项目；
2. 中间「选择检项」：勾选需要对比的检项（默认全选 19 项）；
3. 右侧点击「开始对比」：生成逐检项对比表；勾选「仅看差异」可过滤出有异议的检项。

判定规则：
- **相同**：所有选中项目均无此项方法，或方法完全一致（含方法编号相同）；
- **有差异**：方法覆盖不一致（部分项目有、部分无）、方法类别不同（平台/自有/编号混用），或同类但编号不同。

## 数据规模

- 项目 127 个（一所 63、二所 64）
- 检项 19 个（两所检项已归一化，如「装量」与「装量/装量差异」合并）
- 方法记录 1965 条，蛋白质含量详情 40 条

## 文件说明

| 文件 | 作用 |
|------|------|
| `export_com.ps1` | Excel COM 只读解密导出两张汇总表 → `data/raw_export.json` |
| `build_db.py` | 解析原始 JSON，方法值分类（平台方法/方法编号/项目自有/无/其他）→ `data/sop.db` |
| `server.py` | 标准库 HTTP 服务，提供 `/api/meta`、`/api/projects`、`/api/compare` 与静态页面 |
| `web/index.html` | 前端对比页面 |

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
