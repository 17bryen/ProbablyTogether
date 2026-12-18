# Runs one HOST-MODE bot test on the rig: a headless host (plays and serves in one process) plus one headless client.
#   hostsuite.ps1 -Name outing-host -HostBot outing-h -B outing-hb [-Individual] [-Takeover 1] [-TimeoutSec 900]
# The rig host listens on its own port (27731 by default), never on 27700 where the real shop is hosted.
# Prints each script's verdict line and every FAIL step. Always stops the rig instances it started.
param([string]$Name, [string]$HostBot, [string]$B = "", [double]$Takeover = 1, [int]$TimeoutSec = 900, [int]$Port = $(if ($env:RIG_PORT) { [int]$env:RIG_PORT } else { 27731 }), [switch]$Individual, [switch]$InstallBuild, [string]$Save = "", [string]$Setup = "", [switch]$Scaling, [string]$Scenario = "", [string]$Difficulty = "", [string]$HostSteam = "76561190000007000", [string]$BSteam = "76561190000007002")
if ($Port -eq 27700) { "Port 27700 is the real shop's port: the rig host will not use it."; exit 1 }
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path
. "$rig\lib.ps1"

# -Save <save_N.es3 or a shop folder>: the rig shop starts from a COPY of that save. -Setup "set playerCash 5000; give junk 2": state edits once the shop is up.
function Seed-Shop($dir, $save, $setup, $cfg) {
  if ($save) {
    $file = if (Test-Path $save -PathType Container) { Get-ChildItem $save -Filter 'save_*.es3' | Where-Object { $_.Name -match '^save_\d+\.es3$' } | Select-Object -First 1 } else { Get-Item $save }
    if (-not $file) { throw "no save_N.es3 at $save" }
    $slot = 1; if ($file.Name -match '^save_(\d+)') { $slot = [int]$Matches[1] }
    Copy-Item $file.FullName "$dir\save_$slot.es3" -Force
    $idx = Join-Path $file.DirectoryName 'saves_index.es3'; if (Test-Path $idx) { Copy-Item $idx "$dir\saves_index.es3" -Force }
    $cfg.saveSlot = $slot
  }
  if ($setup) { Set-Content "$dir\lab-setup.txt" (($setup -split ';') | ForEach-Object { $_.Trim() }) }
}
if (Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue) { & "$rig\rig.ps1" stop | Out-Null; Start-Sleep 2 }
& "$rig\rig.ps1" stop | Out-Null
if ($InstallBuild) {
  $out = Join-Path (Split-Path -Parent $rig) "src\bin\Release\netstandard2.1"
  Copy-Item "$out\ProbablyTogether.dll" "$rig\game\Mods\ProbablyTogether\ProbablyTogether.dll" -Force
  Copy-Item "$out\manifest.xml" "$rig\game\Mods\ProbablyTogether\manifest.xml" -Force
}
$root = "$rig\data\hostsuite-$Name"; if (Test-Path $root) { Remove-Item $root -Recurse -Force }
foreach ($d in 'host','b') { New-Item -ItemType Directory -Path "$root\$d" -Force | Out-Null; Set-Content "$root\$d\probably-together-lab.txt" "rig" }
$cfg = @{ port = $Port; name = "Rig host $Name"; password = "rig"; maxPlayers = 4; counterTakeoverSeconds = $Takeover; individualOutings = [bool]$Individual }
# The older suites were written for a shop whose rent and customers do not depend on the number of players.
if (-not $Scaling) { $cfg.rentPercentPerPlayer = 0; $cfg.customersPerPlayer = 0; $cfg.playerOwnership = $false }
# -Scenario GUNSMITH: the trade the new shop starts with (the founder's), instead of the water merchant.
if ($Scenario) { $cfg.newRun = @{ scenario = $Scenario } }
# -Difficulty hard: the new shop's rules (the server's default otherwise).
if ($Difficulty) { if (-not $cfg.newRun) { $cfg.newRun = @{} }; $cfg.newRun.difficulty = $Difficulty }
Seed-Shop "$root\host" $Save $Setup $cfg
Set-Content "$root\host\server.json" ($cfg | ConvertTo-Json)
if ($Setup) { $HostBot = "lab-setup,$HostBot" }
& "$rig\rig.ps1" start "$Name-host" '--br-host' "--br-config=$root\host\server.json" "--br-data=$root\host" '--br-name=BotHost' '--br-fps=60' "--br-steamid=$HostSteam" "--br-bot=$HostBot" | Out-Null
Wait-ServerUp "$rig\logs\$Name-host.log" $Port
$refused = Select-String -Path "$rig\logs\$Name-host.log" -Pattern '\[Probably Together\] (Not loaded|Changed)' -ErrorAction SilentlyContinue
if ($refused) { & "$rig
ig.ps1" stop | Out-Null; "== ${Name}: THE GAME DID NOT LOAD THE MOD"; $refused | ForEach-Object { '  ' + $_.Line }; return }
$logs = @("$rig\logs\$Name-host.log")
if ($B) { & "$rig\rig.ps1" start "$Name-b" "--br-join=127.0.0.1:$Port" '--br-password=rig' '--br-name=BotB' '--br-fps=60' "--br-steamid=$BSteam" "--br-data=$root\b" "--br-bot=$B" | Out-Null; $logs += "$rig\logs\$Name-b.log" }
$deadline = (Get-Date).AddSeconds($TimeoutSec); $done = $false
while ((Get-Date) -lt $deadline -and -not $done) {
  Start-Sleep 1
  $done = $true
  foreach ($l in $logs) { if (-not (Test-Path $l) -or -not (Select-String -Path $l -Pattern '\[bot\] INFO bot all scripts finished' -Quiet)) { $done = $false } }
  # A bot's failed verdict ends the test: the others would only wait out their timeouts.
  if (-not $done -and @($logs | Where-Object { Test-LogLine $_ '\[bot\] FAIL \S+ done ' }).Count -gt 0) { $done = $true }
  if ($done) { Start-Sleep 1 }
}
& "$rig\rig.ps1" stop | Out-Null
"== $Name on port $Port ($(if ($done) { 'finished' } else { 'TIMED OUT after ' + $TimeoutSec + ' s' }))"
foreach ($l in $logs) {
  $n = [IO.Path]::GetFileNameWithoutExtension($l)
  if (-not (Test-Path $l)) { "  ${n}: no log"; continue }
  $verdict = Select-String -Path $l -Pattern '\[bot\] (PASS|FAIL) \S+ done ' | Select-Object -Last 1
  $pass = (Select-String -Path $l -Pattern '\[bot\] PASS ' | Measure-Object).Count; $fail = (Select-String -Path $l -Pattern '\[bot\] FAIL ' | Measure-Object).Count
  "  ${n}: pass $pass fail $fail :: " + $(if ($verdict) { $verdict.Line.Substring(0, [Math]::Min(170, $verdict.Line.Length)) } else { 'no verdict line' })
  Select-String -Path $l -Pattern '\[bot\] FAIL ' | Select-Object -First 6 | ForEach-Object { "      " + $_.Line.Substring(0, [Math]::Min(330, $_.Line.Length)) }
  $ex = (Select-String -Path $l -Pattern 'Exception|threw' | Measure-Object).Count; if ($ex -gt 0) { "      exceptions/threw lines: $ex" }
}
