# Versus walk-outs on the rig: a host and two players. A cheated customer comes back to the host, and after the refund or
# the reputation loss says they will go to the rival their faction likes most, never the same rival twice in a row; for a
# week one customer of that faction a day leaves the host's queue for that rival's. Never uses 27700.
param([int]$TimeoutSec = 1200, [int]$Port = $(if ($env:RIG_PORT) { [int]$env:RIG_PORT } else { 27748 }))
if ($Port -eq 27700) { "Port 27700 is the real shop's port: the rig will not use it."; exit 1 }
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path
. "$rig\lib.ps1"
& "$rig\rig.ps1" stop | Out-Null
$root = "$rig\data\versus-walkout"; if (Test-Path $root) { Remove-Item $root -Recurse -Force }
foreach ($d in 'host','b','c') { New-Item -ItemType Directory -Path "$root\$d" -Force | Out-Null; Set-Content "$root\$d\probably-together-lab.txt" "rig" }
$cfg = @{ port = $Port; name = "Rig versus"; password = "rig"; maxPlayers = 4; readyTimeoutSeconds = 300; versusMode = 'days'; versusDays = 5; newRun = @{ scenario = 'WATER_MERCHANT'; difficulty = 'normal' } }
Set-Content "$root\host\server.json" ($cfg | ConvertTo-Json)
& "$rig\rig.ps1" start "vsw-host" '--br-host' '--br-versus=1' "--br-config=$root\host\server.json" "--br-data=$root\host" '--br-name=BotHost' '--br-fps=60' '--br-steamid=76561190000007000' '--br-bot=vs-wh' | Out-Null
Wait-ServerUp "$rig\logs\vsw-host.log" $Port
$refused = Select-String -Path "$rig\logs\vsw-host.log" -Pattern '\[Probably Together\] (Not loaded|Changed)' -ErrorAction SilentlyContinue
if ($refused) { & "$rig\rig.ps1" stop | Out-Null; "== versus-walkout: THE GAME DID NOT LOAD THE MOD"; $refused | ForEach-Object { '  ' + $_.Line }; return }
$logs = @("$rig\logs\vsw-host.log", "$rig\logs\vsw-b.log", "$rig\logs\vsw-c.log")
& "$rig\rig.ps1" start "vsw-b" "--br-join=127.0.0.1:$Port" '--br-password=rig' '--br-name=BotB' '--br-fps=60' '--br-steamid=76561190000007002' "--br-data=$root\b" '--br-versus-scenario=GUNSMITH' '--br-bot=vs-wb' | Out-Null
& "$rig\rig.ps1" start "vsw-c" "--br-join=127.0.0.1:$Port" '--br-password=rig' '--br-name=BotC' '--br-fps=60' '--br-steamid=76561190000007003' "--br-data=$root\c" '--br-versus-scenario=FARMER' '--br-bot=vs-wc' | Out-Null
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
"== versus-walkout on port $Port ($(if ($done) { 'finished' } else { 'TIMED OUT after ' + $TimeoutSec + ' s' }))"
foreach ($l in $logs) {
  $n = [IO.Path]::GetFileNameWithoutExtension($l)
  if (-not (Test-Path $l)) { "  ${n}: no log"; continue }
  $verdict = Select-String -Path $l -Pattern '\[bot\] (PASS|FAIL) \S+ done ' | Select-Object -Last 1
  $pass = (Select-String -Path $l -Pattern '\[bot\] PASS ' | Measure-Object).Count; $fail = (Select-String -Path $l -Pattern '\[bot\] FAIL ' | Measure-Object).Count
  "  ${n}: pass $pass fail $fail :: " + $(if ($verdict) { $verdict.Line.Substring(0, [Math]::Min(170, $verdict.Line.Length)) } else { 'no verdict line' })
  Select-String -Path $l -Pattern '\[bot\] FAIL ' | Select-Object -First 6 | ForEach-Object { "      " + $_.Line.Substring(0, [Math]::Min(330, $_.Line.Length)) }
  $ex = (Select-String -Path $l -Pattern 'Exception|threw' | Measure-Object).Count; if ($ex -gt 0) { "      exceptions/threw lines: $ex" }
}
