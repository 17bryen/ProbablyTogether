# Makes the rig's own copy of the game in rig\game from your Steam install.
#   setup.ps1 [-Game "<folder of the installed game>"]
# Run it again after every game update. The copy keeps its settings and mod approvals in its own folder
# (AppData\LocalLow\Questing Goose RigLab), apart from your own game's.
param([string]$Game = "")
$ErrorActionPreference = 'Stop'
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path
$appId = 4348910

function Find-Game {
  $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
  if (-not $steam) { return $null }
  $libs = @($steam)
  $vdf = Join-Path $steam 'steamapps\libraryfolders.vdf'
  if (Test-Path $vdf) { $libs += Select-String -Path $vdf -Pattern '"path"\s+"([^"]+)"' | ForEach-Object { $_.Matches[0].Groups[1].Value -replace '\\\\', '\' } }
  foreach ($lib in ($libs | Select-Object -Unique)) {
    $acf = Join-Path $lib "steamapps\appmanifest_$appId.acf"
    if (Test-Path $acf) {
      $dir = (Select-String -Path $acf -Pattern '"installdir"\s+"([^"]+)"').Matches[0].Groups[1].Value
      $path = Join-Path $lib "steamapps\common\$dir"
      if (Test-Path (Join-Path $path 'Probably Stolen.exe')) { return $path }
    }
  }
  return $null
}

if (-not $Game) { $Game = Find-Game }
if (-not $Game -or -not (Test-Path (Join-Path $Game 'Probably Stolen.exe'))) { throw "the installed game was not found; pass -Game <folder>" }
if (Get-Process | Where-Object { $_.ProcessName -like 'Probably*' -and $_.Path -and $_.Path.StartsWith($rig, [StringComparison]::OrdinalIgnoreCase) }) { throw "a rig copy is running: rig.ps1 stop first" }

$dst = Join-Path $rig 'game'
New-Item -ItemType Directory -Force $dst | Out-Null
"copying the game from $Game"
robocopy $Game $dst 'Probably Stolen.exe' 'UnityPlayer.dll' 'UnityCrashHandler64.exe' /NFL /NDL /NJH /NJS /NP | Out-Null
foreach ($d in 'MonoBleedingEdge', 'Probably Stolen_Data') { robocopy (Join-Path $Game $d) (Join-Path $dst $d) /MIR /NFL /NDL /NJH /NJS /NP /MT:4 | Out-Null }
if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE)" }

# The real app id: any other trips the game's Steam check. It also keeps Steam from restarting the copy as the installed game.
Set-Content (Join-Path $dst 'steam_appid.txt') "$appId" -Encoding ascii
New-Item -ItemType Directory -Force (Join-Path $dst 'Mods\ProbablyTogether') | Out-Null

# Its own settings folder and registry key: the company name is replaced by one of the same length.
$ggm = Join-Path $dst 'Probably Stolen_Data\globalgamemanagers'
$b = [IO.File]::ReadAllBytes($ggm)
$old = [Text.Encoding]::ASCII.GetBytes('Questing Goose Studio'); $new = [Text.Encoding]::ASCII.GetBytes('Questing Goose RigLab')
$at = -1
for ($i = 4; $i -le $b.Length - $old.Length; $i++) {
  if ([BitConverter]::ToInt32($b, $i - 4) -ne $old.Length) { continue }
  $match = $true
  for ($j = 0; $j -lt $old.Length; $j++) { if ($b[$i + $j] -ne $old[$j]) { $match = $false; break } }
  if ($match) { $at = $i; break }
}
if ($at -ge 0) { [Array]::Copy($new, 0, $b, $at, $new.Length); [IO.File]::WriteAllBytes($ggm, $b); "the copy keeps its settings apart (Questing Goose RigLab)" }
elseif ([Text.Encoding]::ASCII.GetString($b).Contains('Questing Goose RigLab')) { "the copy already keeps its settings apart" }
else { throw "the company name was not found in $ggm; this game build is laid out differently" }

""
"Done. Next:"
"  1. dotnet build -c Release (in src), then copy bin\Release\netstandard2.1\ProbablyTogether.dll and manifest.xml into rig\game\Mods\ProbablyTogether."
"  2. Once, only if Probably Together is not approved in your own game: start rig\game\Probably Stolen.exe from the rig\game folder with Steam running, approve it in the Mods menu, turn on its developer mode, quit."
"  3. check.ps1 -List, then check.ps1 -Only <name> -InstallBuild or -All -InstallBuild (each checkout installs into its own rig\copy)."
