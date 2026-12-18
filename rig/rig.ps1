# Test rig: runs the copy of the game under rig\game headless (no window), muted, on its own port and folders.
# Never touches the installed game, its Mods folder or the hosted shops.
#   rig.ps1 start <name> <game args...>   -> starts one headless instance, log at rig\logs\<name>.log
#   rig.ps1 stop                          -> stops every rig instance
#   rig.ps1 list
param([Parameter(Position=0)][string]$Cmd = "list", [Parameter(Position=1)][string]$Name = "", [Parameter(Position=2, ValueFromRemainingArguments=$true)][string[]]$Rest)
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $rig "game\Probably Stolen.exe"
function RigProcs { Get-Process | Where-Object { $_.ProcessName -like 'Probably*' -and $_.Path -and $_.Path.StartsWith($rig, [StringComparison]::OrdinalIgnoreCase) } }
# A copy made before setup.ps1 gave it its own settings shares the installed game's display settings and options
# file, and a headless copy rewrites both: they are put aside before the first copy starts and put back after.
$prefKey = 'HKCU:\Software\Questing Goose Studio\Probably Stolen'
$ownSettingsDir = Join-Path $env:USERPROFILE 'AppData\LocalLow\Questing Goose RigLab\Probably Stolen'
# RIG_GROUP (set by check.ps1 for each test it runs at the same time as others): stop then stops only that group's copies.
$runDir = Join-Path $rig ('run\' + $(if ($env:RIG_GROUP) { $env:RIG_GROUP } else { '_' }))
function GroupProcs { if (-not (Test-Path $runDir)) { return @() }; @(Get-ChildItem $runDir -Filter *.pid | ForEach-Object { $id = [int](Get-Content $_.FullName -TotalCount 1); Get-Process -Id $id -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($rig, [StringComparison]::OrdinalIgnoreCase) } }) }
# Every copy shares one settings file: no sound, and the volumes written as zero.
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
$prefSnap = Join-Path $rig 'user-display.json'
$optFile = Join-Path $env:USERPROFILE 'AppData\LocalLow\Questing Goose Studio\Probably Stolen\SaveFile.es3'
$optSnap = Join-Path $rig 'user-SaveFile.es3'
function OwnGameRunning { [bool](Get-Process | Where-Object { $_.ProcessName -like 'Probably*' -and $_.Path -and -not $_.Path.StartsWith($rig, [StringComparison]::OrdinalIgnoreCase) }) }
function SavePrefs {
  if (Test-Path $ownSettingsDir) { return }
  if ((Test-Path $prefSnap) -or @(RigProcs).Count -gt 0 -or -not (Test-Path $prefKey)) { return }
  $vals = @{}
  (Get-ItemProperty $prefKey).PSObject.Properties | Where-Object { $_.Name -like 'Screenmanager*' -or $_.Name -like 'UnitySelectMonitor*' } | ForEach-Object { $vals[$_.Name] = [int]$_.Value }
  $vals | ConvertTo-Json | Set-Content $prefSnap -Encoding utf8
  if (Test-Path $optFile) { Copy-Item $optFile $optSnap -Force }
}
function RestorePrefs([switch]$Final) {
  if (Test-Path $ownSettingsDir) { return }
  if (Test-Path $prefSnap) {
    $vals = Get-Content $prefSnap -Raw | ConvertFrom-Json
    foreach ($v in $vals.PSObject.Properties) { Set-ItemProperty $prefKey -Name $v.Name -Value ([int]$v.Value) -Type DWord }
  }
  if ($Final) {
    # The options file: only while the player's own game is closed (an open game writes its own).
    if ((Test-Path $optSnap) -and -not (OwnGameRunning) -and (Test-Path $optFile) -and ((Get-FileHash $optSnap).Hash -ne (Get-FileHash $optFile).Hash)) { Copy-Item $optSnap $optFile -Force }
    Remove-Item $prefSnap, $optSnap -Force -ErrorAction SilentlyContinue
  }
}
switch ($Cmd) {
  "start" {
    SavePrefs
    $log = Join-Path $rig "logs\$Name.log"; if (Test-Path $log) { Remove-Item $log -Force }
    $a = @('-batchmode', '-nographics', '-logFile', "`"$log`"") + $Rest
    $ts = if ($env:RIG_TIMESCALE) { $env:RIG_TIMESCALE } else { '10' }
    if ($ts -ne '1' -and -not ($Rest -match '^--br-timescale=')) { $a += "--br-timescale=$ts" }
    # One copy at a time from here until it has read its settings, across every test running at once.
    $lock = New-Object System.Threading.Mutex($false, 'Local\ProbablyTogetherRigStart')
    try { [void]$lock.WaitOne(120000) } catch [System.Threading.AbandonedMutexException] { }
    try {
    $settings = Join-Path $env:USERPROFILE 'AppData\LocalLow\Questing Goose RigLab\Probably Stolen\SaveFile.es3'
    $approved = Join-Path $rig 'approved-settings.es3'
    $hasApproval = $false; try { $hasApproval = (Test-Path $settings) -and ([IO.File]::ReadAllText($settings)).Contains('modTrustStore') } catch { $hasApproval = $true }
    if ($hasApproval) { Copy-Item $settings $approved -Force -ErrorAction SilentlyContinue }
    elseif (Test-Path $approved) { Copy-Item $approved $settings -Force; "rig: the settings file had lost the mod approval; put back the approved copy" }
    try { Set-Silent $settings } catch { }
    # A copy with its own data folder reads the options file there: give it the rig's silent copy.
    foreach ($r in $Rest) { if ("$r" -match '^--br-data=(.+)$') { $dd = $Matches[1].Trim('"'); New-Item -ItemType Directory -Force $dd | Out-Null; $own = Join-Path $dd 'SaveFile.es3'; if (-not (Test-Path $own) -and (Test-Path $approved)) { Copy-Item $approved $own -Force }; try { Set-Silent $own } catch { } } }
    $p = Start-Process -FilePath $exe -WorkingDirectory (Join-Path $rig "game") -ArgumentList $a -PassThru -WindowStyle Hidden
    New-Item -ItemType Directory -Force $runDir | Out-Null; Set-Content (Join-Path $runDir "$Name.pid") $p.Id
    $readUntil = (Get-Date).AddSeconds(45); while ((Get-Date) -lt $readUntil -and -not $p.HasExited -and -not ((Test-Path $log) -and (Select-String -Path $log -Pattern '\[ModLoader\] === \d+ mod\(s\) registered' -Quiet))) { Start-Sleep -Milliseconds 200 }
    } finally { $lock.ReleaseMutex(); $lock.Dispose() }
    $mute = (Join-Path $rig 'set-process-mute.ps1')
    if (Test-Path $mute) { Start-Job -ScriptBlock { param($m,$id) & $m -ProcessId $id -Mute 1 -WaitSeconds 40 } -ArgumentList $mute,$p.Id | Out-Null }
    if (-not (Test-Path $ownSettingsDir)) { Start-Job -ScriptBlock { param($key, $snap) foreach ($wait in 6, 10, 20) { Start-Sleep -Seconds $wait; if (Test-Path $snap) { $vals = Get-Content $snap -Raw | ConvertFrom-Json; foreach ($v in $vals.PSObject.Properties) { Set-ItemProperty $key -Name $v.Name -Value ([int]$v.Value) -Type DWord } } } } -ArgumentList $prefKey, $prefSnap | Out-Null }
    "rig '$Name' pid $($p.Id)"
  }
  "startwin" {
    # A WINDOWED instance (for looking at screens; asked for by the player). Not muted any differently, same prefs care.
    SavePrefs
    $log = Join-Path $rig "logs\$Name.log"; if (Test-Path $log) { Remove-Item $log -Force }
    $a = @('-logFile', "`"$log`"") + $Rest
    $p = Start-Process -FilePath $exe -WorkingDirectory (Join-Path $rig "game") -ArgumentList $a -PassThru
    $mute = (Join-Path $rig 'set-process-mute.ps1')
    if (Test-Path $mute) { Start-Job -ScriptBlock { param($m,$id) & $m -ProcessId $id -Mute 1 -WaitSeconds 40 } -ArgumentList $mute,$p.Id | Out-Null }
    "rig '$Name' pid $($p.Id) (windowed)"
  }
  "stop" { $ps = if ($env:RIG_GROUP) { GroupProcs } else { RigProcs }; if (Test-Path $runDir) { Remove-Item $runDir -Recurse -Force -ErrorAction SilentlyContinue }; $ps | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep -Milliseconds 300; RestorePrefs -Final; "stopped $(@($ps).Count) rig instance(s)" }
  default { RigProcs | ForEach-Object { "rig pid $($_.Id) started $($_.StartTime)" } }
}
