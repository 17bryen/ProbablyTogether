# "Start a new run" test (0.4.1): two players set up (bay and trade each), the server starts a new run with both
# still connected. They must keep their seats, get new bays with a fanny pack each, and pick trades afresh.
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
    Select-String -Path $l -Pattern '\] members: |\] bays: |\] specs: |Exception' | Select-Object -First 8 | ForEach-Object { "      " + $_.Line.Substring(0, [Math]::Min(240, $_.Line.Length)) }
  }
}
$done = '\[bot\] (PASS|FAIL) \S+ done '

# ---- part 1
$root = "$rig\data\newrun"; if (Test-Path $root) { Remove-Item $root -Recurse -Force }
New-Item -ItemType Directory -Path "$root\server" -Force | Out-Null; Set-Content "$root\server\probably-together-lab.txt" "rig"
$cfg = @{ port = $Port; name = "Rig newrun"; password = "rig"; maxPlayers = 2; counterTakeoverSeconds = 1 }
Set-Content "$root\server\server.json" ($cfg | ConvertTo-Json)
& "$rig\rig.ps1" start "newrun-server" '--br-server' "--br-config=$root\server\server.json" "--br-data=$root\server" '--br-bot=newrun-server' | Out-Null
Wait-ServerUp "$rig\logs\newrun-server.log" $Port
$refused = Select-String -Path "$rig\logs\newrun-server.log" -Pattern '\[Probably Together\] (Not loaded|Changed)' -ErrorAction SilentlyContinue
if ($refused) { & "$rig\rig.ps1" stop | Out-Null; "== newrun: THE GAME DID NOT LOAD THE MOD"; $refused | ForEach-Object { '  ' + $_.Line }; return }
Start-Client "newrun-a" $root "a" "newrun-a" 76561190000007001
Wait-Joined "$rig\logs\newrun-server.log" 1
Start-Client "newrun-b" $root "b" "newrun-b" 76561190000007002
[void](Wait-Log "$rig\logs\newrun-a.log" $done $TimeoutSec)
[void](Wait-Log "$rig\logs\newrun-server.log" $done 60)
Start-Sleep 1
& "$rig\rig.ps1" stop | Out-Null
Report "new run with everybody connected (seats kept, new bays with a pack each, trades picked afresh)" @("$rig\logs\newrun-server.log", "$rig\logs\newrun-a.log", "$rig\logs\newrun-b.log")

