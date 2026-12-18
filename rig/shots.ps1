# A tour of the 0.8.0 screens in WINDOWED rig copies, with a picture of each screen (ProbablyTogether.UI.ShotTour).
#   shots.ps1 [-InstallBuild] [-Out <folder>] [-MenusOnly]   (-MenusOnly: only the menu windows, about a minute)
# Three runs: the host flow from the menu into a new shop; a second copy joining that shop (trade and perk screens);
# the list of hosted shops with the shop in it. The rig's shop listens on 27733, never on 27700.
param([switch]$InstallBuild, [switch]$MenusOnly, [string]$Out = "", [int]$Port = 27733, [int]$Width = 1600, [int]$Height = 900)
if ($Port -eq 27700) { "Port 27700 is the real shop's port: the rig will not use it."; exit 1 }
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Out) { $Out = "$rig\shots" }
& "$rig\rig.ps1" stop | Out-Null
if ($InstallBuild) {
  $bin = Join-Path (Split-Path -Parent $rig) "src\bin\Release\netstandard2.1"
  Copy-Item "$bin\ProbablyTogether.dll" "$rig\game\Mods\ProbablyTogether\ProbablyTogether.dll" -Force
  Copy-Item "$bin\manifest.xml" "$rig\game\Mods\ProbablyTogether\manifest.xml" -Force
}
if (Test-Path $Out) { Remove-Item "$Out\*.png" -Force -ErrorAction SilentlyContinue } else { New-Item -ItemType Directory -Path $Out -Force | Out-Null }
$root = "$rig\data\shots"; if (Test-Path $root) { Remove-Item $root -Recurse -Force }
foreach ($d in 'account-h', 'account-b', 'host') { New-Item -ItemType Directory -Path "$root\$d" -Force | Out-Null; Set-Content "$root\$d\probably-together-lab.txt" "rig" }
Set-Content "$root\host\server.json" (@{ port = $Port; name = "The Corner Shop"; password = "rig"; maxPlayers = 4; individualOutings = $true; playerOwnership = $true } | ConvertTo-Json)
function WaitLog($name, $pattern, $sec) {
  $log = "$rig\logs\$name.log"; $deadline = (Get-Date).AddSeconds($sec)
  while ((Get-Date) -lt $deadline) { Start-Sleep 2; if ((Test-Path $log) -and (Select-String -Path $log -Pattern $pattern -Quiet)) { Start-Sleep 3; return $true } }
  return $false
}
function Lines($name) { $log = "$rig\logs\$name.log"; if (Test-Path $log) { Select-String -Path $log -Pattern 'shots: |Exception|ui: the game''s|host: the list' | ForEach-Object { '    ' + $_.Line.Substring(0, [Math]::Min(220, $_.Line.Length)) } } else { "    no log" } }
$win = @('-screen-fullscreen', '0', '-screen-width', "$Width", '-screen-height', "$Height")
if (-not $MenusOnly) {
$hostArgs = $win + @("--br-shots=$Out", '--br-shots-mode=host', '--br-ui-host-scenario=GUNSMITH', '--br-ui-host-perks=saving,alert', "--br-host-folder=$root\host", "--br-data=$root\account-h", '--br-name=Bellun', '--br-fps=60', '--br-steamid=76561190000007000', '--br-bot=shots')
& "$rig\rig.ps1" startwin 'shots-host' @hostArgs | Out-Null
$ok = WaitLog 'shots-host' 'shots: .*host-in-the-shop' 240
"== host flow: " + $(if ($ok) { 'done' } else { 'DID NOT FINISH' }); Lines 'shots-host'
if ($ok) {
  $joinArgs = $win + @("--br-shots=$Out", '--br-shots-mode=join', "--br-join=127.0.0.1:$Port", '--br-password=rig', '--br-name=Blink', "--br-data=$root\account-b", '--br-fps=60', '--br-steamid=76561190000007002', '--br-bot=shots')
  & "$rig\rig.ps1" startwin 'shots-join' @joinArgs | Out-Null
  $ok2 = WaitLog 'shots-join' 'shots: .*join-back-in-the-shop' 330
  "== joining player: " + $(if ($ok2) { 'done' } else { 'DID NOT FINISH' }); Lines 'shots-join'
}
& "$rig\rig.ps1" stop | Out-Null
Start-Sleep 3
$listArgs = $win + @("--br-shots=$Out", '--br-shots-mode=list', "--br-host-folder=$root\host", "--br-data=$root\account-h", '--br-name=Bellun', '--br-fps=60', '--br-steamid=76561190000007000', '--br-bot=shots')
& "$rig\rig.ps1" startwin 'shots-list' @listArgs | Out-Null
$ok3 = WaitLog 'shots-list' 'shots: .*host-list-with-a-shop' 120
"== list with a shop: " + $(if ($ok3) { 'done' } else { 'DID NOT FINISH' }); Lines 'shots-list'
& "$rig\rig.ps1" stop | Out-Null
}
$menuArgs = $win + @("--br-shots=$Out", '--br-shots-mode=menus', "--br-data=$root\account-b", '--br-name=Blink', '--br-fps=60', '--br-steamid=76561190000007002', '--br-bot=shots')
& "$rig\rig.ps1" startwin 'shots-menus' @menuArgs | Out-Null
$ok4 = WaitLog 'shots-menus' 'shots: menus-done' 120
"== menu windows: " + $(if ($ok4) { 'done' } else { 'DID NOT FINISH' }); Lines 'shots-menus'
& "$rig\rig.ps1" stop | Out-Null
"pictures in ${Out}:"; Get-ChildItem $Out -Filter *.png | Sort-Object Name | ForEach-Object { '    ' + $_.Name + '  ' + [int]($_.Length / 1024) + ' KB' }
