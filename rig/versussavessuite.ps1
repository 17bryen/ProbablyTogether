# The host's saves, Rival Shops, two phases. Phase 1: a host and B play two nights; the host loads lobby day 2 from
# the list in the shop and every shop goes back in place. Phase 2: the host flow loads the oldest kept day from the
# drawer on the menu's list and the run continues from it. Never uses 27700.
param([int]$TimeoutSec = 720, [int]$Port = $(if ($env:RIG_PORT) { [int]$env:RIG_PORT } else { 27757 }))
if ($Port -eq 27700) { "Port 27700 is the real shop's port: the rig will not use it."; exit 1 }
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path
. "$rig\lib.ps1"
& "$rig\rig.ps1" stop | Out-Null
$root = "$rig\data\versus-saves"; if (Test-Path $root) { Remove-Item $root -Recurse -Force }
foreach ($d in 'host','b','account') { New-Item -ItemType Directory -Path "$root\$d" -Force | Out-Null; Set-Content "$root\$d\probably-together-lab.txt" "rig" }
$cfg = @{ port = $Port; name = "Rig versus saves"; password = "rig"; maxPlayers = 4; readyTimeoutSeconds = 45; versusMode = 'days'; versusDays = 10; newRun = @{ scenario = 'WATER_MERCHANT'; difficulty = 'normal' } }
Set-Content "$root\host\server.json" ($cfg | ConvertTo-Json)
function Report($phase, $logs, $done) {
  "== versus-saves $phase on port $Port ($(if ($done) { 'finished' } else { 'TIMED OUT after ' + $TimeoutSec + ' s' }))"
  foreach ($l in $logs) {
    $n = [IO.Path]::GetFileNameWithoutExtension($l)
    if (-not (Test-Path $l)) { "  ${n}: no log"; continue }
    $verdict = Select-String -Path $l -Pattern '\[bot\] (PASS|FAIL) \S+ done ' | Select-Object -Last 1
    $pass = (Select-String -Path $l -Pattern '\[bot\] PASS ' | Measure-Object).Count; $fail = (Select-String -Path $l -Pattern '\[bot\] FAIL ' | Measure-Object).Count
    "  ${n}: pass $pass fail $fail :: " + $(if ($verdict) { $verdict.Line.Substring(0, [Math]::Min(170, $verdict.Line.Length)) } else { 'no verdict line' })
    Select-String -Path $l -Pattern '\[bot\] FAIL ' | Select-Object -First 6 | ForEach-Object { "      " + $_.Line.Substring(0, [Math]::Min(330, $_.Line.Length)) }
    $ex = (Select-String -Path $l -Pattern 'Exception|threw' | Measure-Object).Count; if ($ex -gt 0) { "      exceptions/threw lines: $ex" }
  }
}
function Wait-Bots($logs) {
  $deadline = (Get-Date).AddSeconds($TimeoutSec); $done = $false
  while ((Get-Date) -lt $deadline -and -not $done) {
    Start-Sleep 1
    $done = $true
    foreach ($l in $logs) { if (-not (Test-Path $l) -or -not (Select-String -Path $l -Pattern '\[bot\] INFO bot all scripts finished' -Quiet)) { $done = $false } }
    # A bot's failed verdict ends the test: the others would only wait out their timeouts.
    if (-not $done -and @($logs | Where-Object { Test-LogLine $_ '\[bot\] FAIL \S+ done ' }).Count -gt 0) { $done = $true }
    if ($done) { Start-Sleep 1 }
  }
  return $done
}

& "$rig\rig.ps1" start "vsv-host" '--br-host' '--br-versus=1' "--br-config=$root\host\server.json" "--br-data=$root\host" "--br-host-folder=$root\host" '--br-name=BotHost' '--br-fps=60' '--br-steamid=76561190000007000' '--br-bot=vs-svh' | Out-Null
Wait-ServerUp "$rig\logs\vsv-host.log" $Port
$refused = Select-String -Path "$rig\logs\vsv-host.log" -Pattern '\[Probably Together\] (Not loaded|Changed)' -ErrorAction SilentlyContinue
if ($refused) { & "$rig\rig.ps1" stop | Out-Null; "== versus-saves: THE GAME DID NOT LOAD THE MOD"; $refused | ForEach-Object { '  ' + $_.Line }; return }
& "$rig\rig.ps1" start "vsv-b" "--br-join=127.0.0.1:$Port" '--br-password=rig' '--br-name=BotB' '--br-fps=60' '--br-steamid=76561190000007002' "--br-data=$root\b" '--br-versus-scenario=GUNSMITH' '--br-bot=vs-svb' | Out-Null
$logs = @("$rig\logs\vsv-host.log", "$rig\logs\vsv-b.log")
$done = Wait-Bots $logs
& "$rig\rig.ps1" stop | Out-Null
Report 'phase 1' $logs $done

Start-Sleep 2
& "$rig\rig.ps1" start "vsv-menu" '--br-ui-host' '--br-ui-hostflow' '--br-ui-host-go' "--br-host-folder=$root\host" "--br-data=$root\account" '--br-ui-host-slot=run' '--br-ui-host-drawer=oldest' '--br-ui-host-copy=RenamedCopy' '--br-name=BotHost' '--br-fps=60' '--br-steamid=76561190000007000' '--br-bot=vs-svh2' | Out-Null
$logs = @("$rig\logs\vsv-menu.log")
$done = Wait-Bots $logs
& "$rig\rig.ps1" stop | Out-Null
Report 'phase 2' $logs $done
if (Test-Path "$rig\logs\vsv-menu.log") { Select-String -Path "$rig\logs\vsv-menu.log" -Pattern 'host flow test: (drawer|Load on|no earlier|Duplicate|the first click|the copy)' | ForEach-Object { '    ' + $_.Line.Substring(0, [Math]::Min(300, $_.Line.Length)) } }
