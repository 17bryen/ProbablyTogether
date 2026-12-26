# One runner for every rig test, so a change can be checked with just the tests it touches.
#
#   check.ps1 -List                              what exists, with tags
#   check.ps1 -Only bays,specs                   exactly these
#   check.ps1 -Tag ownership                     everything carrying a tag (several tags = any of them)
#   check.ps1 -Tag 0.4 -Skip members             a tag minus some tests
#   check.ps1 -All                               every test; a failing test tagged 'known' is listed as known
#   add -InstallBuild to copy the current build from src\bin into this checkout's game folder first
#
# Results go to the console and to rig\results-check.txt; the exit code is 1 when a test fails or the game's mod scanner
# refuses the build. A test counts as failed when a bot reports FAIL, gives no verdict, times out, or the game refuses
# the mod. A failed test whose copies did not start properly (a lost approval, a copy frozen by
# an overloaded PC) runs once more
# (-NoRetry: not). The run takes the rig's LOCK and waits for it while another checkout runs (-LockWaitMin; -NoLock
# runs without it). "known" marks tests whose bots fail the same way on the upstream
# mod 0.2.8 (their checks were written for an older version).
param([string[]]$Only = @(), [string[]]$Tag = @(), [string[]]$Skip = @(), [switch]$All, [switch]$List, [switch]$InstallBuild, [int]$Parallel = 8, [switch]$Worker, [switch]$NoRetry, [switch]$NoLock, [double]$LockWaitMin = 60)
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path

# (the closure only keeps what is local to this function, so the rig folder is copied into a local first)
function Old($name, $server, $a, $b) { $r = $rig; return { & "$r\suite.ps1" -Name $name -Server $server -A $a -B $b -TimeoutSec 480 }.GetNewClosure() }

$tests = @(
  @{ name = 'scanner';     tags = 'new','scanner';                   about = 'the game''s mod scanner on this build with developer mode off, as in a player''s game'; run = { & "$rig\scannersuite.ps1" } }
  @{ name = 'members';     tags = 'new','0.4','members';             about = 'seats, seat cap, rent and customer scaling, restart from save'; run = { & "$rig\memberssuite.ps1" } }
  @{ name = 'bays';        tags = 'new','0.4','ownership','bays';    about = 'a storage bay each, closed to others, takes any item, restart from save'; run = { & "$rig\bayssuite.ps1" } }
  @{ name = 'specs';       tags = 'new','0.4','ownership','specs';   about = 'one trade each, kit from the game, machines closed to others, restart from save'; run = { & "$rig\specssuite.ps1" } }
  @{ name = 'newrun';      tags = 'new','0.4','ownership','members'; about = 'start a new run with everyone connected: seats kept, new bays and packs, trades picked afresh'; run = { & "$rig\newrunsuite.ps1" } }
  @{ name = 'hold';        tags = 'new','0.4','items','ui';         about = 'two players holding items at once: the held item stays in hand, and cannot be grabbed by the other'; run = (Old 'hold' 'server-ready' 'hold-a' 'hold-b') }
  @{ name = 'kits';        tags = 'new','0.4','ownership','specs','probe'; about = 'lists what every trade locks (writes rig\kits-by-scenario.txt)'; run = {
        [void](& "$rig\suite.ps1" -Name kits -Server server-ready -Setup "kits" -TimeoutSec 120)
        $lines = Select-String -Path "$rig\logs\kits-server.log" -Pattern 'lab: kit ' | ForEach-Object { $_.Line -replace '^\[ProbablyTogether\] lab: kit ', '' }
        $lines | Set-Content "$rig\kits-by-scenario.txt"
        "== kits ($(@($lines).Count) trades listed)"; if (@($lines).Count -eq 0) { "  FAIL no kit lines in the server log" }
        $lines | ForEach-Object { "  " + ($_ -replace ' \| open to all:.*$', '') }
      } }
  @{ name = 'pick-window'; tags = 'new','0.4','ownership','specs','ui'; about = 'two players choosing a trade at once; a reload while choosing'; run = { & "$rig\pickwinsuite.ps1" } }
  @{ name = 'trade-visits'; tags = 'new','0.4','ownership','specs','customers','host'; about = 'a player becomes the chemist late: the cartel comes for them at the next opening'; run = { & "$rig\hostsuite.ps1" -Name trade-visits -HostBot tv-h -B tv-b -Individual -Scaling -TimeoutSec 600 } }
  @{ name = 'open-save';   tags = 'new','0.4','customers','host';     about = 'day 5 of a play save: a look at the Clientele panel before the opening must not change the queue'; run = {
        # A save from real play: rig\saves-from-play\save_5.es3 in the main checkout, and steam-ids.txt beside it with its two players' Steam ids, one per line.
        $play = Join-Path (Get-SharedRig $rig) 'saves-from-play'; $save = "$play\save_5.es3"; $ids = "$play\steam-ids.txt"
        if (-not (Test-Path $save) -or -not (Test-Path $ids)) { "== open-save: skipped (needs $save and $ids)"; return }
        $sid = @(Get-Content $ids | Where-Object { $_ -match '^\d+$' })
        & "$rig\hostsuite.ps1" -Name open5 -HostBot open-h -B open-b -Individual -Scaling -Save $save -HostSteam $sid[0] -BSteam $sid[1] -TimeoutSec 300 } }
  @{ name = 'desync-report'; tags = 'new','0.4','core';                about = 'a player that differs sends its side; the server files both and names the difference'; run = (Old 'desync-report' 'server-ready' 'dr-b' '') }
  @{ name = 'wild-trade';  tags = 'new','0.5','ownership','specs','economy','host'; about = 'Joe Wild: a trade entry belongs to its holder; buying a free one makes the buyer its holder'; run = { & "$rig\hostsuite.ps1" -Name wild-trade -HostBot wt-h -B wt-b -Individual -Scaling -Setup "set playerCash 5000" -TimeoutSec 420 } }
  @{ name = 'wild-while-out'; tags = 'new','0.5','outings','host','economy'; about = 'a player at home calls Joe Wild while the host is at Dr. Jackson: the window opens for them, not for the host'; run = { & "$rig\hostsuite.ps1" -Name wild-out -HostBot wo-h -B wo-b -Individual -Scaling -Setup "set playerCash 5000" -TimeoutSec 480 } }
  @{ name = 'wounds';      tags = 'new','0.6','outings','host';       about = 'a wound of ones own: hurt on a trip, the door, a bandage and the night apply to that player only'; run = { & "$rig\hostsuite.ps1" -Name wounds -HostBot wd-h -B wd-b -Individual -Scaling -TimeoutSec 600 } }
  @{ name = 'phone-night'; tags = 'new','0.6','dialogue','host';      about = 'a call left on: the night, a timed-out hold and a leaver end it for everyone; the hosts own dial holds the line'; run = { & "$rig\hostsuite.ps1" -Name phone-night -HostBot phone-night-host -B phone-night-player -Individual -Scaling -TimeoutSec 600 } }
  @{ name = 'commissary-trip'; tags = 'new','0.6','outings','economy','host'; about = 'the commissary on a trip of ones own: credit, shelves and stamps at home count for the whole shop, for a player and for the host'; run = { & "$rig\hostsuite.ps1" -Name commissary-trip -HostBot cm-h -B cm-b -Individual -Scaling -TimeoutSec 600 } }
  @{ name = 'leaving';     tags = 'new','0.7','specs','ownership','host'; about = 'the founder lets a trade, then a whole player, leave the shop: machines, Joe Wild entry, cartel service, bay and seat'; run = { & "$rig\hostsuite.ps1" -Name leaving -HostBot lv-h -B lv-b -Individual -Scaling -TimeoutSec 900 } }
  @{ name = 'leaving-all'; tags = 'new','0.7','specs','ownership','host'; about = 'every trade picked and given up in turn leaves the shop exactly as before; a gunsmiths visitors stop coming'; run = { & "$rig\hostsuite.ps1" -Name leaving-all -HostBot lc-h -B lc-b -Individual -Scaling -TimeoutSec 900 } }
  @{ name = 'standing';    tags = 'new','0.7','counter','economy','host'; about = 'a deal counts for the player who put the item on the counter, whoever presses Sell; both games keep the same ledger'; run = { & "$rig\hostsuite.ps1" -Name standing -HostBot st-h -B st-b -Individual -Scaling -TimeoutSec 600 } }
  @{ name = 'perks';       tags = 'new','0.8','perks','perksuite','host'; about = 'every player picks perks of their own: unique ones go to the first, stacking ones count per holder, personal ones act on their holder only; the games setup screens ask a new player'; run = { & "$rig\hostsuite.ps1" -Name perks -HostBot pk-h -B pk-b -Individual -Scaling -TimeoutSec 600 } }
  @{ name = 'perks-night'; tags = 'new','0.8','perks','perksuite','host'; about = 'what a pick hands out and to whom, stacking, a clock per player through the night (a cure for one, the sentinels death for the other: that player starts over, the run goes on)'; run = { & "$rig\hostsuite.ps1" -Name perks-night -HostBot perks-night-host -B perks-night-player -Individual -Scaling -TimeoutSec 700 } }
  @{ name = 'hostflow';    tags = 'new','0.8','ui','host';           about = 'hosting from the menu on the games own screens: the list of shops, a new shop through new game, continue from the list'; run = { & "$rig\hostflowsuite.ps1" } }
  @{ name = 'host-saves';  tags = 'new','0.10','ui','host','saves';  about = 'the host''s saves in the shop: the list holds this shop and its earlier saves, Load reloads in place with the players connected, a different player list asks first, Return to lobby; the menu list''s drawer loads an earlier save'; run = { & "$rig\hostsavessuite.ps1" } }
  @{ name = 'perk-reprogram'; tags = 'new','0.8','perks','perksuite','host'; about = 'perk suite 7: the Mind Reprogrammer in a shop of two: an added perk is its users, a removed one comes off its user or off the holder of a unique one'; run = { & "$rig\hostsuite.ps1" -Name perk-reprogram -HostBot pc7-h -B pc7-b -Individual -Scaling -Setup "give mind_reprogrammer 3; give hypertech_electronic 6" -TimeoutSec 600 } }
  @{ name = 'perk-new';    tags = 'new','0.10','perks','perksuite','host'; about = 'perk suite 8: the game''s 1.0.1 perks: Supplier Connection and Specialist for the shop (the holder''s trade sets the prices), Secret Stash into its taker''s bay, Night Eating on each holder''s own balance'; run = { & "$rig\hostsuite.ps1" -Name perk-new -HostBot pc8-h -B pc8-b -Individual -Scaling -Setup "give nutrifruit 3" -TimeoutSec 700 } }
  @{ name = 'join-panel';  tags = 'new','0.8','ui','host';           about = 'joining through the Join panel itself: a wrong password is refused on the panel, the right one gets the player back into their seat'; run = { & "$rig\hostsuite.ps1" -Name join-panel -HostBot jp-h -B jp-b -Individual -Scaling -TimeoutSec 500 } }
  @{ name = 'steam-join';  tags = 'new','host','steam';              about = 'joining through Steam (over the stand-in for its packets): no TCP port and no password, leaving and coming back into the same seat'; run = { & "$rig\hostsuite.ps1" -Name steam-join -HostBot sj-h -B sj-b -Individual -Scaling -Steam -TimeoutSec 500 } }
  @{ name = 'repick';      tags = 'new','0.8','perks','specs','host'; about = 'a trade and perks chosen again on the games screens: an offer changes nothing, going back keeps everything, confirming swaps in one go'; run = { & "$rig\hostsuite.ps1" -Name repick -HostBot rp-h -B rp-b -Individual -Scaling -TimeoutSec 700 } }
  @{ name = 'perk-stack'; tags = 'new','0.8','perks','perksuite','host'; about = 'perk suite 1: the stacking perks held by both players (savings, bad lease, prime real estate, awful negotiator, lucky, handy, the three addictions)'; run = { & "$rig\hostsuite.ps1" -Name perk-stack -HostBot pc1-h -B pc1-b -Individual -Scaling -TimeoutSec 600 } }
  @{ name = 'perk-stack-neg'; tags = 'new','0.8','perks','perksuite','host'; about = 'perk suite 2: side street and unlucky held by both players, and what they lock'; run = { & "$rig\hostsuite.ps1" -Name perk-stack-neg -HostBot pc2-h -B pc2-b -Individual -Scaling -TimeoutSec 600 } }
  @{ name = 'perk-unique-a'; tags = 'new','0.8','perks','perksuite','host'; about = 'perk suite 3: unique perks of the shop, first half (convict, well connected, sycophant, vigilant, sawyers crew, diplomatic, intimidating, minimalist, reactor, tapehead, wilds favorite, vending, pipes)'; run = { & "$rig\hostsuite.ps1" -Name perk-unique-a -HostBot pc3-h -B pc3-b -Individual -Scaling -TimeoutSec 600 } }
  @{ name = 'perk-unique-b'; tags = 'new','0.8','perks','perksuite','host'; about = 'perk suite 4: unique perks, second half (model citizen, public enemy, blackmail, blabbermouth, ascetic, hoarder, revolution sympathizer, wilds bad side, aug menace, known snitch)'; run = { & "$rig\hostsuite.ps1" -Name perk-unique-b -HostBot pc4-h -B pc4-b -Individual -Scaling -TimeoutSec 600 } }
  @{ name = 'perk-personal'; tags = 'new','0.8','perks','perksuite','host'; about = 'perk suite 5: personal perks on their holder only, with a real trip to the dump and a night (illiterate, tinkerer, the scavengers, short sleeper, agoraphobia, welfare, banned, gambling, secret admirer, colorful, osteoarthritis)'; run = { & "$rig\hostsuite.ps1" -Name perk-personal -HostBot pc5-h -B pc5-b -Individual -Scaling -TimeoutSec 900 } }
  @{ name = 'perk-death'; tags = 'new','0.8','perks','perksuite','host'; about = 'perk suite 6: maimed, and the aug menace that kills only its holder'; run = { & "$rig\hostsuite.ps1" -Name perk-death -HostBot pc6-h -B pc6-b -Individual -Scaling -TimeoutSec 700 } }
  @{ name = 'bay-nest';    tags = 'new','0.7','items','bays','host'; about = 'a storage inside a players bay and a move inside it replay when another player loads the shop (the silencer in the gun storage, 11-13)'; run = { & "$rig\hostsuite.ps1" -Name bay-nest -HostBot bn-h -B bn-b -Individual -Scaling -Scenario GUNSMITH -TimeoutSec 480 } }
  @{ name = 'regulars';    tags = 'new','0.7','counter','host';       about = 'a customer brings an offer for one player: says so, nobody else can close the deal, the label says why'; run = { & "$rig\hostsuite.ps1" -Name regulars -HostBot rg-h -B rg-b -Individual -Scaling -TimeoutSec 600 } }
  @{ name = 'versus';      tags = 'new','0.10','versus','host';    about = 'separate shops: a host and a player each run their own shop; the shared bedtime and its timer, the host''s checked save copies, the board, the end after the last day with the winner''s victory screen and the others'' defeat screens'; run = { & "$rig\versussuite.ps1" } }
  @{ name = 'versus-random'; tags = 'new','0.10','versus','random','host'; about = 'versus with random trades and perks forced for every player: each copy deals its own and starts with it'; run = { & "$rig\versusrandomsuite.ps1" } }
  @{ name = 'versus-buyout'; tags = 'new','0.10','versus','host'; about = 'versus buyout race: the shop owned outright wins at that bedtime over a richer one; the price follows the lobby''s day; the game''s buyout victory gives way to the run''s end screens'; run = { & "$rig\versusbuyoutsuite.ps1" } }
  @{ name = 'versus-fixer'; tags = 'new','0.10','versus','host'; about = 'versus fixer: the phone contact and its window; hires paid up front and refused (paid back) for grace days, a second job the same day, too little standing; a job reaches its target'; run = { & "$rig\versusfixersuite.ps1" } }
  @{ name = 'versus-effects'; tags = 'new','0.10','versus','host'; about = 'versus fixer jobs on the target''s night: a burglar''s loot reaches the buyer''s counter hot, vandals, a power cut'; run = { & "$rig\versuseffectssuite.ps1" } }
  @{ name = 'versus-security'; tags = 'new','0.10','versus','host'; about = 'versus security services: a tip''s bribable inspector, a complaint''s strict one, the watchlist adding half again to the crime from stolen and contraband trades'; run = { & "$rig\versussecuritysuite.ps1" } }
  @{ name = 'versus-informant'; tags = 'new','0.10','versus','host'; about = 'versus false informant: the next bought forecast is turned around until its morning, then put right with a fooled line'; run = { & "$rig\versusinformantsuite.ps1" } }
  @{ name = 'versus-raid'; tags = 'new','0.10','versus','host'; about = 'versus raid: items thrown about and worn down, mods broken and replaced by insurance; cartel protection and an armed alarm stop it'; run = { & "$rig\versusraidsuite.ps1" } }
  @{ name = 'versus-customers'; tags = 'new','0.10','versus','host'; about = 'versus customer services: a discount hunter, time-wasters, and a regular, tourists and a patron sent to the buyer'; run = { & "$rig\versuscustomerssuite.ps1" } }
  @{ name = 'versus-endcases'; tags = 'new','0.10','versus','host'; about = 'versus end cases: a player who froze their score after an early game-over plays on in new shops that count for nothing and gets the defeat screen at the end; a tie on score goes to the shop that first had the cash for the buyout'; run = { & "$rig\versusendcasessuite.ps1" } }
  @{ name = 'versus-runend'; tags = 'new','0.10','versus','host'; about = 'versus run ends early: a player starts again with the same trade and perks, then stops with the score kept and is not waited for'; run = { & "$rig\versusrunendsuite.ps1" } }
  @{ name = 'versus-rejoin'; tags = 'new','0.10','versus','host'; about = 'versus rejoin: a lost save comes back from the host''s copy; a kept save just continues; the row on the board is kept'; run = { & "$rig\versusrejoinsuite.ps1" } }
  @{ name = 'versus-resume'; tags = 'new','0.10','versus','host'; about = 'versus resume: the whole run stops; the host continues it from its folder and a player rejoins into its own shop'; run = { & "$rig\versusresumesuite.ps1" } }
  @{ name = 'midday-saves'; tags = 'new','0.10','host','saves','1.0.2'; about = 'shared shop, saves during the day: the host saves the open shop while every player is settled, holds its saves while one is not, answers a joined player''s Save, and a load of the open shop brings everyone back open'; run = { & "$rig\hostsuite.ps1" -Name midday-saves -HostBot md-h -B md-b -TimeoutSec 720 } }
  @{ name = 'versus-midday'; tags = 'new','0.10','versus','host','saves','1.0.2'; about = 'Rival Shops saves during the day: a shop''s save of its open shop is its latest copy on the host, the lobby day keeps its morning copy'; run = { & "$rig\versusmiddaysuite.ps1" } }
  @{ name = 'versus-saves'; tags = 'new','0.10','versus','host','saves'; about = 'Rival Shops saves: every lobby day kept with each shop''s copy and the run''s files; the host loads an earlier day in the shop and every shop goes back in place, newer saves kept; the menu list''s drawer rolls the run back'; run = { & "$rig\versussavessuite.ps1" } }
  @{ name = 'versus-intro'; tags = 'new','0.10','versus','host'; about = 'versus fixer introduction: a go-between on day 1 leaves the number; the fixer is known only after, and comes once'; run = { & "$rig\versusintrosuite.ps1" } }
  @{ name = 'versus-gossip'; tags = 'new','0.10','versus','host'; about = 'versus gossip: a rival''s doings reach your customers, who speak of them with they/them; a hit''s victim hears who ordered it'; run = { & "$rig\versusgossipsuite.ps1" } }
  @{ name = 'versus-market'; tags = 'new','0.10','versus','host'; about = 'versus shared market: the host decides the city''s market events, every copy runs the same ones on the same lobby day'; run = { & "$rig\versusmarketsuite.ps1" } }
  @{ name = 'versus-walkout'; tags = 'new','0.10','versus','host'; about = 'versus walk-outs: a cheated customer leaves for the rival their faction likes most, alternating; a week of that faction''s customers follows'; run = { & "$rig\versuswalkoutsuite.ps1" } }
  @{ name = 'versus-requests'; tags = 'new','0.10','versus','host'; about = 'versus player requests on the PC board: posted with tax, filled by a rival through the game''s card, delivered; expiry returns the offer'; run = { & "$rig\versusrequestssuite.ps1" } }
  @{ name = 'versus-scoreboard'; tags = 'new','0.10','versus','host'; about = 'versus scoreboard tab on the report screen: every shop with cash, trade, perks, yesterday''s profit and score'; run = { & "$rig\versusscoreboardsuite.ps1" } }
  @{ name = 'versus-intel'; tags = 'new','0.10','versus','host'; about = 'versus information dealers: the buyer of a hit named for a price, rival figures, a False informant making intel false'; run = { & "$rig\versusintelsuite.ps1" } }
  @{ name = 'versus-trading'; tags = 'new','0.10','versus','host'; about = 'versus Insider and Outsider Trading: a surge and a boycott on chosen goods two lobby days on, tip dealers for the rivals'; run = { & "$rig\versustradingsuite.ps1" } }
  @{ name = 'versus-mood'; tags = 'new','0.10','versus','host'; about = 'versus district mood: turmoil, crackdown and unrest from feuds, prosperity from profit; shared market events and city news'; run = { & "$rig\versusmoodsuite.ps1" } }
  @{ name = 'versus-orders'; tags = 'new','0.10','versus','host'; about = 'versus faction orders: an opposed pair on the request board, first filled wins, the other called off, a market event and the news'; run = { & "$rig\versusorderssuite.ps1" } }
  @{ name = 'versus-nomarket'; tags = 'new','0.10','versus','host'; about = 'versus with Marketplace Additions off: the host never plans a faction order, no Broker button, broker orders refused here and by the host'; run = { & "$rig\versusnomarketsuite.ps1" } }
  @{ name = 'versus-parcels'; tags = 'new','0.10','versus','host'; about = 'Rival Shops parcel service: goods sent by courier, offered at the rival''s opening, paid for or returned'; run = { & "$rig\versusparcelssuite.ps1" } }
  @{ name = 'host-chem';   tags = 'new','0.4','host','machines';      about = 'a batch on the heating plate in a hosted shop: heats in real time at home, the other player sees it, cools'; run = { & "$rig\hostsuite.ps1" -Name host-chem -HostBot chem-h -B chem-b -Individual -TimeoutSec 420 } }
  @{ name = 'host-trip-04'; tags = 'new','0.4','ownership','outings','host'; about = 'host goes out alone in a shop WITH scaling, bays and trades'; run = { & "$rig\hostsuite.ps1" -Name outing-host-04 -HostBot outing-h -B outing-hb -Individual -Scaling -TimeoutSec 600 } }
  @{ name = 'host-trip';   tags = 'new','0.3','outings','host';      about = 'host goes out alone (dump, Dr. Jackson, clear-counter at home)'; run = { & "$rig\hostsuite.ps1" -Name outing-host -HostBot outing-h -B outing-hb -Individual -TimeoutSec 600 } }
  @{ name = 'client-jackson'; tags = 'new','0.4','outings';          about = 'a remote player deals at Dr. Jackson: shop live meanwhile, no reload, the deal becomes the shop one'; run = { & "$rig\suite.ps1" -Name outing-j -Server daynight-server -A outing-aj -B outing-b -Individual -TimeoutSec 480 } }
  @{ name = 'client-trip'; tags = 'new','0.3','outings';             about = 'a remote player goes out alone'; run = { & "$rig\suite.ps1" -Name outing -Server daynight-server -A outing-a -B outing-b -Individual -TimeoutSec 480 } }
  @{ name = 'lab';         tags = 'new','rig';                       about = 'live state edits reach a joining client'; run = { & "$rig\suite.ps1" -Name lab-live -Server server-ready -A lab-check -Setup "set playerCash 5000; give fanny_pack 2; set health.woundState 2" -TimeoutSec 300 } }
  @{ name = 'machines';    tags = 'old','machines';                  about = 'dedicated server: machine widgets, heating, vending (upstream suite)'; run = (Old 'machines' 'machines-server' 'machines' 'machines') }
  @{ name = 'machines-x';  tags = 'old','machines';                  about = 'dedicated server: fridge, reactions, water labels (upstream suite)'; run = (Old 'machines-x' 'machines-x-server' 'machines-x' 'machines-x') }
  @{ name = 'counter';     tags = 'old','counter';                   about = 'counter lock and customers'; run = (Old 'counter' 'counter-server' 'counter-a' 'counter-b') }
  @{ name = 'items-move';  tags = 'old','items';                     about = 'every kind of item move'; run = (Old 'items-move' 'items-move-server' 'items-move-a' 'items-move-b') }
  @{ name = 'econ';        tags = 'old','economy';                   about = 'Wild services, rent, commissary'; run = (Old 'econ' 'econ-server' 'econ-a' 'econ-b') }
  @{ name = 'nego3';       tags = 'old','negotiation';             about = 'negotiation with a customer'; run = (Old 'nego3' 'nego3-server' 'nego3-a' 'nego3-b') }
  @{ name = 'security';    tags = 'old','security';                about = 'inspections and arrests'; run = (Old 'security' 'security-server' 'security-a' 'security-b') }
  @{ name = 'ping';        tags = 'old','ui';                        about = 'pointing'; run = (Old 'ping' 'ping-server' 'ping-a' 'ping-b') }
  @{ name = 'core-state';  tags = 'old','core';                      about = 'snapshots and resyncs'; run = (Old 'core-state' 'core-state-server' 'core-state-a' 'core-state-b') }
  @{ name = 'counterhelp'; tags = 'old','counter';                   about = 'helping at the counter'; run = (Old 'counterhelp' 'counterhelp-server' 'counterhelp-a' 'counterhelp-b') }
  @{ name = 'daynight';    tags = 'old','outings';                   about = 'the night in both outing models: a group trip, the ready barrier, two nights and the run''s endings; then individual trips, both players out at once, no night while anyone is out, the other player opens the next morning'; run = {
        & "$rig\suite.ps1" -Name daynight -Server daynight-server -A daynight-a -B daynight-b -TimeoutSec 480
        & "$rig\suite.ps1" -Name daynight-solo -Server daynight-server -A daynight-solo-a -B daynight-solo-b -Individual -TimeoutSec 480 } }
  @{ name = 'fullday';     tags = 'old';                             about = 'a whole day for two players: the counter, the back room, what the other may not do, the night, a leave and rejoin mid-day, the next day''s sale'; run = (Old 'fullday' 'fullday-server' 'fullday-a' 'fullday-b') }
  @{ name = 'crew';        tags = 'old';                             about = 'crew tally'; run = (Old 'crew' 'crew-server' 'crew-a' 'crew-b') }
  @{ name = 'carry';       tags = 'old','ui';                        about = 'dragged items'; run = (Old 'carry' 'carry-server' 'carry-a' 'carry-b') }
  @{ name = 'coreops';     tags = 'old','core';                      about = 'server status and chat'; run = (Old 'coreops' 'coreops-server' 'coreops-a' 'coreops-b') }
  @{ name = 'dnui';        tags = 'old','ui';                        about = 'day/night screens'; run = (Old 'dnui' 'dnui-server' 'dnui-a' 'dnui-b') }
  @{ name = 'dialogue-live'; tags = 'old','dialogue';                about = 'dialogue sync (the game''s developer tools on: the mod must block them on a player''s copy)'; run = { $env:RIG_DEV_TOOLS = '1'; & (Old 'dialogue-live' 'dialogue-live-server' 'dialogue-live-a' 'dialogue-live-b') } }
)

if ($List -or (-not $All -and $Only.Count -eq 0 -and $Tag.Count -eq 0)) {
  "Tests (run with -Only name,name  or  -Tag tag  or  -All; -Skip name removes some):"
  $tests | ForEach-Object { "  {0,-14} [{1}]  {2}" -f $_.name, ($_.tags -join ' '), $_.about }
  return
}
$unknown = @($Only + $Skip | Where-Object { $_ -and ($tests.name -notcontains $_) })
if ($unknown.Count) { "No such test: " + ($unknown -join ', ') + ". See check.ps1 -List."; return }
$chosen = $tests | Where-Object {
  $t = $_
  ($All -or ($Only -contains $t.name) -or (@($Tag | Where-Object { $t.tags -contains $_ }).Count -gt 0)) -and ($Skip -notcontains $t.name)
}
if (@($chosen).Count -eq 0) { "Nothing selected."; return }

. "$rig\lib.ps1"
# A worker runs one test and prints its raw output for the check.ps1 that started it.
if ($Worker) {
  $t = @($chosen)[0]
  if ($t.tags -contains 'realtime') { $env:RIG_TIMESCALE = '1' }
  & $t.run
  return
}
$out = "$rig\results-check.txt"

function Grade($t, $raw) {
  $lines = @($raw | Where-Object { $_ -notmatch 'crew customers: day|is live on' } | ForEach-Object { "$_".Substring(0, [Math]::Min(330, "$_".Length)) })
  $bad = @($lines | Where-Object { $_ -match '\bFAIL\b|no verdict line|TIMED OUT|DID NOT LOAD|: no log|NOT STARTED' -and $_ -notmatch 'pass \d+ fail 0 ::' })
  # a helper that is cut off when the others finish ("no verdict" with passes and no failures) is not a failure
  $bad = @($bad | Where-Object { $_ -notmatch 'pass [1-9]\d* fail 0 :: no verdict line' })
  if ($lines.Count -eq 0) { $bad = @('  FAIL the test printed nothing (did it run?)'); $lines = $bad }
  $state = if ($bad.Count -eq 0 -and ($lines -match ': skipped \(')) { 'skipped' } elseif ($bad.Count -eq 0) { 'PASS' } elseif ($t.tags -contains 'known') { 'known' } else { 'FAIL' }
  # The first failing step (not a verdict line), shortened to the bot, the step and its detail.
  $step = $bad | Where-Object { $_ -match '\[bot\] FAIL \S+ (?!done )' } | Select-Object -First 1
  $first = if ($step) { $step -replace '^.*\[bot\] FAIL ', '' } elseif ($bad.Count) { $bad[0] } else { '' }
  return @{ state = $state; lines = $lines; first = "$first".Trim() }
}

# What rig.ps1 wrote for a test's copies: their logs and rig problems.
# A failed attempt's logs, kept apart so a later run cannot overwrite them: rig\logs\failed\<test>-<time>.
function Save-FailedLogs($name, $grp, [string]$why) {
  $dir = Join-Path $rig ("logs\failed\{0}-{1}" -f $name, (Get-Date).ToString('MMdd-HHmmss'))
  New-Item -ItemType Directory -Force $dir | Out-Null
  foreach ($l in $grp.logs) { if (Test-Path $l) { Copy-Item $l $dir -Force } }
  Set-Content (Join-Path $dir 'why.txt') $why
  return $dir
}

function Read-Group($name) {
  $f = "$rig\logs\_group-$name.txt"
  $g = @{ logs = @(); infra = @() }
  if (-not (Test-Path $f)) { return $g }
  foreach ($l in Get-Content $f) {
    if ($l -match '^log (.+)$') { $g.logs += $Matches[1] } elseif ($l -match '^infra (.+)$') { $g.infra += $Matches[1] }
  }
  $g.logs = @($g.logs | Select-Object -Unique)
  foreach ($l in $g.logs) { $why = Get-RigProblem $l; if ($why) { $g.infra += ([IO.Path]::GetFileNameWithoutExtension($l) + ': ' + $why) } }
  return $g
}

$lock = $null; $code = 0; $running = @{}
try {
  if (-not $NoLock) { $lock = Enter-RigLock $rig $LockWaitMin }
  & "$rig\rig.ps1" stop | Out-Null
  Sync-GameCopy $rig
  if ($InstallBuild -or -not (Get-InstalledHash $rig)) { Install-Build $rig }
  $hash = Get-InstalledHash $rig
  Set-Content $out ("check started " + (Get-Date).ToString("yyyy-MM-dd HH:mm") + ", rig build $hash, tests: " + (@($chosen).name -join ', '))
  $results = @{}; $refusals = @{}; $retried = @()
  $checkStarted = Get-Date
  # Longest first (by each test's last run), so no long test is left running alone at the end.
  $last = @{}; if (Test-Path "$rig\durations.json") { (Get-Content "$rig\durations.json" -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $last[$_.Name] = [int]$_.Value } }
  $queue = New-Object System.Collections.Queue
  foreach ($t in @($chosen | Sort-Object { if ($last.ContainsKey($_.name)) { -$last[$_.name] } else { -120 } })) { $queue.Enqueue(@{ t = $t; attempt = 1 }) }
  $slots = [Math]::Max(1, $Parallel)
  $ports = New-Object System.Collections.Queue; for ($i = 0; $i -lt $slots; $i++) { $ports.Enqueue(27800 + $i) }
  $total = @($chosen).Count
  while ($queue.Count -gt 0 -or $running.Count -gt 0) {
    while ($queue.Count -gt 0 -and $running.Count -lt $slots) {
      $q = $queue.Dequeue(); $t = $q.t; $port = $ports.Dequeue()
      Remove-Item "$rig\logs\_group-$($t.name).txt" -Force -ErrorAction SilentlyContinue
      $ts = if ($t.tags -contains 'realtime') { '1' } else { $env:RIG_TIMESCALE }
      $job = Start-Job -ScriptBlock { param($chk, $name, $port, $ts) $env:RIG_GROUP = $name; $env:RIG_PORT = "$port"; if ($ts) { $env:RIG_TIMESCALE = $ts }; & $chk -Only $name -Worker } -ArgumentList "$rig\check.ps1", $t.name, $port, $ts
      $running[$job.Id] = @{ job = $job; q = $q; port = $port; started = Get-Date }
    }
    Start-Sleep -Milliseconds 500
    foreach ($id in @($running.Keys)) {
      $r = $running[$id]
      if ($r.job.State -eq 'Running') { continue }
      $raw = @(Receive-Job $r.job 2>&1 | ForEach-Object { "$_" }); Remove-Job $r.job -Force
      $ports.Enqueue($r.port); $running.Remove($id)
      $t = $r.q.t; $secs = [int]((Get-Date) - $r.started).TotalSeconds
      $g = Grade $t $raw
      $grp = Read-Group $t.name
      foreach ($l in $grp.logs) { $why = Get-ScanRefusal $l; if ($why) { $refusals[$why] = $true } }
      if ($g.state -eq 'FAIL' -and $grp.infra.Count -and $r.q.attempt -eq 1 -and -not $NoRetry) {
        $retried += "$($t.name) ($($grp.infra[0]))"
        [void](Save-FailedLogs $t.name $grp ("rig problem: " + ($grp.infra -join '; ') + "`n" + $g.first))
        Add-Content $out ("`n##### " + $t.name + ": rig problem, run again`n  " + ($grp.infra -join "`n  ") + "`n" + ($g.lines -join "`n"))
        "  again  {0,-16} rig problem: {1}" -f $t.name, $grp.infra[0]
        $queue.Enqueue(@{ t = $t; attempt = 2 }); continue
      }
      $note = if ($r.q.attempt -gt 1) { ' (second try)' } else { '' }
      $results[$t.name] = @{ t = $t; state = $g.state; secs = $secs; first = $g.first; infra = $grp.infra; note = $note }
      if ($g.state -eq 'FAIL') { $kept = Save-FailedLogs $t.name $grp $g.first; Add-Content $out "  logs kept in $kept" }
      Add-Content $out ("`n##### " + $t.name + ": " + $g.state + $note)
      if ($grp.infra.Count -and $g.state -ne 'PASS') { Add-Content $out ("  rig problem: " + ($grp.infra -join "; ")) }
      Add-Content $out ($g.lines -join "`n")
      "  {0,-6} {1,-16} {2,4}s  ({3}/{4}, {5:N0} min in)" -f $g.state, $t.name, $secs, $results.Count, $total, ((Get-Date) - $checkStarted).TotalMinutes
    }
  }

  # Each test's time, for the next run's order.
  $times = @{}; if (Test-Path "$rig\durations.json") { (Get-Content "$rig\durations.json" -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $times[$_.Name] = $_.Value } }
  foreach ($r in $results.Values) { $times[$r.t.name] = $r.secs }
  ($times | ConvertTo-Json) | Set-Content "$rig\durations.json" -Encoding utf8
  Add-Content $out ("`ncheck finished " + (Get-Date).ToString("HH:mm"))

  $order = @{ FAIL = 0; known = 1; skipped = 2; PASS = 3 }
  $rows = @($chosen | ForEach-Object { $results[$_.name] } | Sort-Object -Property @({ $order[$_.state] }, { $_.t.name }))
  ""
  "== rig build $hash, {0} test(s), {1:N1} min" -f $rows.Count, ((Get-Date) - $checkStarted).TotalMinutes
  foreach ($r in $rows) {
    $line = "  {0,-7} {1,-16} {2,4}s{3}" -f $r.state, $r.t.name, $r.secs, $r.note
    if ($r.state -eq 'FAIL' -or $r.state -eq 'known') { $line += "  " + $r.first.Substring(0, [Math]::Min(200, $r.first.Length)) }
    $line
  }
  $count = @{}; foreach ($r in $rows) { $count[$r.state] = 1 + [int]$count[$r.state] }
  ""
  "passed {0}, failed {1}, known {2}, skipped {3}" -f [int]$count['PASS'], [int]$count['FAIL'], [int]$count['known'], [int]$count['skipped']
  if ($retried.Count) { "run again after a rig problem: " + ($retried -join '; ') }
  if ($refusals.Count) {
    ""
    "SCAN REFUSED: the game's mod scanner refuses this build; players' games will not load it (rig copies load it in developer mode):"
    $refusals.Keys | ForEach-Object { "  $_" }
  }
  "full output: $out"
  if ([int]$count['FAIL'] -gt 0 -or $refusals.Count) { $code = 1 }
} finally {
  & "$rig\rig.ps1" stop | Out-Null
  foreach ($r in $running.Values) { Remove-Job $r.job -Force -ErrorAction SilentlyContinue }
  Exit-RigLock $lock
}
exit $code
