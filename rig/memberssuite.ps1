# Player records test (0.4): a shop with 2 seats on a headless server.
#  Part 1: A takes seat 1, B takes seat 2 (rent x1.5, +2 customers), B leaves (seat and scaling stay),
#          a stranger is refused, B comes back to seat 2. The server saves.
#  Part 2: the saved shop is started again; A alone still pays for two; a stranger is still refused.
# Every bot gets its own made-up Steam id (the rig copies all run under one real account).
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
    Select-String -Path $l -Pattern '\[bot\] FAIL ' | Select-Object -First 5 | ForEach-Object { "      " + $_.Line.Substring(0, [Math]::Min(360, $_.Line.Length)) }
    Select-String -Path $l -Pattern '\] members: |crew customers: day' | Select-Object -First 12 | ForEach-Object { "      " + $_.Line.Substring(0, [Math]::Min(260, $_.Line.Length)) }
  }
}
$done = '\[bot\] (PASS|FAIL) \S+ done '

# ---- part 1
$root = "$rig\data\members-1"; if (Test-Path $root) { Remove-Item $root -Recurse -Force }
New-Item -ItemType Directory -Path "$root\server" -Force | Out-Null; Set-Content "$root\server\probably-together-lab.txt" "rig"
$cfg = @{ port = $Port; name = "Rig members"; password = "rig"; maxPlayers = 2; counterTakeoverSeconds = 1 }
Set-Content "$root\server\server.json" ($cfg | ConvertTo-Json)
& "$rig\rig.ps1" start "members1-server" '--br-server' "--br-config=$root\server\server.json" "--br-data=$root\server" '--br-crew-anyday=1' '--br-bot=members-server' | Out-Null
Wait-ServerUp "$rig\logs\members1-server.log" $Port
$refused = Select-String -Path "$rig\logs\members1-server.log" -Pattern '\[Probably Together\] (Not loaded|Changed)' -ErrorAction SilentlyContinue
if ($refused) { & "$rig\rig.ps1" stop | Out-Null; "== members: THE GAME DID NOT LOAD THE MOD"; $refused | ForEach-Object { '  ' + $_.Line }; return }
Start-Client "members1-a" $root "a" "members-a" 76561190000007001
Wait-Joined "$rig\logs\members1-server.log" 1
Start-Client "members1-b" $root "b" "members-b" 76561190000007002 -Exit
[void](Wait-Log "$rig\logs\members1-b.log" $done 150)
Wait-Left "$rig\logs\members1-server.log" 1
Start-Client "members1-stranger" $root "c" "members-stranger" 76561190000007003 -Exit
[void](Wait-Log "$rig\logs\members1-stranger.log" $done 120)
Start-Sleep 1
Start-Client "members1-b2" $root "b2" "members-b" 76561190000007002
[void](Wait-Log "$rig\logs\members1-a.log" $done $TimeoutSec)
[void](Wait-Log "$rig\logs\members1-server.log" $done 90)
Start-Sleep 1
& "$rig\rig.ps1" stop | Out-Null
Report "members, part 1 (seats, leave, refusal, return)" @("$rig\logs\members1-server.log", "$rig\logs\members1-a.log", "$rig\logs\members1-b.log", "$rig\logs\members1-stranger.log", "$rig\logs\members1-b2.log")

# ---- part 2: the saved shop again
$save = "$root\server\save_1.es3"
if (-not (Test-Path $save)) { "== members, part 2: no save from part 1"; return }
$root2 = "$rig\data\members-2"; if (Test-Path $root2) { Remove-Item $root2 -Recurse -Force }
New-Item -ItemType Directory -Path "$root2\server" -Force | Out-Null; Set-Content "$root2\server\probably-together-lab.txt" "rig"
Copy-Item $save "$root2\server\save_1.es3"; if (Test-Path "$root\server\saves_index.es3") { Copy-Item "$root\server\saves_index.es3" "$root2\server\saves_index.es3" }
Set-Content "$root2\server\server.json" ($cfg | ConvertTo-Json)
& "$rig\rig.ps1" start "members2-server" '--br-server' "--br-config=$root2\server\server.json" "--br-data=$root2\server" '--br-bot=server-ready' | Out-Null
Wait-ServerUp "$rig\logs\members2-server.log" $Port
Start-Client "members2-a" $root2 "a" "members-solo" 76561190000007001
Wait-Joined "$rig\logs\members2-server.log" 1; Start-Sleep 2
Start-Client "members2-stranger" $root2 "d" "members-stranger" 76561190000007004 -Exit
[void](Wait-Log "$rig\logs\members2-a.log" $done 200)
Start-Sleep 1
& "$rig\rig.ps1" stop | Out-Null
Report "members, part 2 (restart from the save: one player connected, two seats remembered)" @("$rig\logs\members2-server.log", "$rig\logs\members2-a.log", "$rig\logs\members2-stranger.log")
