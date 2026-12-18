# The host flow from the menu, without a screen: the game's own load / new game screens driven by HostMenu's test hook.
#   hostflowsuite.ps1 [-InstallBuild] [-TimeoutSec 240]
# Phase 1: a new shop through the flow (gunsmith, perks saving + illiterate + banned from the commissary), bot hf-new.
# Phase 2: the same shop continued from the list, bot hf-again.
# The rig's shop listens on 27732, never on 27700 where the real shop is hosted.
param([switch]$InstallBuild, [int]$TimeoutSec = 240, [int]$Port = $(if ($env:RIG_PORT) { [int]$env:RIG_PORT } else { 27732 }))
if ($Port -eq 27700) { "Port 27700 is the real shop's port: the rig will not use it."; exit 1 }
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path
& "$rig\rig.ps1" stop | Out-Null
if ($InstallBuild) {
  $out = Join-Path (Split-Path -Parent $rig) "src\bin\Release\netstandard2.1"
  Copy-Item "$out\ProbablyTogether.dll" "$rig\game\Mods\ProbablyTogether\ProbablyTogether.dll" -Force
  Copy-Item "$out\manifest.xml" "$rig\game\Mods\ProbablyTogether\manifest.xml" -Force
}
$root = "$rig\data\hostflow"; if (Test-Path $root) { Remove-Item $root -Recurse -Force }
foreach ($d in 'account', 'host') { New-Item -ItemType Directory -Path "$root\$d" -Force | Out-Null; Set-Content "$root\$d\probably-together-lab.txt" "rig" }
Set-Content "$root\host\server.json" (@{ port = $Port; name = "Rig flow shop"; password = "rig"; maxPlayers = 4; individualOutings = $true; playerOwnership = $true } | ConvertTo-Json)
function Phase($name, $bot, $extra) {
  $a = @('--br-ui-host', '--br-ui-hostflow', '--br-ui-host-go', "--br-host-folder=$root\host", "--br-data=$root\account", '--br-name=BotHost', '--br-fps=60', '--br-steamid=76561190000007000', "--br-bot=$bot") + $extra
  & "$rig\rig.ps1" start $name @a | Out-Null
  $log = "$rig\logs\$name.log"; $deadline = (Get-Date).AddSeconds($TimeoutSec); $verdict = $null
  while ((Get-Date) -lt $deadline) {
    Start-Sleep 3
    if (Test-Path $log) { $verdict = Select-String -Path $log -Pattern "\[bot\] (PASS|FAIL) $bot done" | Select-Object -Last 1; if ($verdict) { break } }
  }
  & "$rig\rig.ps1" stop | Out-Null
  "== ${name}: " + $(if ($verdict) { $verdict.Line.Substring(0, [Math]::Min(200, $verdict.Line.Length)) } else { "no verdict line (TIMED OUT after $TimeoutSec s)" })
  if (Test-Path $log) {
    Select-String -Path $log -Pattern 'host flow test|host: |\[bot\] FAIL|server: (no save|loading save)|perks: the shop|Exception' | ForEach-Object { '    ' + $_.Line.Substring(0, [Math]::Min(300, $_.Line.Length)) }
  } else { "    $name : no log" }
}
Phase 'hostflow-new' 'hf-new' @('--br-ui-host-slot=new', '--br-ui-host-scenario=GUNSMITH', '--br-ui-host-perks=saving,illiterate,banned_commissary')
Start-Sleep 3
Phase 'hostflow-again' 'hf-again' @('--br-ui-host-slot=1')
