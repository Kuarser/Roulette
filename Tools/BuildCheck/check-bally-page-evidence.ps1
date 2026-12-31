param([Parameter(Mandatory)][string]$Run, [int]$ProcessId, [int]$ExpectedViews=33)
$ErrorActionPreference='Stop'
$events = [Collections.Generic.List[object]]::new()
$checks = [Collections.Generic.List[object]]::new()
$issues = [Collections.Generic.List[string]]::new()
$views = @{}
foreach ($file in Get-ChildItem -LiteralPath $Run -File -Filter '*.log') {
    $rows = Get-Content -LiteralPath $file.FullName
    if (!$rows -or !($rows | Select-Object -First 1).StartsWith('BALLY_BATCH ')) { continue }
    $batches = @{}
    $lastView = ''
    $count = 0
    foreach ($line in $rows) {
        if ($line -notmatch '^BALLY_BATCH id=(\d+) conn=(\d+) view=(\d+) key=(\S+) ms=(\d+) frame=(\d+) (.*)$') {
            throw "Bad line $line"
        }
        $id,$conn,$view,$key,$ms,$frame,$detail = $Matches[1],$Matches[2],$Matches[3],$Matches[4],[long]$Matches[5],[long]$Matches[6],$Matches[7]
        $lastView=$view
        $events.Add([pscustomobject]@{pid=$ProcessId;connection=$conn;page=$file.BaseName;view=$view;batch=$id;ms=$ms;frame=$frame;detail=$detail})
        if ($detail -match '^start required=([\d,]+) clear=False') {
            if ($batches.ContainsKey($id)) { throw "Repeated batch $id" }
            $batches[$id]=@{need=$Matches[1].Split(',');sent=@{};rx=@{};start=$ms;last=0;publish=0;visible=0;end=$false}
            continue
        }
        $b=$batches[$id]
        if (!$b) { throw "Missing start $line" }
        if ($detail -match '^request=(\d+)') { $b.sent[$Matches[1]]=$ms }
        if ($detail -match '^rx=(\d+) .*result=(Accepted|Published|Refreshed) ') {
            $cmd=$Matches[1]
            if ($cmd -notin $b.need -or $b.end -or $b.publish) { $issues.Add("Orphan response $line") }
            if ($cmd -notin '20100','20105','40001','20001' -and !$b.sent.ContainsKey($cmd)) { $issues.Add("No send $line") }
            $b.rx[$cmd]=$ms
            $b.last=$ms
        }
        if ($detail -match '^publish ') {
            if ($b.end -or $b.publish -or $ms -lt $b.last -or $b.rx.Count -ne $b.need.Count) { $issues.Add("Invalid publication $line") }
            $b.publish=$ms
        }
        if ($detail -match '^visible page=(\d+) rows=(\d+)') {
            if ($b.end -or !$b.publish -or $ms -lt $b.publish -or $b.visible) { $issues.Add("Invalid UI order $line") }
            $b.visible=$ms
            $count++
            $checks.Add([pscustomobject]@{page=$file.BaseName;key=$key;view=$view;batch=$id;required=($b.need -join ',');lastRxMs=$b.last;publishMs=$b.publish;assignedMs=$ms;frame=$frame;durationMs=$ms-$b.start;subpage=$Matches[1];rows=$Matches[2];screenshot=$file.BaseName+'.png'})
        }
        if ($detail -match '^failed ') { $issues.Add("Failed batch $line") }
        if ($detail -match '^(leave|failed)') { $b.end=$true }
    }
    foreach ($b in $batches.Values) {
        if (($b.publish -and !$b.visible) -or (!$b.publish -and !$b.end)) { $issues.Add("Incomplete batch in $file") }
    }
    if ($count -lt 2 -or $views.ContainsKey($lastView)) { $issues.Add("Missing two distinct cycles in $file") }
    $views[$lastView]=$file.BaseName
    if (!(Test-Path (Join-Path $Run ($file.BaseName+'.png')))) { $issues.Add("Missing screenshot $file") }
}
$events | Sort-Object { [long]$_.batch } -Stable | ForEach-Object { ConvertTo-Json -InputObject $_ -Compress } | Set-Content "$Run/batches.jsonl"
$checks | Sort-Object assignedMs | Export-Csv "$Run/ui-check.csv" -NoTypeInformation
Write-Host "Views=$($views.Count) assignments=$($checks.Count) issues=$($issues.Count)"
if ($issues.Count) { $issues | Write-Output; throw 'Invalid batch evidence' }
if ($views.Count -ne $ExpectedViews) { throw "Expected $ExpectedViews views" }
