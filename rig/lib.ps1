# Shared waits for the suite scripts: each polls for the signal it needs instead of sleeping a fixed time.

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

# A server or host is up once it listens on its port; it is out once the game refuses the mod.
function Wait-ServerUp([string]$Log, [int]$Port, [double]$TimeoutSec = 90) {
  [void](Wait-Until { (Test-LogLine $Log "listening on TCP $Port") -or (Test-LogLine $Log '\[Probably Together\] (Not loaded|Changed)') } $TimeoutSec)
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
