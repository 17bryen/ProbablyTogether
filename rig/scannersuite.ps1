# The game's mod scanner on this build, as in a player's game: one copy whose approval has developer mode off and is
# marked for a rescan. PASS when the game loads the mod; FAIL with the game's reason when it refuses it.
param([int]$TimeoutSec = 180)
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path
. "$rig\lib.ps1"
$out = @(Update-Approvals $rig @('--scanner'))
if (-not ($out -match 'approval carried')) { "== scanner: FAIL the approval could not be written"; $out | ForEach-Object { "  $_" }; return }
$log = Join-Path $rig 'logs\scanner.log'
$env:RIG_SLOT = 'scanner'
try { & "$rig\rig.ps1" start scanner | Out-Null } finally { Remove-Item Env:RIG_SLOT }
$done = Wait-Until { (Test-LogLine $log '\[ModLoader\] audit: end') -or (Test-LogLine $log '\[ModLoader\] audit: bellun_probably_together ') } $TimeoutSec 500
$audit = Select-String -Path $log -Pattern '\[ModLoader\] audit: bellun_probably_together .*' -ErrorAction SilentlyContinue | Select-Object -Last 1
$why = @(Select-String -Path $log -Pattern '\[Probably Together\] (Changed|Not loaded).*|\] Changed: .*' -ErrorAction SilentlyContinue | ForEach-Object { $_.Line.Trim() } | Select-Object -Unique -First 4)
& "$rig\rig.ps1" stop | Out-Null
if (-not $done -or -not $audit) { "== scanner: FAIL no verdict from the game in $TimeoutSec s (log $log)"; $why | ForEach-Object { "  $_" }; return }
$line = $audit.Line.Trim()
if ($line -match 'running=True trust=(Match|Updated)\b') { "== scanner: PASS the mod scanner accepts this build ($($Matches[1]), developer mode off)" }
else {
  $reason = if ($why.Count) { $why[0] -replace '^.*\] ', '' } else { 'see the log' }
  "== scanner: FAIL the game refuses this build in developer mode off, as players' games would: $reason"
  $why | Select-Object -Skip 1 | ForEach-Object { "  $_" }
  "  $($line.Substring($line.IndexOf('audit:')))"
}
