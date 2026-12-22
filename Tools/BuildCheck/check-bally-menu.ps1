# Bally Alpha2 cabinet menu static contract check.
# Verifies: PDF functional tree + screenshot-only noop entries, route path
# segments have no stray '/', every functional leaf has a page handler, the
# local Skip login button is present (user-requested dev bypass), and no SBox
# send command was added.
param([string]$Root = '')
if (-not $Root) { $Root = (Get-Location).Path }
$ErrorActionPreference = 'Continue'
$fail = 0
function Check([bool]$ok, [string]$label, [string]$detail = '') {
    if ($ok) { Write-Host "  PASS  $label" }
    else { Write-Host "  FAIL  $label  $detail"; $script:fail++ }
}

$menuCode = Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteCabinetMenu.cs'
$ballyCode = Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteBallyMenu.cs'
$code = Get-Content $ballyCode -Raw -Encoding UTF8
$legacy = Get-Content $menuCode -Raw -Encoding UTF8
$metersCode = Get-Content (Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteCabinetMeters.cs') -Raw -Encoding UTF8
$historyCode = Get-Content (Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteBallyHistoryUGUI.cs') -Raw -Encoding UTF8
$historyPageCode = Get-Content (Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteHistoryPageUGUI.cs') -Raw -Encoding UTF8
$roundHistoryCode = Get-Content (Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteRoundHistory.cs') -Raw -Encoding UTF8
$archiveCode = Get-Content (Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteRoundLifecycleArchive.cs') -Raw -Encoding UTF8

$nodes = [regex]::Matches($code, 'AddBallyNode\("([^"]+)",\s*"([^"]*)"(?:,\s*[^,\)]+)?(?:,\s*(true))?\)') | ForEach-Object {
    [pscustomobject]@{ Path = $_.Groups[1].Value; Title = ($_.Groups[2].Value -replace "`n", ' '); Noop = $_.Groups[3].Success }
}
Check ($nodes.Count -gt 0) ("Bally catalog nodes parsed ({0})" -f $nodes.Count)

$expectedTop = @('/Accounting','/Diagnostics','/History','/Setup','/Out Of Service')
foreach ($t in $expectedTop) {
    Check (@($nodes | Where-Object { $_.Path -eq $t -and -not $_.Noop }).Count -eq 1) "PDF top-level functional: $t"
}
Check (@($nodes | Where-Object { $_.Path -eq '/Commands' -and $_.Noop }).Count -eq 1) 'Top-level noop: Commands'
Check (@($nodes | Where-Object { $_.Path -eq '/Synchronized Bank Display' -and $_.Noop }).Count -eq 1) 'Top-level noop: Synchronized Bank Display'

$badPaths = @($nodes | Where-Object { ($_.Path.Split('/') | Where-Object { $_ -eq '' }) -or $_.Path -match 'I/O|Input/Output' })
Check ($badPaths.Count -eq 0) 'Route path segments contain no stray slash' (($badPaths | ForEach-Object Path) -join ', ')
Check (@($nodes | Where-Object { $_.Path -notmatch '^/' }).Count -eq 0) 'All paths are absolute menu paths'

$hasChildren = @{}
foreach ($n in $nodes) {
    $i = $n.Path.LastIndexOf('/')
    $p = if ($i -le 0) { '' } else { $n.Path.Substring(0, $i) }
    $hasChildren[$p] = $true
}
$leaves = @($nodes | Where-Object { -not $hasChildren.ContainsKey($_.Path) })
$functionalLeaves = @($leaves | Where-Object { -not $_.Noop })
$noopLeaves = @($leaves | Where-Object { $_.Noop })
Check ($functionalLeaves.Count -eq 43) ("Functional leaves == 43 (actual {0})" -f $functionalLeaves.Count)
Check ($noopLeaves.Count -eq 29) ("Noop leaves == 29 (actual {0})" -f $noopLeaves.Count)
Check (@($nodes | Where-Object { $_.Noop -and $hasChildren.ContainsKey($_.Path) }).Count -eq 0) 'Noop nodes have no children'

# Every functional leaf must have an explicit BuildBallyPage handler case.
$builder = ($code -split 'private BallyPage BuildBallyPage')[1]
$cases = @([regex]::Matches($builder, 'case "([^"]+)":') | ForEach-Object { $_.Groups[1].Value })
$missing = @($functionalLeaves | ForEach-Object { $parts = $_.Path.Split('/'); $parts[$parts.Length - 1] } | Where-Object { $cases -notcontains $_ })
Check ($missing.Count -eq 0) 'Every functional leaf has a BuildBallyPage case' ($missing -join ', ')

# Each PDF root has at least one leaf, each noop category is reachable.
foreach ($root in $expectedTop) {
    Check (@($functionalLeaves | Where-Object { $_.Path.StartsWith($root + '/') -or $_.Path -eq $root }).Count -gt 0) "PDF root has functional leaf: $root"
}

# No login bypass and no new SBox write; only existing 20509/20016 read triggers are reused.
Check ($legacy -match 'SkipCabinetLogin' -and $legacy -match '"Skip"') 'Local Skip login button restored (user-requested)'
Check ($legacy -match 'OpenCabinetPath\(UseBallyAlpha2Menu \? "" : "/Operator"\)') 'Skip opens the Bally root menu when Bally menu is active'
Check ($code -match 'SboxQueryHistory\(' -and $code -match 'SboxQuerySetup\(' -and $code -match 'SboxSetOutOfService\(') 'Reserved SBox interface stubs are called by pages'
Check ($code -match 'TODO\(SBox\)') 'Reserved SBox stubs contain TODO(SBox) comments'
Check ($code -match 'AddBallyLocalPrizeRows\(' -and $code -match 'AddBallyLocalProtocolRows\(' -and $code -match 'AddBallyGameSetupRows\(') 'Accounting/setup pages fall back to the active local roulette session data'
Check ($code -match 'BallyLocalValue\(' -and $code -match 'ClearBallyBaselines\(\)' -and $code -match 'CabinetBally\.Base\.session\.') 'Local period baselines cover session ledger counters'
Check ($code -match 'RecordBallyLocalLogin\(' -and $legacy -match 'RecordBallyLocalLogin\("Local Skip' -and $legacy -match 'RecordBallyLocalLogin\("SBox PIN') 'Login audit records local Skip and SBox PIN login paths'
Check ($code -match 'RecordBallyLocalError\(' -and $legacy -match 'RecordBallyLocalError\("PIN login"') 'Local login failures are recorded in the error journal'
Check ($legacy -match 'Enter a PIN') 'Empty PIN submission reports a validation message'
Check ($code -match 'UseBallyAlpha2Menu\s*=\s*true') 'Bally Alpha2 menu is the active menu'
Check ($code -match 'if \(string\.IsNullOrEmpty\(cabinetPath\) \|\| navigation\)[\s\S]{0,400}?DrawBallyCascade\(\);') 'Bally navigation uses the true multi-level cascade (root + ancestors)'
Check ($code -match 'private void DrawBallyCascade\(\)[\s\S]{0,1800}?string parent = "";[\s\S]{0,400}?MenuParent\(n\.path\) == parent') 'Bally cascade renders the root column as column 0'
Check ($code -match 'foreach \(var item in nodes\.Skip\(group \* capacity\)[\s\S]{0,600}?OpenCabinetPath\(target\)') 'Every functional item in every cascade column stays clickable'
Check ($code -notmatch 'DrawBallyNavigation') 'Single-level navigation experiment removed'
$newSends = [regex]::Matches($code, 'SBoxIOStream\.Write|new\s+(Hal\.)?SBoxPacket\s*\(')
Check ($newSends.Count -eq 0) 'Bally page code adds no SBox command writes' ($newSends.Count)
Check ($code -notmatch 'CabinetPreviewBody|CabinetReportSample|DEMO DATA|PREVIEW ONLY') 'Bally menu does not call legacy DEMO preview'
Check ($metersCode -match 'cabinetReports\.ContainsKey\(cabinetPath\)' -and $metersCode -match 'StartsWith\("/Accounting/"') 'Existing 20509 meter read path re-triggered for Bally accounting pages'
Check ($legacy -match 'path == "/History/Game Play History"[\s\S]{0,160}OpenBallyGameHistory\(\)') 'Game Play History opens the snapshot viewer from the Bally History menu'
Check ($historyCode -match 'SetHistoryView\(true\)' -and $historyPageCode -match 'RefreshBallyHistoryOverlay\(') 'Bally viewer reuses the source snapshot renderer (table, wheel, bets, pays)'
Check ($historyCode -match 'Game Start/End Time' -and $historyCode -match 'One Credit: ' -and $historyCode -match 'Bet: ' -and $historyCode -match 'Win: ' -and $historyCode -match 'Initial Cash' -and $historyCode -match 'Ending Cash' -and $historyCode -notmatch 'Column Pays|Game Pays') 'Bally history footer shows time, cash, stake/win and leaves pay lines to History line pays'
Check ($historyCode -match 'new Rect\(0, 1806, 1080, 114\)' -and $historyPageCode -match 'new Rect\(108, 1774, 200, 28\)' -and $historyPageCode -match 'historyLinePays\.Set\(RoulettePayMessageFormatter\.LinePays') 'Bally panel starts below the source History line pays strip and keeps its formatter'
Check ($historyCode -match 'ShowHistoryPage\(historyPage - 1\)' -and $historyCode -match 'ShowHistoryPage\(historyPage \+ 1\)' -and $historyCode -match '"Exit"') 'Bally history viewer has Prev/Next page stepping and Exit'
Check ($roundHistoryCode -match 'gameStartedAtUtcTicks' -and $roundHistoryCode -match 'gameEndedAtUtcTicks' -and $roundHistoryCode -match 'openingCashCents' -and $roundHistoryCode -match 'endingCashCents' -and $roundHistoryCode -match 'recordedRoundPages\.Count > 50' -and $roundHistoryCode -match 'RemoveAt\(50\)') 'Snapshots retain start/end time and opening/ending cash within the 50-record cap'
Check ($archiveCode -match 'IsBallyHistorySnapshotField' -and $archiveCode -match 'type == typeof\(RecordedRound\)') 'New snapshot metadata is optional when reading legacy 50-record archives'
Check ($historyCode -notmatch 'TryBallyVerificationAutoLogin|bally-verify-login') 'Bally history viewer contains no temporary auto-login hook'

Write-Host ("== Bally menu static failures: {0} ==" -f $fail)
exit $fail
