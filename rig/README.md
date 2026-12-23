# Test rig

Headless copies of the game, each running the mod with a test bot, on one PC. A test starts a server or host and one
or more players, waits for every bot's verdict and prints PASS or FAIL per bot. The bots are in
`src/ProbablyTogether.Bots.Scripts`; the player build (`dotnet build -c Ship`) leaves them out.

## Setup

Windows, Steam running, the game installed, .NET SDK 9.

1. `rig\setup.ps1` copies the installed game into `rig\game` (again after every game update). The copy keeps its
   settings and mod approvals apart from your own game's.
2. `dotnet build -c Release` in `src`.
3. Once, if Probably Together is approved in your own game: `python -I rig\approval.py` (or any
   `check.ps1 -InstallBuild`) writes that approval into the settings folder of every rig copy, sealed for that folder.
   It only reads your own game's settings, never writes them, and only carries this mod's approval. Developer mode
   stays off and each copy runs the game's mod scanner on its first load, so a build the scanner refuses is still
   refused. Without an approval in your own game: start `rig\game\Probably Stolen.exe` from the `rig\game` folder,
   approve Probably Together in the Mods menu, quit. Later builds load without asking again unless they need new
   capabilities.

## Running tests

    rig\check.ps1 -List
    rig\check.ps1 -Only perks,nego3 -InstallBuild
    rig\check.ps1 -Tag perks
    rig\check.ps1 -All

`-InstallBuild` copies `src\bin\Release` into the rig first. Tests run eight at a time, longest first, each on its own port (`-Parallel N`
to change it, `-Parallel 1` for one after another); `-All` leaves out tests tagged `known` unless `-IncludeKnown`. Results go to the console and to
`rig\results-check.txt`; each copy's log is in `rig\logs`. `rig.ps1 stop` (or `STOP-RIG.bat`) stops every copy.

The copies run the game's clock faster (`--br-timescale`, 10 by default). `RIG_TIMESCALE=1` runs them at normal
speed; any other value from 2 to 20 sets the factor. The mod's own timing is real time and is not affected. Tests tagged `realtime` (their bots act on the game's
own timers) always run at normal speed.

The copies play no sound: every start sets the copy's volumes to zero in its settings file.

While a rig copy runs, Steam reports the game as already running: stop the rig before playing.

## Files

- `check.ps1`: every test, with tags; the entry point.
- `suite.ps1`: a dedicated server and up to two players. `hostsuite.ps1`: a host and a player.
- `memberssuite.ps1`, `bayssuite.ps1`, `specssuite.ps1`, `newrunsuite.ps1`, `pickwinsuite.ps1`, `hostflowsuite.ps1`,
  `versus*.ps1`: tests with restarts, three players or the game's menus.
- `rig.ps1`: starts and stops copies. `lib.ps1`: the waits the tests share. `setup.ps1`: makes the copy. `approval.py`: carries your approval of the mod into the copies.
- `shots.ps1`, `crop-shots.ps1`: screenshots of the mod's menus. `savekit.py`: reads and edits save files for tests.
