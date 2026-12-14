$ErrorActionPreference = 'Stop'

$base = 'D:\WorkBoddy\DZJLB\模版\SOP文件'
$out  = 'D:\WorkBoddy\DZJLB\tools\sop-compare\data\raw_export.json'

$sources = @(
    @{ file = (Join-Path $base '抗体药物研发一所—分析方法SOP（转平台）\1-【机密★20年】各项目SOP情况列表-一所.xlsx'); institute = '一所' },
    @{ file = (Join-Path $base '抗体药物研发二所—分析方法SOP（转平台）\[秘密★10年]10年]各项目SOP情况列表.xlsx'); institute = '二所' }
)

$xl = New-Object -ComObject Excel.Application
$xl.Visible = $false
$xl.DisplayAlerts = 0

$result = @()

foreach ($src in $sources) {
    $wb = $xl.Workbooks.Open($src.file, 0, $true)
    $sheets = @()
    foreach ($ws in $wb.Worksheets) {
        $used = $ws.UsedRange
        $rMax = [Math]::Min($used.Rows.Count, 200)
        $cMax = [Math]::Min($used.Columns.Count, 30)

        # Find last row/col that actually contains data (trim empty tail)
        $lastR = 0; $lastC = 0
        for ($r = 1; $r -le $rMax; $r++) {
            for ($c = 1; $c -le $cMax; $c++) {
                $v = [string]$used.Cells.Item($r, $c).Text
                if ($v.Trim().Length -gt 0) { if ($r -gt $lastR) { $lastR = $r }; if ($c -gt $lastC) { $lastC = $c } }
            }
        }

        $rows = @()
        if ($lastR -gt 0 -and $lastC -gt 0) {
            for ($r = 1; $r -le $lastR; $r++) {
                $cells = @()
                for ($c = 1; $c -le $lastC; $c++) {
                    $cells += ([string]$used.Cells.Item($r, $c).Text).Trim()
                }
                $rows += ,$cells
            }
        }
        $sheets += @{ name = $ws.Name; rows = $rows; rowCount = $lastR; colCount = $lastC }
    }
    $result += @{ file = [System.IO.Path]::GetFileName($src.file); institute = $src.institute; sheets = $sheets }
    $wb.Close($false)
}

$xl.Quit()

$payload = @{ exportedAt = (Get-Date).ToString('o'); sources = $result }
$json = $payload | ConvertTo-Json -Depth 12
[System.IO.File]::WriteAllText($out, $json, (New-Object System.Text.UTF8Encoding($false)))
Write-Output ("EXPORTED " + $out)
