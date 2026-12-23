# Test rig: runs this checkout's game folder (rig\copy, linked to the copy setup.ps1 made) headless, muted, on its own
# port and data folder. Never touches the installed game, its Mods folder or the hosted shops.
#   rig.ps1 start <name> <game args...>   -> starts one headless instance, log at rig\logs\<name>.log
#   rig.ps1 startwin <name> <game args...> -> the same with a window
#   rig.ps1 stop                          -> stops this checkout's instances (only RIG_GROUP's when set)
#   rig.ps1 stopall                       -> stops the instances of every checkout of the repo
#   rig.ps1 list
param([Parameter(Position=0)][string]$Cmd = "list", [Parameter(Position=1)][string]$Name = "", [Parameter(Position=2, ValueFromRemainingArguments=$true)][string[]]$Rest)
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path
. "$rig\lib.ps1"
$gameDir = Get-GameDir $rig
$exe = Join-Path $gameDir "Probably Stolen.exe"
function Under([string]$path, [string]$dir) { return $path -and $path.StartsWith($dir.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) }
function RigProcs { Get-Process -Name 'Probably*' -ErrorAction SilentlyContinue | Where-Object { Under $_.Path $rig } }
# RIG_GROUP (set by check.ps1 for each test): stop then stops only that group's copies.
$group = if ($env:RIG_GROUP) { $env:RIG_GROUP } else { '_' }
$runDir = Join-Path $rig "run\$group"
function GroupProcs { if (-not (Test-Path $runDir)) { return @() }; @(Get-ChildItem $runDir -Filter *.pid | ForEach-Object { $id = [int](Get-Content $_.FullName -TotalCount 1); Get-Process -Id $id -ErrorAction SilentlyContinue | Where-Object { Under $_.Path $rig } }) }
# Every copy reads the shared settings file at start: no sound, and the volumes written as zero.
function Set-Silent([string]$file) {
  if (-not (Test-Path $file)) { return }
  $t = [IO.File]::ReadAllText($file); $s = $t
  foreach ($k in 'masterVolume', 'musicVolume', 'backgroundVolume', 'dialogVolume') {
    $rx = '"' + $k + '":\{"__type":"float","value":[^}]*\}'
    $v = '"' + $k + '":{"__type":"float","value":0}'
    if ($s -match $rx) { $s = [regex]::Replace($s, $rx, $v) } elseif ($s.TrimEnd().EndsWith('}')) { $s = $s.TrimEnd(); $s = $s.Substring(0, $s.Length - 1) + ',' + $v + '}' }
  }
  if ($s -ne $t) { [IO.File]::WriteAllText($file, $s) }
}
# check.ps1 reads this file to find each test's logs and start-up problems.
function Note([string]$line) { New-Item -ItemType Directory -Force (Join-Path $rig 'logs') | Out-Null; Add-Content (Join-Path $rig "logs\_group-$group.txt") $line }
$settings = Join-Path $env:USERPROFILE 'AppData\LocalLow\Questing Goose RigLab\Probably Stolen\SaveFile.es3'
$approved = Join-Path (Get-SharedRig $rig) 'approved-settings.es3'

# Copies share one settings folder, which the game writes while it loads mods: one copy at a time loads, across every
# test and checkout, until its bot has started. The wait never gives up silently.
$startGate = 'Local\ProbablyTogetherRigStart'
$queueSec = 900; $loadSec = 150

function Start-Copy([string[]]$GameArgs, [switch]$Window) {
  $log = Join-Path $rig "logs\$Name.log"; if (Test-Path $log) { Remove-Item $log -Force }
  $a = @('-logFile', "`"$log`"")
  if (-not $Window) { $a = @('-batchmode', '-nographics') + $a }
  $a += $GameArgs
  $ts = if ($env:RIG_TIMESCALE) { $env:RIG_TIMESCALE } else { '10' }
  if (-not $Window -and $ts -ne '1' -and -not ($GameArgs -match '^--br-timescale=')) { $a += "--br-timescale=$ts" }
  Note "log $log"
  $gate = New-Object System.Threading.Mutex($false, $startGate)
  $held = $false
  try { $held = $gate.WaitOne($queueSec * 1000) } catch [System.Threading.AbandonedMutexException] { $held = $true }
  if (-not $held) { $gate.Dispose(); Note "infra $Name waited $queueSec s for its turn to start"; "rig '$Name' NOT STARTED (start queue)"; return }
  try {
    if (-not (Test-Path $exe)) { Sync-GameCopy $rig }
    $hasApproval = $false; try { $hasApproval = (Test-Path $settings) -and ([IO.File]::ReadAllText($settings)).Contains('modTrustStore') } catch { $hasApproval = $true }
    if ($hasApproval) { Copy-Item $settings $approved -Force -ErrorAction SilentlyContinue }
    elseif (Test-Path $approved) { Copy-Item $approved $settings -Force; Note "info $Name the settings file had lost the mod approval; the approved copy was put back" }
    try { Set-Silent $settings } catch { }
    # A copy with its own data folder reads the options file there: give it the rig's silent copy.
    foreach ($r in $GameArgs) { if ("$r" -match '^--br-data=(.+)$') { $dd = $Matches[1].Trim('"'); New-Item -ItemType Directory -Force $dd | Out-Null; $own = Join-Path $dd 'SaveFile.es3'; if (-not (Test-Path $own) -and (Test-Path $approved)) { Copy-Item $approved $own -Force }; try { Set-Silent $own } catch { } } }
    $p = if ($Window) { Start-Process -FilePath $exe -WorkingDirectory $gameDir -ArgumentList $a -PassThru } else { Start-Process -FilePath $exe -WorkingDirectory $gameDir -ArgumentList $a -PassThru -WindowStyle Hidden }
    New-Item -ItemType Directory -Force $runDir | Out-Null; Set-Content (Join-Path $runDir "$Name.pid") $p.Id
    $loaded = Wait-Until { $p.HasExited -or (Test-LogLine $log '\[bot\] INFO bot starting|\[ModLoader\] audit: end|\[Probably Together\] (Not loaded|Changed)') } $loadSec 200
    if ($p.HasExited) { Note "infra $Name exited while starting (code $($p.ExitCode))" }
    elseif (-not $loaded) { Note "infra $Name took over $loadSec s to load" }
  } finally { $gate.ReleaseMutex(); $gate.Dispose() }
  $mute = Join-Path $rig 'set-process-mute.ps1'
  if (Test-Path $mute) { Start-Job -ScriptBlock { param($m, $id) & $m -ProcessId $id -Mute 1 -WaitSeconds 40 } -ArgumentList $mute, $p.Id | Out-Null }
  "rig '$Name' pid $($p.Id)$(if ($Window) { ' (windowed)' })"
}

switch ($Cmd) {
  "start" { Start-Copy $Rest }
  "startwin" { Start-Copy $Rest -Window }
  "stop" {
    $ps = if ($env:RIG_GROUP) { GroupProcs } else { RigProcs }
    $ps | Stop-Process -Force -ErrorAction SilentlyContinue
    $ps | Wait-Process -Timeout 15 -ErrorAction SilentlyContinue
    if ($env:RIG_GROUP) { Remove-Item $runDir -Recurse -Force -ErrorAction SilentlyContinue } else { Remove-Item (Join-Path $rig 'run') -Recurse -Force -ErrorAction SilentlyContinue }
    "stopped $(@($ps).Count) rig instance(s)"
  }
  "stopall" {
    $repo = Split-Path -Parent (Get-SharedRig $rig)
    $ps = @(Get-Process -Name 'Probably*' -ErrorAction SilentlyContinue | Where-Object { Under $_.Path $repo })
    $ps | Stop-Process -Force -ErrorAction SilentlyContinue
    "stopped $($ps.Count) rig instance(s) under $repo"
  }
  default { RigProcs | ForEach-Object { "rig pid $($_.Id) started $($_.StartTime) $($_.Path)" } }
}
