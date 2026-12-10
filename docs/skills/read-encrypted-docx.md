# 读取被 DLP 加密的 Word 文档

本机装有文档加密驱动：磁盘上的 `.docx` 可能是**密文**（文件头 `87 7d 1c …`），
`zipfile` / `python-docx` / `tencent-docx` 都会失败或直接卡住。

判断：

```python
head = open(path, "rb").read(4)
print(head.hex())          # 正常 docx 是 50 4b 03 04 (PK..)
```

密文只能用 Word COM 打开——Word 进程是受信任的，驱动会透明解密。

## PowerShell 读取（推荐）

```powershell
$w = New-Object -ComObject Word.Application
$w.Visible = $false; $w.DisplayAlerts = 0
$d = $w.Documents.Open($path, $false, $true, $false)   # 只读
for ($i = 1; $i -le $d.Paragraphs.Count; $i++) {
    $t = ($d.Paragraphs.Item($i).Range.Text -replace "[\r\n\t]", " ").Trim()
    if ($t.Length -gt 0) { Write-Output ("P$i`: " + $t) }
}
# 表格
for ($t = 1; $t -le $d.Tables.Count; $t++) {
    $tb = $d.Tables.Item($t)
    for ($r = 1; $r -le $tb.Rows.Count; $r++) {
        $cells = @()
        for ($c = 1; $c -le $tb.Columns.Count; $c++) {
            try { $cells += ($tb.Cell($r,$c).Range.Text -replace "[\r\n\t]"," ") } catch { $cells += "" }
        }
        Write-Output ("   | " + ($cells -join " | "))
    }
}
$d.Close($false); $w.Quit()
```

## 注意

- **控制台编码**：中文在 PowerShell 输出里可能显示为 `²â¶¨·½·¨` 之类。
  这是**显示层**问题，`Range.Text` 本身是正确的 UTF-16；
  需要再加工时按 `[Text.Encoding]::GetEncoding(936)` 处理，或直接写文件。
- 不要 `$w.Quit()` 之后继续用 `$d`；表格单元格合并会让 `Cell(r,c)` 抛异常，用 try/catch 跳过。
- 打开是**只读**（第三参数 `$true`），不要保存回 SOP 文件。
