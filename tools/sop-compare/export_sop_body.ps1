$ErrorActionPreference = 'Continue'
$root = 'D:\WorkBoddy\DZJLB\模版\SOP文件'
$out  = 'D:\WorkBoddy\DZJLB\tools\sop-compare\data\sop_body_raw.json'
$log  = 'D:\WorkBoddy\DZJLB\tools\sop-compare\data\sop_body_export_log.txt'
$files = Get-ChildItem -LiteralPath $root -Recurse -File -Filter *.docx | Sort-Object FullName
$w = New-Object -ComObject Word.Application
$w.Visible = $false
$w.DisplayAlerts = 0
$results = New-Object System.Collections.ArrayList
$logLines = New-Object System.Collections.Generic.List[string]
$i = 0
foreach ($f in $files) {
  $i++
  $entry = @{ file = $f.FullName; rel = $f.FullName.Substring($root.Length + 1); ok = $false; error = ''; paragraphs = @() }
  try {
    $doc = $w.Documents.Open($f.FullName, $false, $true)
    $paras = New-Object System.Collections.ArrayList
    # one COM call for the whole story, then split on CR/LF -- far faster than per-paragraph COM
    $story = [string]$doc.Content.Text
    $rawLines = $story -split "[\r\n\u0007]"
    $seq = 0
    foreach ($line in $rawLines) {
      $seq++
      $t = ([string]$line).Trim()
      if ($t.Length -gt 0) {
        [void]$paras.Add(@{ seq = $seq; text = $t })
      }
    }
    $entry.paragraphs = $paras.ToArray()
    $entry.ok = $true
    $doc.Close($false)
    $logLines.Add("OK [$i/$($files.Count)] $($f.Name) paras=$($paras.Count)")
  } catch {
    $entry.error = $_.Exception.Message
    $logLines.Add("ERR [$i/$($files.Count)] $($f.Name) : $($entry.error)")
    try { $doc.Close($false) } catch {}
  }
  [void]$results.Add($entry)
  if ($i % 25 -eq 0) {
    $json = @{ exportedAt = (Get-Date).ToString('o'); total = $files.Count; done = $i; docs = $results.ToArray() } | ConvertTo-Json -Depth 8 -Compress
    [System.IO.File]::WriteAllText($out, $json, (New-Object System.Text.UTF8Encoding($false)))
    [System.IO.File]::WriteAllLines($log, $logLines, (New-Object System.Text.UTF8Encoding($false)))
  }
}
$w.Quit()
$json = @{ exportedAt = (Get-Date).ToString('o'); total = $files.Count; done = $i; docs = $results.ToArray() } | ConvertTo-Json -Depth 8 -Compress
[System.IO.File]::WriteAllText($out, $json, (New-Object System.Text.UTF8Encoding($false)))
[System.IO.File]::WriteAllLines($log, $logLines, (New-Object System.Text.UTF8Encoding($false)))
Write-Output "DONE $i docs -> $out"
