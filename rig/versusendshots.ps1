# Pictures of the Rival Shops end screens in WINDOWED rig copies: a host and one player play one day that the player
# wins, and each copy saves its end screen's panel and every page of its run summary (victory-*, defeat-*).
#   versusendshots.ps1 [-Mode buyout|days] [-Out <folder>]   (default: rig\shots\end-<mode>)
# Never uses 27700.
param([ValidateSet('buyout', 'days')][string]$Mode = 'buyout', [string]$Out = "", [int]$TimeoutSec = 600, [int]$Port = 27736, [int]$Width = 1920, [int]$Height = 1080)
if ($Port -eq 27700) { "Port 27700 is the real shop's port: the rig will not use it."; exit 1 }
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path
. "$rig\lib.ps1"
if (-not $Out) { $Out = "$rig\shots\end-$Mode" }
if (Test-Path $Out) { Remove-Item "$Out\*.png" -Force -ErrorAction SilentlyContinue } else { New-Item -ItemType Directory -Path $Out -Force | Out-Null }
& "$rig\rig.ps1" stop | Out-Null
$root = "$rig\data\versus-endshots"; if (Test-Path $root) { Remove-Item $root -Recurse -Force }
foreach ($d in 'host','b') {
  New-Item -ItemType Directory -Path "$root\$d" -Force | Out-Null; Set-Content "$root\$d\probably-together-lab.txt" "rig"
  if (Test-Path "$rig\approved-settings.es3") { Copy-Item "$rig\approved-settings.es3" "$root\$d\SaveFile.es3" -Force }
}
$days = if ($Mode -eq 'buyout') { 3 } else { 1 }
$cfg = @{ port = $Port; name = "Rig versus"; password = "rig"; maxPlayers = 4; readyTimeoutSeconds = 45; versusMode = $Mode; versusDays = $days; newRun = @{ scenario = 'WATER_MERCHANT'; difficulty = 'normal' } }
Set-Content "$root\host\server.json" ($cfg | ConvertTo-Json)
$win = @('-screen-fullscreen', '0', '-screen-width', "$Width", '-screen-height', "$Height")
& "$rig\rig.ps1" startwin "vses-host" @($win + @('--br-host', '--br-versus=1', "--br-config=$root\host\server.json", "--br-data=$root\host", '--br-name=Bellun', '--br-fps=60', '--br-steamid=76561190000007000', "--br-endshots=$Out", '--br-bot=vs-esh')) | Out-Null
Wait-ServerUp "$rig\logs\vses-host.log" $Port 180
& "$rig\rig.ps1" startwin "vses-b" @($win + @("--br-join=127.0.0.1:$Port", '--br-password=rig', '--br-name=Blink', '--br-fps=60', '--br-steamid=76561190000007002', "--br-data=$root\b", '--br-versus-scenario=GUNSMITH', "--br-endshots=$Out", '--br-bot=vs-esb')) | Out-Null
$logs = @("$rig\logs\vses-host.log", "$rig\logs\vses-b.log")
$deadline = (Get-Date).AddSeconds($TimeoutSec); $done = $false
while ((Get-Date) -lt $deadline -and -not $done) {
  Start-Sleep 2
  $done = $true
  foreach ($l in $logs) { if (-not (Test-Path $l) -or -not (Select-String -Path $l -Pattern '\[bot\] INFO bot all scripts finished' -Quiet)) { $done = $false } }
  if (-not $done -and @($logs | Where-Object { Test-LogLine $_ '\[bot\] FAIL \S+ done ' }).Count -gt 0) { $done = $true }
}
Start-Sleep 2
& "$rig\rig.ps1" stop | Out-Null
"== versus end shots ($Mode) $(if ($done) { 'finished' } else { 'TIMED OUT after ' + $TimeoutSec + ' s' })"
foreach ($l in $logs) {
  $n = [IO.Path]::GetFileNameWithoutExtension($l)
  if (-not (Test-Path $l)) { "  ${n}: no log"; continue }
  $verdict = Select-String -Path $l -Pattern '\[bot\] (PASS|FAIL) \S+ done ' | Select-Object -Last 1
  "  ${n}: " + $(if ($verdict) { $verdict.Line.Substring(0, [Math]::Min(170, $verdict.Line.Length)) } else { 'no verdict line' })
  Select-String -Path $l -Pattern '\[bot\] FAIL ' | Select-Object -First 6 | ForEach-Object { "      " + $_.Line.Substring(0, [Math]::Min(330, $_.Line.Length)) }
}
Get-ChildItem $Out -Filter *.png | ForEach-Object { "  " + $_.Name }
