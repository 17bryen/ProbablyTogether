# Once, as administrator: a Windows Firewall rule for each rig slot's game, so Windows never asks about one.
# The game's Steam code opens network ports in every copy, and Windows asks once for each new game folder. The rules
# block other PCs on public networks, as Windows does when its question is dismissed (blocking every network makes the
# game's Steam code stall for up to a minute); the copies only talk to each other on this PC.
#   rig\firewall.ps1            -> adds the rules (slots 1 to 32 and the scanner's)
#   rig\firewall.ps1 -Remove    -> takes them out again
#   rig\firewall.ps1 -Stale     -> also takes out rules for rig game folders under the repo that no longer exist
param([switch]$Remove, [switch]$Stale, [int]$Slots = 32)
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path
. "$rig\lib.ps1"
if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
  "Run this from a PowerShell opened as administrator."; exit 1
}
$group = 'Probably Together rig'
if ($Remove) {
  Get-NetFirewallRule -Group $group -ErrorAction SilentlyContinue | Remove-NetFirewallRule
  "removed the rig's rules"; exit 0
}
$names = @(1..$Slots | ForEach-Object { "$_" }) + 'scanner'
foreach ($n in $names) {
  $exe = Join-Path (Get-SlotDir $rig $n) 'Probably Stolen.exe'
  $name = "Probably Together rig slot $n"
  if (Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue) { continue }
  New-NetFirewallRule -DisplayName $name -Group $group -Direction Inbound -Action Block -Program $exe -Profile Public | Out-Null
}
"rules for $($names.Count) slot(s) in $(Join-Path (Get-SharedRig $rig) 'slots')"
if ($Stale) {
  $repo = Split-Path -Parent (Get-SharedRig $rig)
  Get-NetFirewallApplicationFilter | Where-Object { $_.Program -like "$repo\*" -and -not (Test-Path $_.Program) } | ForEach-Object {
    $r = $_ | Get-NetFirewallRule
    "removed $($r.DisplayName): $($_.Program)"
    $r | Remove-NetFirewallRule
  }
}
