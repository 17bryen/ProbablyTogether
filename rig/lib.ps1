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
# folder and Mods. With -Company the folder gets its own globalgamemanagers naming that company, so the game keeps its
# settings in its own folder (AppData\LocalLow\<company>). Rebuilt when the source copy changes (setup.ps1 after a game
# update). The Mods folder is kept.
function Sync-LinkedGame([string]$Rig, [string]$Dst, [string]$Company = '') {
  $src = Get-SourceGame $Rig
  $exe = Join-Path $src 'Probably Stolen.exe'
  if (-not (Test-Path $exe)) { throw "no game copy at ${src}: run rig\setup.ps1 in the main checkout" }
  $ggm = Get-Item (Join-Path $src 'Probably Stolen_Data\globalgamemanagers')
  $stamp = "$src|$((Get-Item $exe).LastWriteTimeUtc.Ticks)|$($ggm.Length)|$($ggm.LastWriteTimeUtc.Ticks)|$Company"
  $stampFile = Join-Path $Dst 'source.txt'
  if ((Test-Path $stampFile) -and (Get-Content $stampFile -Raw).Trim() -eq $stamp) { return }
  $mods = "$Dst-mods.tmp"
  if (Test-Path (Join-Path $Dst 'Mods')) { Remove-LinkedTree $mods; Move-Item (Join-Path $Dst 'Mods') $mods }
  Remove-LinkedTree $Dst
  New-Item -ItemType Directory -Force $Dst | Out-Null
  foreach ($e in Get-ChildItem -LiteralPath $src -Force) {
    $to = Join-Path $Dst $e.Name
    if (-not $e.PSIsContainer) { New-HardLink $to $e.FullName }
    elseif ($e.Name -eq 'Mods') { }
    elseif ($e.Name -eq 'Probably Stolen_Data') {
      New-Item -ItemType Directory -Force $to | Out-Null
      foreach ($d in Get-ChildItem -LiteralPath $e.FullName -Force) {
        if ($d.Name -eq 'Managed') { New-LinkedTree (Join-Path $to $d.Name) $d.FullName }
        elseif ($d.PSIsContainer) { New-Junction (Join-Path $to $d.Name) $d.FullName }
        elseif ($Company -and $d.Name -eq 'globalgamemanagers') { Copy-Item $d.FullName (Join-Path $to $d.Name); Set-GameCompany (Join-Path $to $d.Name) $Company }
        else { New-HardLink (Join-Path $to $d.Name) $d.FullName }
      }
    }
    else { New-Junction $to $e.FullName }
  }
  if (Test-Path $mods) { Move-Item $mods (Join-Path $Dst 'Mods') } else { New-Item -ItemType Directory -Force (Join-Path $Dst 'Mods\ProbablyTogether') | Out-Null }
  Set-Content $stampFile $stamp
}

function Sync-GameCopy([string]$Rig) { Sync-LinkedGame $Rig (Get-GameDir $Rig) }

# The company name in globalgamemanagers, which names the settings folder: replaced by one of the same length.
function Set-GameCompany([string]$File, [string]$Company) {
  $b = [IO.File]::ReadAllBytes($File)
  $new = [Text.Encoding]::ASCII.GetBytes($Company)
  foreach ($old in 'Questing Goose RigLab', 'Questing Goose Studio') {
    $o = [Text.Encoding]::ASCII.GetBytes($old)
    if ($o.Length -ne $new.Length) { throw "company name '$Company' must have $($o.Length) characters" }
    for ($i = 4; $i -le $b.Length - $o.Length; $i++) {
      if ([BitConverter]::ToInt32($b, $i - 4) -ne $o.Length) { continue }
      $match = $true
      for ($j = 0; $j -lt $o.Length; $j++) { if ($b[$i + $j] -ne $o[$j]) { $match = $false; break } }
      if ($match) { [Array]::Copy($new, 0, $b, $i, $new.Length); [IO.File]::WriteAllBytes($File, $b); return }
    }
  }
  throw "the company name was not found in $File"
}

# ---------- copy slots: every running copy has its own game folder and settings folder

# Slot n's settings folder is AppData\LocalLow\Questing Goose Rig<nnn>; the scanner test's is Questing Goose RigScn.
function Get-SlotCompany([string]$Slot) { if ($Slot -eq 'scanner') { return 'Questing Goose RigScn' }; return 'Questing Goose Rig{0:D3}' -f [int]$Slot }
function Get-SlotSettings([string]$Slot) { return Join-Path $env:USERPROFILE ('AppData\LocalLow\' + (Get-SlotCompany $Slot) + '\Probably Stolen\SaveFile.es3') }
# In the main checkout, shared by every checkout: the same few game folders always, so Windows asks about the firewall
# at most once for each.
function Get-SlotDir([string]$Rig, [string]$Slot) { return Join-Path (Get-SharedRig $Rig) "slots\$Slot" }

# Takes the first free slot, across every checkout: a slot is free when the process its file names is gone.
function Enter-CopySlot([string]$Rig, [int]$Max = 32) {
  $dir = Join-Path (Get-SharedRig $Rig) 'slot-claims'
  New-Item -ItemType Directory -Force $dir | Out-Null
  # One claimer at a time on this PC: checking a slot, clearing a stale claim and writing ours is one step.
  $gate = New-Object System.Threading.Mutex($false, 'Local\ProbablyTogetherRigSlots')
  try { [void]$gate.WaitOne() } catch [System.Threading.AbandonedMutexException] { }
  try {
    for ($n = 1; $n -le $Max; $n++) {
      $f = Join-Path $dir ('{0:D3}.pid' -f $n)
      if (Test-Path $f) {
        $id = 0; [void][int]::TryParse(((Get-Content $f -TotalCount 1 -ErrorAction SilentlyContinue) + '').Trim(), [ref]$id)
        if ($id -and (Get-Process -Id $id -ErrorAction SilentlyContinue)) { continue }
      }
      [IO.File]::WriteAllText($f, "$PID")
      return "$n"
    }
  } finally { $gate.ReleaseMutex(); $gate.Dispose() }
  throw "all $Max copy slots are taken"
}

function Set-CopySlotOwner([string]$Rig, [string]$Slot, [int]$ProcessId) {
  if ($Slot -eq 'scanner') { return }
  $gate = New-Object System.Threading.Mutex($false, 'Local\ProbablyTogetherRigSlots')
  try { [void]$gate.WaitOne() } catch [System.Threading.AbandonedMutexException] { }
  try { [IO.File]::WriteAllText((Join-Path (Get-SharedRig $Rig) ('slot-claims\{0:D3}.pid' -f [int]$Slot)), "$ProcessId") }
  finally { $gate.ReleaseMutex(); $gate.Dispose() }
}

# The slot's game folder, linked to the source copy, with this checkout's build in its Mods folder.
function Sync-SlotCopy([string]$Rig, [string]$Slot) {
  $dst = Get-SlotDir $Rig $Slot
  Sync-LinkedGame $Rig $dst (Get-SlotCompany $Slot)
  $from = Join-Path (Get-GameDir $Rig) 'Mods'
  $out = robocopy $from (Join-Path $dst 'Mods') /MIR /NJH /NJS /NP /NFL /NDL /R:2 /W:1
  if ($LASTEXITCODE -ge 8) { throw "could not copy the build into ${dst}: $out" }
  return $dst
}

# Copies this checkout's build into its own game folder (never into the shared copy).
function Install-Build([string]$Rig) {
  $build = Get-BuildDir $Rig
  if (-not (Test-Path "$build\ProbablyTogether.dll")) { throw "no build at ${build}: dotnet build -c Release in src first" }
  $to = Join-Path (Get-GameDir $Rig) 'Mods\ProbablyTogether'
  New-Item -ItemType Directory -Force $to | Out-Null
  Copy-Item "$build\ProbablyTogether.dll", "$build\manifest.xml" $to -Force
  Update-Approvals $Rig @('--slots', '16')
}

# Writes your approval of the mod into every rig settings folder that lacks it (approval.py).
function Update-Approvals([string]$Rig, [string[]]$More = @()) {
  $py = Get-Command python -ErrorAction SilentlyContinue
  if (-not $py) { "approval: python not found; rig copies keep the approvals they have"; return }
  & $py.Source -I (Join-Path $Rig 'approval.py') @More
}

function Get-InstalledHash([string]$Rig) {
  $dll = Join-Path (Get-GameDir $Rig) 'Mods\ProbablyTogether\ProbablyTogether.dll'
  if (-not (Test-Path $dll)) { return $null }
  return (Get-FileHash $dll).Hash.Substring(0, 12).ToLower()
}

# ---------- starting a copy where it cannot take the focus

# Unity's batch mode still makes a hidden window, and the game sometimes activates it. A copy started on its own desktop
# (not the one on screen) can never take the focus from the window in front.
if (-not ('RigDesktop' -as [type])) {
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class RigDesktop {
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  struct STARTUPINFO { public int cb; public string lpReserved; public string lpDesktop; public string lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags; public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
  [StructLayout(LayoutKind.Sequential)]
  struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr sa);
  [DllImport("user32.dll", SetLastError = true)] static extern bool CloseDesktop(IntPtr h);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumDesktopWindows(IntPtr desk, EnumProc f, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcess(string app, System.Text.StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  const uint DESKTOP_ALL = 0x01FF | 0x000F0000;
  public static int Start(string desktop, string exe, string args, string dir, int waitMs) {
    IntPtr d = CreateDesktop(desktop, IntPtr.Zero, IntPtr.Zero, 0, DESKTOP_ALL, IntPtr.Zero);
    if (d == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "CreateDesktop " + desktop);
    try {
      var si = new STARTUPINFO(); si.cb = Marshal.SizeOf(typeof(STARTUPINFO)); si.lpDesktop = desktop;
      si.dwFlags = 1; si.wShowWindow = 0;
      PROCESS_INFORMATION pi;
      var cmd = new System.Text.StringBuilder("\"" + exe + "\" " + args);
      if (!CreateProcess(exe, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, dir, ref si, out pi))
        throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "CreateProcess " + exe);
      CloseHandle(pi.hThread);
      // The desktop lives while a handle to it is open: keep ours until the copy has a window there.
      var until = DateTime.UtcNow.AddMilliseconds(waitMs);
      while (DateTime.UtcNow < until) {
        bool found = false; uint id = (uint)pi.dwProcessId;
        EnumDesktopWindows(d, (h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == id) { found = true; return false; } return true; }, IntPtr.Zero);
        if (found) break;
        if (WaitForSingleObject(pi.hProcess, 0) == 0) break;
        System.Threading.Thread.Sleep(200);
      }
      CloseHandle(pi.hProcess);
      return pi.dwProcessId;
    } finally { CloseDesktop(d); }
  }
  [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
}
"@
}

# Starts the game off screen and returns its process.
function Start-OffScreen([string]$Exe, [string[]]$GameArgs, [string]$Dir) {
  $line = ($GameArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
  $id = [RigDesktop]::Start('ProbablyTogetherRig', $Exe, $line, $Dir, 30000)
  return Get-Process -Id $id
}

function Quote-Arg([string]$s) { if ($s -notmatch '[\s"]') { return $s }; return '"' + ($s -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"' }

# ---------- who holds a file open (Windows Restart Manager)

if (-not ('RigFileUsers' -as [type])) {
Add-Type @"
using System; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class RigFileUsers {
  [StructLayout(LayoutKind.Sequential)] struct RM_UNIQUE_PROCESS { public int dwProcessId; public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime; }
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct RM_PROCESS_INFO {
    public RM_UNIQUE_PROCESS Process;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strAppName;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string strServiceShortName;
    public int ApplicationType; public uint AppStatus; public uint TSSessionId; [MarshalAs(UnmanagedType.Bool)] public bool bRestartable; }
  [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmStartSession(out uint h, int f, string key);
  [DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint h);
  [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmRegisterResources(uint h, uint nFiles, string[] files, uint nApps, IntPtr apps, uint nSvc, string[] svc);
  [DllImport("rstrtmgr.dll")] static extern int RmGetList(uint h, out uint needed, ref uint count, [In, Out] RM_PROCESS_INFO[] info, ref uint reasons);
  public static string[] Of(string path) {
    var r = new List<string>(); uint h; if (RmStartSession(out h, 0, Guid.NewGuid().ToString()) != 0) return r.ToArray();
    try {
      if (RmRegisterResources(h, 1, new[] { path }, 0, IntPtr.Zero, 0, null) != 0) return r.ToArray();
      uint needed = 0, count = 0, reasons = 0;
      int res = RmGetList(h, out needed, ref count, null, ref reasons);
      if (res == 234 && needed > 0) { var info = new RM_PROCESS_INFO[needed]; count = needed; if (RmGetList(h, out needed, ref count, info, ref reasons) == 0) for (int i = 0; i < count; i++) r.Add(info[i].Process.dwProcessId + " " + info[i].strAppName); }
    } finally { RmEndSession(h); }
    return r.ToArray();
  }
}
"@
}

# Waits until no process holds the file open (the game cannot read a settings file another process has open), up to
# TimeoutSec; returns who held it, or nothing.
function Wait-FileFree([string]$File, [double]$TimeoutSec = 60) {
  if (-not (Test-Path $File)) { return @() }
  $seen = @(); $until = (Get-Date).AddSeconds($TimeoutSec)
  while ($true) {
    $users = @([RigFileUsers]::Of($File))
    if ($users.Count -eq 0) { return $seen }
    $seen = @($seen + $users | Select-Object -Unique)
    if ((Get-Date) -gt $until) { throw "$File is still open in: $($users -join ', ')" }
    Start-Sleep -Milliseconds 250
  }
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

# Lines that show a copy failed for reasons outside the test: a sharing violation, a lost approval, a copy frozen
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
# turned away), or, for a Rival Shops host, once its run is open; it is out once the game refuses the mod.
function Wait-ServerUp([string]$Log, [int]$Port, [double]$TimeoutSec = 180) {
  [void](Wait-Until { ((Test-LogLine $Log "listening (on TCP $Port|through Steam)") -and (Test-LogLine $Log '\] server: shop up in .*; accepting players|\] versus: run \S+ .* (is open|continues) on port')) -or (Test-LogLine $Log '\[Probably Together\] (Not loaded|Changed)') } $TimeoutSec 500)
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
