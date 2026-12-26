# Test rig

Headless copies of the game, each running the mod with a test bot, on one PC. A test starts a server or host and one
or more players, waits for every bot's verdict and prints PASS or FAIL per bot. The bots are in
`src/ProbablyTogether.Bots.Scripts`; the player build (`dotnet build -c Ship`) leaves them out.

## Setup

Windows, Steam running, the game installed, .NET SDK 9.

1. `rig\setup.ps1` copies the installed game into `rig\game` (again after every game update). The copy keeps its
   settings and mod approvals apart from your own game's.
2. `dotnet build -c Release` in `src`.
3. Once, if Probably Together is approved in your own game: nothing to do. `check.ps1 -InstallBuild` (or
   `python -I rig\approval.py --slots 16`) writes that approval into every rig settings folder, sealed for that folder
   the way the game seals it. It only reads your own game's settings, never writes them, and only carries this mod's
   approval. Without an approval in your own game: start `rig\game\Probably Stolen.exe` from the `rig\game` folder,
   approve Probably Together in the Mods menu, turn on its developer mode, quit.
4. Once, from a PowerShell opened as administrator: `rig\firewall.ps1`. The game's Steam code opens network ports in
   every copy, and Windows asks about the firewall once for each new game folder; this adds a rule for each slot's game
   (other PCs blocked; the copies only talk to each other on this PC). `-Remove` takes the rules out again.

## Running tests

    rig\check.ps1 -List
    rig\check.ps1 -Only perks,nego3 -InstallBuild
    rig\check.ps1 -Tag perks
    rig\check.ps1 -All

Each checkout keeps its build in `rig\copy`: hard links and junctions to `rig\game` of the main checkout (no extra
disk, same drive needed), with its own `Mods` folder. `-InstallBuild` copies this checkout's `src\bin\Release` there; the
shared `rig\game` is never changed, so branches can test different builds. Each copy that starts takes a free slot (1 to
32, across every checkout) and runs from `rig\slots\<n>` in the main checkout, linked the same way, with this checkout's `Mods` and its own
settings folder (`AppData\LocalLow\Questing Goose Rig<nnn>`): no two running copies share a settings file. The folders are
made again by themselves after `setup.ps1` updates the copy.

Tests run eight at a time, longest first, each on its own port (`-Parallel N` to change it, `-Parallel 1` for one after
another); `-All` runs every test; a failing test tagged `known` is listed as `known`, not `FAIL`. The run ends with one line per test (failures
first, with their first failing step) and a count; the exit code is 1 when a test fails. Everything the tests printed goes
to `rig\results-check.txt`; each copy's log is in `rig\logs`, and a failed attempt's logs are kept in `rig\logs\failed\<test>-<time>`.

- **LOCK**: a run takes `rig\LOCK` in the main checkout and frees it at the end, so one run uses the PC at a time. Another
  run waits for it (`-LockWaitMin`, 60 by default); a LOCK whose process is gone is taken over. `-NoLock` skips it.
- **Start-up**: a failed test whose copies show a start-up problem (a lost approval, a copy that never loaded, a copy
  frozen 10 s or more by an overloaded PC) runs once more; `-NoRetry` turns that off.
- **Mod scanner**: test copies run the mod in developer mode, so every test runs even when the game's mod scanner
  refuses the build. The `scanner` test runs one copy with developer mode off, as in a player's game, and fails with the
  game's reason when it refuses the build; the run also reports `SCAN REFUSED` and fails.

`rig.ps1 stop` stops this checkout's copies; `rig.ps1 stopall` (or `STOP-RIG.bat`) stops those of every checkout.

The copies run the game's clock faster (`--br-timescale`, 10 by default). `RIG_TIMESCALE=1` runs them at normal
speed; any other value from 2 to 20 sets the factor. The mod's own timing is real time and is not affected, except that
a Rival Shops host started with `--br-bed-gametime` counts its bedtime timer and shortest day at that factor, so a test
of the timer takes seconds (bot copies only; players' games always count real time). Every test runs at
that speed and checks events and states, never how long something takes. The `realtime` tag runs a test at normal
speed, for chasing a bug; no test carries it.

The copies play no sound: every start sets the copy's volumes to zero in its settings file. Headless copies run on a
Windows desktop of their own (not the one on screen), so they never take the focus from the window you use.

While a rig copy runs, Steam reports the game as already running: stop the rig before playing.

## Files

- `check.ps1`: every test, with tags; the entry point.
- `suite.ps1`: a dedicated server and up to two players. `hostsuite.ps1`: a host and a player.
- `memberssuite.ps1`, `bayssuite.ps1`, `specssuite.ps1`, `newrunsuite.ps1`, `pickwinsuite.ps1`, `hostflowsuite.ps1`,
  `versus*.ps1`: tests with restarts, three players or the game's menus.
- `rig.ps1`: starts and stops copies. `lib.ps1`: the waits the tests share. `setup.ps1`: makes the copy. `approval.py`: carries your approval of the mod into the copies' settings folders. `scannersuite.ps1`: the scanner test. `firewall.ps1`: the slots' firewall rules.
- `shots.ps1`, `crop-shots.ps1`: screenshots of the mod's menus. `versusendshots.ps1 [-Mode buyout|days]`: pictures of every page of the Rival Shops end screens (rig\shots\end-<mode>). `savekit.py`: reads and edits save files for tests.
