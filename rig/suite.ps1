# Runs one bot test on the rig: a headless server plus one or two headless clients, each driving a bot script.
#   suite.ps1 -Name counter -Server counter-server -A counter-a -B counter-b [-Takeover -1] [-TimeoutSec 600]
# Prints each script's verdict line and every FAIL step. Always stops the rig instances it started.
param([string]$Name, [string]$Server, [string]$A = "", [string]$B = "", [double]$Takeover = -1, [int]$TimeoutSec = 600, [int]$Port = $(if ($env:RIG_PORT) { [int]$env:RIG_PORT } else { 27721 }), [switch]$Individual, [string]$Save = "", [string]$Setup = "", [switch]$Scaling)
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
& "$rig\rig.ps1" stop | Out-Null
$root = "$rig\data\suite-$Name"; if (Test-Path $root) { Remove-Item $root -Recurse -Force }
foreach ($d in 'server','a','b') { New-Item -ItemType Directory -Path "$root\$d" -Force | Out-Null; Set-Content "$root\$d\probably-together-lab.txt" "rig" }
$cfg = @{ port = $Port; name = "Rig $Name"; password = "rig"; maxPlayers = 4; counterTakeoverSeconds = $Takeover; individualOutings = [bool]$Individual }
# The older suites were written for a shop whose rent and customers do not depend on the number of players.
if (-not $Scaling) { $cfg.rentPercentPerPlayer = 0; $cfg.customersPerPlayer = 0; $cfg.playerOwnership = $false }
Seed-Shop "$root\server" $Save $Setup $cfg
Set-Content "$root\server\server.json" ($cfg | ConvertTo-Json)
if ($Setup) { $Server = "lab-setup,$Server" }
& "$rig\rig.ps1" start "$Name-server" '--br-server' "--br-config=$root\server\server.json" "--br-data=$root\server" "--br-bot=$Server" | Out-Null
Wait-ServerUp "$rig\logs\$Name-server.log" $Port
$refused = Select-String -Path "$rig\logs\$Name-server.log" -Pattern '\[Probably Together\] (Not loaded|Changed)' -ErrorAction SilentlyContinue
if ($refused) { & "$rig\rig.ps1" stop | Out-Null; "== ${Name}: THE GAME DID NOT LOAD THE MOD"; $refused | ForEach-Object { '  ' + $_.Line }; return }
$logs = @("$rig\logs\$Name-server.log")
if ($A) { & "$rig\rig.ps1" start "$Name-a" "--br-join=127.0.0.1:$Port" '--br-password=rig' '--br-name=BotA' '--br-fps=60' '--br-steamid=76561190000007001' "--br-data=$root\a" "--br-bot=$A" | Out-Null; $logs += "$rig\logs\$Name-a.log"; Wait-Joined "$rig\logs\$Name-server.log" 1 }
if ($B) { & "$rig\rig.ps1" start "$Name-b" "--br-join=127.0.0.1:$Port" '--br-password=rig' '--br-name=BotB' '--br-fps=60' '--br-steamid=76561190000007002' "--br-data=$root\b" "--br-bot=$B" | Out-Null; $logs += "$rig\logs\$Name-b.log" }
$deadline = (Get-Date).AddSeconds($TimeoutSec); $done = $false
while ((Get-Date) -lt $deadline -and -not $done) {
  Start-Sleep 1
  $done = $true
  $clientLogs = @($logs | Select-Object -Skip 1); if ($clientLogs.Count -eq 0) { $clientLogs = $logs }
  foreach ($l in $clientLogs) { if (-not (Test-Path $l) -or -not (Select-String -Path $l -Pattern '\[bot\] (PASS|FAIL) \S+ done ' -Quiet)) { $done = $false } }
  # A bot's failed verdict ends the test: the others would only wait out their timeouts.
  if (-not $done -and @($logs | Where-Object { Test-LogLine $_ '\[bot\] FAIL \S+ done ' }).Count -gt 0) { $done = $true }
  if ($done) { [void](Wait-AllLogs @($logs[0]) '\[bot\] (PASS|FAIL) \S+ done ' 6 250) }
}
& "$rig\rig.ps1" stop | Out-Null
"== $Name ($(if ($done) { 'finished' } else { 'TIMED OUT after ' + $TimeoutSec + ' s' }))"
foreach ($l in $logs) {
  $n = [IO.Path]::GetFileNameWithoutExtension($l)
  if (-not (Test-Path $l)) { "  ${n}: no log"; continue }
  $verdict = Select-String -Path $l -Pattern '\[bot\] (PASS|FAIL) \S+ done ' | Select-Object -Last 1
  $pass = (Select-String -Path $l -Pattern '\[bot\] PASS ' | Measure-Object).Count; $fail = (Select-String -Path $l -Pattern '\[bot\] FAIL ' | Measure-Object).Count
  "  ${n}: pass $pass fail $fail :: " + $(if ($verdict) { $verdict.Line.Substring(0, [Math]::Min(170, $verdict.Line.Length)) } else { 'no verdict line' })
  Select-String -Path $l -Pattern '\[bot\] FAIL ' | Select-Object -First 4 | ForEach-Object { "      " + $_.Line.Substring(0, [Math]::Min(230, $_.Line.Length)) }
  $ex = (Select-String -Path $l -Pattern 'Exception|threw' | Measure-Object).Count; if ($ex -gt 0) { "      exceptions/threw lines: $ex" }
}
