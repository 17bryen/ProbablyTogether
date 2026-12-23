# Test rig: runs copies of the game headless, muted, each from its own slot folder (linked to the copy setup.ps1 made,
# with this checkout's build) with its own settings folder, port and data folder. Never touches the installed game.
#   rig.ps1 start <name> <game args...>   -> starts one headless instance, log at rig\logs\<name>.log
#   rig.ps1 startwin <name> <game args...> -> the same with a window
#   rig.ps1 stop                          -> stops this checkout's instances (only RIG_GROUP's when set)
#   rig.ps1 stopall                       -> stops the instances of every checkout of the repo
#   rig.ps1 list
param([Parameter(Position=0)][string]$Cmd = "list", [Parameter(Position=1)][string]$Name = "", [Parameter(Position=2, ValueFromRemainingArguments=$true)][string[]]$Rest)
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path
. "$rig\lib.ps1"
function Under([string]$path, [string]$dir) { return $path -and $path.StartsWith($dir.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) }
function RigProcs { Get-Process -Name 'Probably*' -ErrorAction SilentlyContinue | Where-Object { Under $_.Path $rig } }
# RIG_GROUP (set by check.ps1 for each test): stop then stops only that group's copies.
$group = if ($env:RIG_GROUP) { $env:RIG_GROUP } else { '_' }
$runDir = Join-Path $rig "run\$group"
function GroupProcs { if (-not (Test-Path $runDir)) { return @() }; @(Get-ChildItem $runDir -Filter *.pid | ForEach-Object { $id = [int](Get-Content $_.FullName -TotalCount 1); Get-Process -Id $id -ErrorAction SilentlyContinue | Where-Object { Under $_.Path $rig } }) }
# Every copy starts with no sound: the volumes written as zero in its settings file.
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
$approved = Join-Path (Get-SharedRig $rig) 'approved-settings.es3'

# Quotes one argument for a command line.
function Quote([string]$s) { if ($s -notmatch '[\s"]') { return $s }; return '"' + ($s -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"' }

# Each copy runs from its own slot (RIG_SLOT picks one: the scanner test uses 'scanner'), so it has its own game folder
# and settings folder with your approval in it: no two copies share a settings file.
function Start-Copy([string[]]$GameArgs, [switch]$Window) {
  $log = Join-Path $rig "logs\$Name.log"; if (Test-Path $log) { Remove-Item $log -Force }
  $a = @('-logFile', $log)
  if (-not $Window) { $a = @('-batchmode', '-nographics') + $a }
  $a += $GameArgs
  $ts = if ($env:RIG_TIMESCALE) { $env:RIG_TIMESCALE } else { '10' }
  if (-not $Window -and $ts -ne '1' -and -not ($GameArgs -match '^--br-timescale=')) { $a += "--br-timescale=$ts" }
  Note "log $log"
  $slot = if ($env:RIG_SLOT) { $env:RIG_SLOT } else { Enter-CopySlot $rig }
  if (-not (Test-Path (Join-Path (Get-GameDir $rig) 'Probably Stolen.exe'))) { Sync-GameCopy $rig }
  $dir = Sync-SlotCopy $rig $slot
  $exe = Join-Path $dir 'Probably Stolen.exe'
  $settings = Get-SlotSettings $slot
  $hasApproval = $false; try { $hasApproval = (Test-Path $settings) -and ([IO.File]::ReadAllText($settings)).Contains('modTrustStore') } catch { }
  if (-not $hasApproval -and $slot -ne 'scanner') { Update-Approvals $rig @('--company', (Get-SlotCompany $slot)) | ForEach-Object { Note "info $Name $_" } }
  try { Set-Silent $settings } catch { }
  # A copy with its own data folder reads the options file there: give it the rig's silent copy.
  foreach ($r in $GameArgs) { if ("$r" -match '^--br-data=(.+)$') { $dd = $Matches[1].Trim('"'); New-Item -ItemType Directory -Force $dd | Out-Null; $own = Join-Path $dd 'SaveFile.es3'; if (-not (Test-Path $own) -and (Test-Path $approved)) { Copy-Item $approved $own -Force }; try { Set-Silent $own } catch { } } }
  if ($Window) { $p = Start-Process -FilePath $exe -WorkingDirectory $dir -ArgumentList ($a | ForEach-Object { Quote $_ }) -PassThru }
  else {
    # No shell and no window: the copy never takes the focus from the window in front.
    $si = New-Object System.Diagnostics.ProcessStartInfo $exe
    $si.Arguments = ($a | ForEach-Object { Quote $_ }) -join ' '
    $si.WorkingDirectory = $dir; $si.UseShellExecute = $false; $si.CreateNoWindow = $true
    $si.WindowStyle = [System.Diagnostics.ProcessWindowStyle]::Hidden
    $p = [System.Diagnostics.Process]::Start($si)
  }
  Set-CopySlotOwner $rig $slot $p.Id
  New-Item -ItemType Directory -Force $runDir | Out-Null; Set-Content (Join-Path $runDir "$Name.pid") $p.Id
  Note "info $Name slot $slot"
  $mute = Join-Path $rig 'set-process-mute.ps1'
  if (Test-Path $mute) { Start-Job -ScriptBlock { param($m, $id) & $m -ProcessId $id -Mute 1 -WaitSeconds 40 } -ArgumentList $mute, $p.Id | Out-Null }
  "rig '$Name' pid $($p.Id) slot $slot$(if ($Window) { ' (windowed)' })"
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
