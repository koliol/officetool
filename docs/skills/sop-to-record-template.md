---
name: sop-to-record-template
description: 把项目 SOP（Word，可能被 DLP 加密）转成系统可导入的检验记录模板 JSON。触发词：SOP 生成模板、把 SOP 变成记录模板、导入记录模板、按项目生成糖型模板。
---

# SOP → 记录模板

把一个项目的 SOP 转成可直接导入 DZJLB 的表单模板。

## 输出格式（硬要求）

**只产出 `.json`。** 不要产出 `.docx` / `.xlsx`：

- 本机装有文档加密驱动（DLP），Office 文件与部分进程写出的文件会被加密成密文
  （特征：文件头不是 `{` / `PK`，而是 `87 7d 1c …`）；
- 纯文本 JSON 不受影响，才能被接口直接读取。

写完必须回读校验：

```python
head = open(path, "rb").read(4)
assert head.lstrip().startswith(b"{"), f"文件被加密或不是 JSON：{head.hex()}"
```

若被加密，改用 `Write` 工具直接写文件（脚本进程写出的可能被加密），再回读确认。

## 流程

1. **读 SOP**（多半是 DLP 加密的 `.docx`，不要用常规 docx 库，会解析失败/卡住）：
   用 Word COM 读取，见本 skill 的 `references/read-encrypted-docx.md`。
2. **抽糖型清单**（只针对糖型记录）：从 SOP 的「结果计算 / 典型图谱 / 各糖型」部分取
   命名糖型列表，保持 SOP 里的原始写法（`G1'`、`G2FS1`、`G0-GlcNAc` 等）。
   清单以 SOP 为准，不要用其他项目的清单补齐。
3. **生成表格列**：不要手写合计成员，交给 `GlycanTemplateBuilder`：
   - 列 key 由糖型名推导（全小写）；
   - 总G糖 = G 后数字 ≥1 且 ≠ S 后数字；总非F糖 = 不含 F；总Man糖 = Man 且非 Man3；
     总SA糖 = 含 S；
   - 项目没有某类糖型时**不生成**该合计行。
4. **拼模板 JSON**：结构按现有内置糖型模板（`sections: [procedure, suitability, result, conclusion]`），
   只替换 `result.items` 的列；规程文字用 SOP 原文（`mixed` 块，参数用 `{{key}}` 占位）。
5. **导入**：`POST /api/form-templates/import`（按 code 幂等：不存在则新建，存在则更新版本），body 见下。

## 导入接口

```
POST /api/form-templates/import
Content-Type: application/json

{ "code": "GLYCAN_TYPE_QL2637", "name": "QL2637 糖型分析记录",
  "description": "由 QL2637 项目 N糖谱 SOP 生成", "category": "理化检验",
  "schema": "<模板 JSON 的字符串形式>" }
```

`code` 规则：`GLYCAN_TYPE_<项目号>`（糖型）、`EXPRESSION_PROA_<项目号>`（表达量）。
`schema` 必须是**字符串**（JSON 转义后），不是对象——后端按字符串解析。

## 自检清单

- [ ] `code` 唯一，且带项目号
- [ ] 每个 `{{key}}` 都能在对应块的 `fields` 里找到，反之亦然
- [ ] 表格列 key 不重复；合计列引用的列都存在
- [ ] 文件头是 `{`（未被 DLP 加密）
- [ ] 导入返回 200/201，且 `GET /api/form-templates?keyword=<code>` 能查到
