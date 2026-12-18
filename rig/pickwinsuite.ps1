# The trade pick window with two players choosing at once (0.4.5): a shop with 3 seats on a headless server.
#   A takes seat 1 (the shop's own trade). B and C are shown the pick window (--br-spec-window).
#   C reloads its shop while choosing (the window must come back), B picks first (C's window must stay, one trade fewer),
#   then C picks.
param([int]$Port = $(if ($env:RIG_PORT) { [int]$env:RIG_PORT } else { 27721 }), [int]$TimeoutSec = 420, [switch]$InstallBuild)
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path
. "$rig\lib.ps1"
& "$rig\rig.ps1" stop | Out-Null
if ($InstallBuild) {
  $out = Join-Path (Split-Path -Parent $rig) "src\bin\Release\netstandard2.1"
  Copy-Item "$out\ProbablyTogether.dll" "$rig\game\Mods\ProbablyTogether\ProbablyTogether.dll" -Force
  Copy-Item "$out\manifest.xml" "$rig\game\Mods\ProbablyTogether\manifest.xml" -Force
}
function Wait-Log($log, $pattern, $sec) {
  $until = (Get-Date).AddSeconds($sec)
  while ((Get-Date) -lt $until) { if ((Test-Path $log) -and (Select-String -Path $log -Pattern $pattern -Quiet)) { return $true }; Start-Sleep -Milliseconds 500 }
  return $false
}
function Start-Client($name, $root, $dir, $bot, $steam, [string[]]$More = @()) {
  New-Item -ItemType Directory -Path "$root\$dir" -Force | Out-Null; Set-Content "$root\$dir\probably-together-lab.txt" "rig"
  $a = @("--br-join=127.0.0.1:$Port", '--br-password=rig', "--br-name=$dir", '--br-fps=60', "--br-data=$root\$dir", "--br-steamid=$steam", "--br-bot=$bot") + $More
  & "$rig\rig.ps1" start $name @a | Out-Null
}
$done = '\[bot\] (PASS|FAIL) \S+ done '
$root = "$rig\data\pickwin"; if (Test-Path $root) { Remove-Item $root -Recurse -Force }
New-Item -ItemType Directory -Path "$root\server" -Force | Out-Null; Set-Content "$root\server\probably-together-lab.txt" "rig"
$cfg = @{ port = $Port; name = "Rig pick window"; password = "rig"; maxPlayers = 3; counterTakeoverSeconds = 1 }
Set-Content "$root\server\server.json" ($cfg | ConvertTo-Json)
& "$rig\rig.ps1" start "pickwin-server" '--br-server' "--br-config=$root\server\server.json" "--br-data=$root\server" '--br-bot=server-ready' | Out-Null
Wait-ServerUp "$rig\logs\pickwin-server.log" $Port
$refused = Select-String -Path "$rig\logs\pickwin-server.log" -Pattern '\[Probably Together\] (Not loaded|Changed)' -ErrorAction SilentlyContinue
if ($refused) { & "$rig\rig.ps1" stop | Out-Null; "== pick window: THE GAME DID NOT LOAD THE MOD"; $refused | ForEach-Object { '  ' + $_.Line }; return }
Start-Client "pickwin-a" $root "a" "pickwin-a" 76561190000007001
Wait-Joined "$rig\logs\pickwin-server.log" 1
Start-Client "pickwin-b" $root "b" "pickwin-b" 76561190000007002 @('--br-spec-window')
Wait-Joined "$rig\logs\pickwin-server.log" 2
Start-Client "pickwin-c" $root "c" "pickwin-c" 76561190000007003 @('--br-spec-window')
[void](Wait-Log "$rig\logs\pickwin-c.log" $done $TimeoutSec)
[void](Wait-Log "$rig\logs\pickwin-b.log" $done 60)
[void](Wait-Log "$rig\logs\pickwin-a.log" $done 60)
Start-Sleep 1
& "$rig\rig.ps1" stop | Out-Null
"== the trade pick window: two players choosing at once, and a reload while choosing"
foreach ($n in 'pickwin-server', 'pickwin-a', 'pickwin-b', 'pickwin-c') {
  $l = "$rig\logs\$n.log"
  if (-not (Test-Path $l)) { "  ${n}: no log"; continue }
  $verdict = Select-String -Path $l -Pattern $done | Select-Object -Last 1
  $pass = (Select-String -Path $l -Pattern '\[bot\] PASS ' | Measure-Object).Count; $fail = (Select-String -Path $l -Pattern '\[bot\] FAIL ' | Measure-Object).Count
  "  ${n}: pass $pass fail $fail :: " + $(if ($verdict) { $verdict.Line.Substring(0, [Math]::Min(150, $verdict.Line.Length)) } else { 'no verdict line' })
  Select-String -Path $l -Pattern '\[bot\] FAIL ' | Select-Object -First 6 | ForEach-Object { "      " + $_.Line.Substring(0, [Math]::Min(380, $_.Line.Length)) }
  Select-String -Path $l -Pattern '\] specs: |Exception' | Select-Object -First 8 | ForEach-Object { "      " + $_.Line.Substring(0, [Math]::Min(240, $_.Line.Length)) }
}
