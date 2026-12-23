# Shared helpers for the rig scripts: the game copy, the build, the LOCK, and the waits the suites share.

# ---------- where things are

# The main checkout's rig folder: the one that holds the game copy made by setup.ps1, its approved settings and the LOCK.
function Get-SharedRig([string]$Rig) {
  $common = & git -C $Rig rev-parse --path-format=absolute --git-common-dir 2>$null
  if ($LASTEXITCODE -eq 0 -and $common) {
    $shared = Join-Path (Split-Path -Parent ($common.Trim() -replace '/', '\')) 'rig'
    if (Test-Path (Join-Path $shared 'game\Probably Stolen.exe')) { return $shared }
  }
  return $Rig
}

# The game copy made by setup.ps1 (RIG_GAME overrides it).
function Get-SourceGame([string]$Rig) {
  if ($env:RIG_GAME) { return $env:RIG_GAME }
  return Join-Path (Get-SharedRig $Rig) 'game'
}

# This checkout's own game folder, linked to the source copy, with its own Mods folder.
function Get-GameDir([string]$Rig) { return Join-Path $Rig 'copy' }

function Get-BuildDir([string]$Rig) { return Join-Path (Split-Path -Parent $Rig) 'src\bin\Release\netstandard2.1' }

# ---------- the linked game folder

function Test-Reparse([string]$Path) { return [bool]((Get-Item -LiteralPath $Path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) }

# Deletes a folder made by Sync-GameCopy without following its junctions.
function Remove-LinkedTree([string]$Path) {
  if (-not (Test-Path -LiteralPath $Path)) { return }
  foreach ($e in Get-ChildItem -LiteralPath $Path -Force) {
    if ($e.PSIsContainer) {
      if (Test-Reparse $e.FullName) { [IO.Directory]::Delete($e.FullName, $false) } else { Remove-LinkedTree $e.FullName }
    } else { [IO.File]::Delete($e.FullName) }
  }
  [IO.Directory]::Delete($Path, $false)
}

function New-HardLink([string]$Path, [string]$Target) {
  $out = cmd /c mklink /H "`"$Path`"" "`"$Target`"" 2>&1
  if ($LASTEXITCODE -ne 0) { throw "could not link $Path to $Target ($out); the rig folder must be on the same drive as $Target" }
}
function New-Junction([string]$Path, [string]$Target) {
  $out = cmd /c mklink /J "`"$Path`"" "`"$Target`"" 2>&1
  if ($LASTEXITCODE -ne 0) { throw "could not make a junction $Path -> $Target ($out)" }
}

# Links every file of a folder tree as a hard link (Mono does not load assemblies through a junction).
function New-LinkedTree([string]$Path, [string]$Target) {
  New-Item -ItemType Directory -Force $Path | Out-Null
  foreach ($e in Get-ChildItem -LiteralPath $Target -Force) {
    if ($e.PSIsContainer) { New-LinkedTree (Join-Path $Path $e.Name) $e.FullName } else { New-HardLink (Join-Path $Path $e.Name) $e.FullName }
  }
}

# Files are hard links and folders junctions, except the data folder (the game looks for Mods next to it), its Managed
# folder and Mods.
# Rebuilt when the source copy changes (setup.ps1 after a game update). The Mods folder is kept.
function Sync-GameCopy([string]$Rig) {
  $src = Get-SourceGame $Rig
  $exe = Join-Path $src 'Probably Stolen.exe'
  if (-not (Test-Path $exe)) { throw "no game copy at ${src}: run rig\setup.ps1 in the main checkout" }
  $dst = Get-GameDir $Rig
  $ggm = Get-Item (Join-Path $src 'Probably Stolen_Data\globalgamemanagers')
  $stamp = "$src|$((Get-Item $exe).LastWriteTimeUtc.Ticks)|$($ggm.Length)|$($ggm.LastWriteTimeUtc.Ticks)"
  $stampFile = Join-Path $dst 'source.txt'
  if ((Test-Path $stampFile) -and (Get-Content $stampFile -Raw).Trim() -eq $stamp) { return }
  $mods = Join-Path $Rig 'copy-mods.tmp'
  if (Test-Path (Join-Path $dst 'Mods')) { Remove-LinkedTree $mods; Move-Item (Join-Path $dst 'Mods') $mods }
  Remove-LinkedTree $dst
  New-Item -ItemType Directory -Force $dst | Out-Null
  foreach ($e in Get-ChildItem -LiteralPath $src -Force) {
    $to = Join-Path $dst $e.Name
    if (-not $e.PSIsContainer) { New-HardLink $to $e.FullName }
    elseif ($e.Name -eq 'Mods') { }
    elseif ($e.Name -eq 'Probably Stolen_Data') {
      New-Item -ItemType Directory -Force $to | Out-Null
      foreach ($d in Get-ChildItem -LiteralPath $e.FullName -Force) {
        if ($d.Name -eq 'Managed') { New-LinkedTree (Join-Path $to $d.Name) $d.FullName }
        elseif ($d.PSIsContainer) { New-Junction (Join-Path $to $d.Name) $d.FullName } else { New-HardLink (Join-Path $to $d.Name) $d.FullName }
      }
    }
    else { New-Junction $to $e.FullName }
  }
  if (Test-Path $mods) { Move-Item $mods (Join-Path $dst 'Mods') } else { New-Item -ItemType Directory -Force (Join-Path $dst 'Mods\ProbablyTogether') | Out-Null }
  Set-Content $stampFile $stamp
}

# Copies this checkout's build into its own game folder (never into the shared copy).
function Install-Build([string]$Rig) {
  $build = Get-BuildDir $Rig
  if (-not (Test-Path "$build\ProbablyTogether.dll")) { throw "no build at ${build}: dotnet build -c Release in src first" }
  $to = Join-Path (Get-GameDir $Rig) 'Mods\ProbablyTogether'
  New-Item -ItemType Directory -Force $to | Out-Null
  Copy-Item "$build\ProbablyTogether.dll", "$build\manifest.xml" $to -Force
}

function Get-InstalledHash([string]$Rig) {
  $dll = Join-Path (Get-GameDir $Rig) 'Mods\ProbablyTogether\ProbablyTogether.dll'
  if (-not (Test-Path $dll)) { return $null }
  return (Get-FileHash $dll).Hash.Substring(0, 12).ToLower()
}

# ---------- the LOCK: one rig run at a time on this PC, across every checkout

function Get-LockHolder([string]$File) {
  if (-not (Test-Path $File)) { return $null }
  $text = (Get-Content $File -Raw -ErrorAction SilentlyContinue) + ''
  $holder = @{ text = $text.Trim(); alive = $true }
  if ($text -match '(?m)^pid=(\d+)') {
    $p = Get-Process -Id ([int]$Matches[1]) -ErrorAction SilentlyContinue
    $holder.alive = [bool]$p
  }
  return $holder
}

# Waits for the LOCK and takes it. A LOCK whose pid is gone is stale and taken over; one without a pid was left by hand.
function Enter-RigLock([string]$Rig, [double]$WaitMin = 60) {
  $file = Join-Path (Get-SharedRig $Rig) 'LOCK'
  $branch = (& git -C $Rig branch --show-current 2>$null) + ''
  $me = "holder=$branch ($Rig)`r`npid=$PID`r`nstarted=$((Get-Date).ToString('yyyy-MM-dd HH:mm'))"
  $until = (Get-Date).AddMinutes($WaitMin); $said = $false
  while ($true) {
    try {
      $fs = [IO.File]::Open($file, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
      $bytes = [Text.Encoding]::UTF8.GetBytes($me); $fs.Write($bytes, 0, $bytes.Length); $fs.Close()
      return $file
    } catch [IO.IOException] { }
    $h = Get-LockHolder $file
    if ($h -and -not $h.alive) { Write-Host "rig: took over a stale LOCK ($($h.text -replace '\r?\n', '; '))"; Remove-Item $file -Force -ErrorAction SilentlyContinue; continue }
    if ((Get-Date) -gt $until) { throw "the rig is busy (LOCK: $($h.text -replace '\r?\n', '; ')); waited $WaitMin min. Delete $file if nobody uses the rig." }
    if (-not $said) { Write-Host "rig: waiting for the LOCK ($($h.text -replace '\r?\n', '; '))"; $said = $true }
    Start-Sleep -Seconds 10
  }
}

function Exit-RigLock([string]$File) {
  if ($File -and (Test-Path $File) -and ((Get-Content $File -Raw) -match "(?m)^pid=$PID\b")) { Remove-Item $File -Force }
}

# ---------- what a copy's log says

# Lines that show a copy failed for reasons outside the test: the shared settings file, a lost approval, a copy frozen
# long enough for the server to drop it (the PC overloaded).
$script:RigProblemPatterns = @('Sharing violation', '\[ModTrust\] Could not read the trust store', 'trust store does not match its signature')

function Get-RigProblem([string]$Log) {
  if (-not (Test-Path $Log)) { return 'no log (the copy never started)' }
  $hit = Select-String -Path $Log -Pattern $script:RigProblemPatterns | Select-Object -First 1
  if ($hit) { return $hit.Line.Trim() }
  $stall = Select-String -Path $Log -Pattern '\[StallWatchdog\] Main thread resumed after (\d+)' | Where-Object { [int]$_.Matches[0].Groups[1].Value -ge 10 } | Select-Object -First 1
  if ($stall) { return 'frozen ' + $stall.Matches[0].Groups[1].Value + ' s (the PC overloaded)' }
  if (-not (Select-String -Path $Log -Pattern '\[ModLoader\] === \d+ mod\(s\) registered' -Quiet)) { return 'the game never finished loading mods' }
  return $null
}

# The mod scanner's verdict: rig copies run in developer mode and load a refused build anyway; players' games do not.
function Get-ScanRefusal([string]$Log) {
  if (-not (Test-Path $Log)) { return $null }
  $hit = Select-String -Path $Log -Pattern 'loaded although the scan refused it \((.*)\)$|\] Changed: scan refused.*' | Select-Object -First 1
  if (-not $hit) { return $null }
  if ($hit.Matches[0].Groups[1].Success) { return $hit.Matches[0].Groups[1].Value }
  return $hit.Line.Trim()
}

# ---------- waits

function Wait-Until([scriptblock]$Cond, [double]$TimeoutSec = 60, [int]$PollMs = 250) {
  $until = (Get-Date).AddSeconds($TimeoutSec)
  while ((Get-Date) -lt $until) { if (& $Cond) { return $true }; Start-Sleep -Milliseconds $PollMs }
  return [bool](& $Cond)
}

function Test-LogLine([string]$Log, [string]$Pattern) {
  return (Test-Path $Log) -and [bool](Select-String -Path $Log -Pattern $Pattern -Quiet)
}

function Get-LogCount([string]$Log, [string]$Pattern) {
  if (-not (Test-Path $Log)) { return 0 }
  return @(Select-String -Path $Log -Pattern $Pattern).Count
}

# A server or host is up once it listens on its port and its shop accepts players (a player who joins earlier is
# turned away); it is out once the game refuses the mod.
function Wait-ServerUp([string]$Log, [int]$Port, [double]$TimeoutSec = 180) {
  [void](Wait-Until { ((Test-LogLine $Log "listening on TCP $Port") -and (Test-LogLine $Log '\] server: shop up in .*; accepting players')) -or (Test-LogLine $Log '\[Probably Together\] (Not loaded|Changed)') } $TimeoutSec 500)
}

# Until the server's log shows this many joins (keeps the order in which bots become player 1, 2, ...).
function Wait-Joined([string]$ServerLog, [int]$Count, [double]$TimeoutSec = 90) {
  [void](Wait-Until { (Get-LogCount $ServerLog '\] server: .* joined; ') -ge $Count } $TimeoutSec)
}

# Until the server's log shows this many players leaving.
function Wait-Left([string]$ServerLog, [int]$Count, [double]$TimeoutSec = 30) {
  [void](Wait-Until { (Get-LogCount $ServerLog '\] server: .* left: ') -ge $Count } $TimeoutSec)
}

# Until every log has a line matching the pattern.
function Wait-AllLogs([string[]]$Logs, [string]$Pattern, [double]$TimeoutSec, [int]$PollMs = 1000) {
  return Wait-Until { @($Logs | Where-Object { -not (Test-LogLine $_ $Pattern) }).Count -eq 0 } $TimeoutSec $PollMs
}

# ---------- suite helpers

# Stops the copies and prints the refusal when the game did not load the mod; returns $true then.
function Test-ModRefused([string]$Rig, [string]$Log, [string]$Title) {
  $refused = Select-String -Path $Log -Pattern '\[Probably Together\] (Not loaded|Changed)' -ErrorAction SilentlyContinue
  if (-not $refused) { return $false }
  & "$Rig\rig.ps1" stop | Out-Null
  "== ${Title}: THE GAME DID NOT LOAD THE MOD"
  $refused | ForEach-Object { '  ' + $_.Line }
  return $true
}

# Each copy's verdict, its passes and fails, the first failing steps and lines matching -Extra.
function Write-BotReport([string[]]$Logs, [int]$FailLines = 6, [string]$Extra = '', [int]$ExtraLines = 8, [int]$Width = 330) {
  foreach ($l in $Logs) {
    $n = [IO.Path]::GetFileNameWithoutExtension($l)
    if (-not (Test-Path $l)) { "  ${n}: no log"; continue }
    $verdict = Select-String -Path $l -Pattern '\[bot\] (PASS|FAIL) \S+ done ' | Select-Object -Last 1
    $pass = (Select-String -Path $l -Pattern '\[bot\] PASS ' | Measure-Object).Count; $fail = (Select-String -Path $l -Pattern '\[bot\] FAIL ' | Measure-Object).Count
    "  ${n}: pass $pass fail $fail :: " + $(if ($verdict) { $verdict.Line.Substring(0, [Math]::Min(170, $verdict.Line.Length)) } else { 'no verdict line' })
    Select-String -Path $l -Pattern '\[bot\] FAIL ' | Select-Object -First $FailLines | ForEach-Object { "      " + $_.Line.Substring(0, [Math]::Min($Width, $_.Line.Length)) }
    if ($Extra) { Select-String -Path $l -Pattern $Extra | Select-Object -First $ExtraLines | ForEach-Object { "      " + $_.Line.Substring(0, [Math]::Min(260, $_.Line.Length)) } }
    $ex = (Select-String -Path $l -Pattern 'Exception|threw' | Measure-Object).Count; if ($ex -gt 0) { "      exceptions/threw lines: $ex" }
  }
}
