# Owned storage bays test (0.4): a shop with 2 seats on a headless server.
#  Part 1: A and B each get a bay. Each stocks its own. A tries to put into, take from, unload, bin, sell-position and
#          sort B's bay (all refused), then moves it around the storage (allowed). B leaves; A is still refused.
#  Part 2: the saved shop is started again with A alone: B's bay is still B's and still locked.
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
function Start-Client($name, $root, $dir, $bot, $steam, [switch]$Exit) {
  New-Item -ItemType Directory -Path "$root\$dir" -Force | Out-Null; Set-Content "$root\$dir\probably-together-lab.txt" "rig"
  $a = @("--br-join=127.0.0.1:$Port", '--br-password=rig', "--br-name=$dir", '--br-fps=60', "--br-data=$root\$dir", "--br-steamid=$steam", "--br-bot=$bot")
  if ($Exit) { $a += '--br-bot-exit' }
  & "$rig\rig.ps1" start $name @a | Out-Null
}
function Report($title, $logs) {
  "== $title"
  foreach ($l in $logs) {
    $n = [IO.Path]::GetFileNameWithoutExtension($l)
    if (-not (Test-Path $l)) { "  ${n}: no log"; continue }
    $verdict = Select-String -Path $l -Pattern '\[bot\] (PASS|FAIL) \S+ done ' | Select-Object -Last 1
    $pass = (Select-String -Path $l -Pattern '\[bot\] PASS ' | Measure-Object).Count; $fail = (Select-String -Path $l -Pattern '\[bot\] FAIL ' | Measure-Object).Count
    "  ${n}: pass $pass fail $fail :: " + $(if ($verdict) { $verdict.Line.Substring(0, [Math]::Min(150, $verdict.Line.Length)) } else { 'no verdict line' })
    Select-String -Path $l -Pattern '\[bot\] FAIL ' | Select-Object -First 6 | ForEach-Object { "      " + $_.Line.Substring(0, [Math]::Min(380, $_.Line.Length)) }
    Select-String -Path $l -Pattern '\] specs: |] bays: |Exception' | Select-Object -First 8 | ForEach-Object { "      " + $_.Line.Substring(0, [Math]::Min(240, $_.Line.Length)) }
  }
}
$done = '\[bot\] (PASS|FAIL) \S+ done '

# ---- part 1
$root = "$rig\data\specs-1"; if (Test-Path $root) { Remove-Item $root -Recurse -Force }
New-Item -ItemType Directory -Path "$root\server" -Force | Out-Null; Set-Content "$root\server\probably-together-lab.txt" "rig"
$cfg = @{ port = $Port; name = "Rig specs"; password = "rig"; maxPlayers = 2; counterTakeoverSeconds = 1 }
Set-Content "$root\server\server.json" ($cfg | ConvertTo-Json)
& "$rig\rig.ps1" start "specs1-server" '--br-server' "--br-config=$root\server\server.json" "--br-data=$root\server" '--br-bot=specs-server' | Out-Null
Wait-ServerUp "$rig\logs\specs1-server.log" $Port
$refused = Select-String -Path "$rig\logs\specs1-server.log" -Pattern '\[Probably Together\] (Not loaded|Changed)' -ErrorAction SilentlyContinue
if ($refused) { & "$rig\rig.ps1" stop | Out-Null; "== specs: THE GAME DID NOT LOAD THE MOD"; $refused | ForEach-Object { '  ' + $_.Line }; return }
Start-Client "specs1-a" $root "a" "specs-a" 76561190000007001
Wait-Joined "$rig\logs\specs1-server.log" 1
Start-Client "specs1-b" $root "b" "specs-b" 76561190000007002 -Exit
[void](Wait-Log "$rig\logs\specs1-a.log" $done $TimeoutSec)
[void](Wait-Log "$rig\logs\specs1-server.log" $done 60)
Start-Sleep 1
& "$rig\rig.ps1" stop | Out-Null
Report "specializations, part 1 (the shop.s trade for seat 1, a picked one for seat 2, machines closed to the other)" @("$rig\logs\specs1-server.log", "$rig\logs\specs1-a.log", "$rig\logs\specs1-b.log")

# ---- part 2: the saved shop again
$save = "$root\server\save_1.es3"
if (-not (Test-Path $save)) { "== specializations, part 2: no save from part 1"; return }
$root2 = "$rig\data\specs-2"; if (Test-Path $root2) { Remove-Item $root2 -Recurse -Force }
New-Item -ItemType Directory -Path "$root2\server" -Force | Out-Null; Set-Content "$root2\server\probably-together-lab.txt" "rig"
Copy-Item $save "$root2\server\save_1.es3"; if (Test-Path "$root\server\saves_index.es3") { Copy-Item "$root\server\saves_index.es3" "$root2\server\saves_index.es3" }
Set-Content "$root2\server\server.json" ($cfg | ConvertTo-Json)
& "$rig\rig.ps1" start "specs2-server" '--br-server' "--br-config=$root2\server\server.json" "--br-data=$root2\server" '--br-bot=server-ready' | Out-Null
Wait-ServerUp "$rig\logs\specs2-server.log" $Port
Start-Client "specs2-a" $root2 "a" "specs-a2" 76561190000007001
[void](Wait-Log "$rig\logs\specs2-a.log" $done 200)
Start-Sleep 1
& "$rig\rig.ps1" stop | Out-Null
Report "specializations, part 2 (restart from the save: the absent player.s trade and machines are remembered)" @("$rig\logs\specs2-server.log", "$rig\logs\specs2-a.log")
