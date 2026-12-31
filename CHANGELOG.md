# Changelog

All changes to Probably Together.

## Unreleased

### Added
- Joining through Steam: friends join a hosted shop with Join Game or an invite from Steam's friends list, with no port to
  forward and no address to type. The host's setup screen picks Steam, IP address or both; Steam can be open to friends
  or invite only, and the password is for players who join by IP. "Invite friends" in the lobby and on the Esc menu opens
  Steam's friends list. An invite accepted while the game is closed starts it and joins; in another shop it asks first.

### Changed
- Rival Shops: the parcel service's courier opens the trade tablet as a customer does. It lists the goods laid out for him
  with their market value, and greys out what he won't take and says why. He stays when nothing there can go.
- Parcel prices are typed in, with no limit tied to the item's value. The same goods share a slot with their count;
  goods of another quality, label or heat get their own.
- Everything laid out for the parcel courier goes at its market value unless changed, up to 6 pieces. Clicking an item
  sets its price and how many go; buttons give the market value, or 10, 15, 20 or 25% over or under it.
- Caught with a mislabeled item, the parcel courier says he only delivers, and no longer promises a lower price.
- Goods in a parcel arrive as labelled, without what their sender found out about them: a mislabelled one is for the
  buyer to catch.

### Fixed
- The update notice no longer says a new version is downloading after only the Workshop page was changed.
- Rival Shops: a player who leaves and rejoins no longer hears gossip about their own shop. Fixer jobs hired by or
  against them before they left still pay out, and their cooldowns carry over.
- Rival Shops: the parcel service's courier takes sealed crates off the counter; they travel locked, with their contents.

## 0.11.0 - 2026-12-26

Protocol 23. Every player needs it, on game version 1.0.2.

### Added
- Game 1.0.2.2's saves during the day work in a shared shop: the host's game saves the open shop only while every player
  is in the shop and settled (no customer waiting or at a counter, no drag, conversation, trip or screen open), and
  waits while anyone is not. A joined player's Save button and F5 ask the host to save, and say why when it can't.
  A shared save made with the shop open loads open for everyone.
- Rival Shops: each player's game saves during the day on its own, and the host keeps that save as the shop's latest
  copy; the lobby day's entry keeps the morning's copy for loading earlier days.
- A pregame lobby: after the new shop's screen, or when loading a save, the host and joining players gather before the
  shop opens. The host can force random trades or perks and pick the difficulty; each player picks their own trade and
  perks on the game's screens from the lobby, readies, and the host's Start opens the shop for everyone. A loaded save
  lists its earlier players, offline until they join. Players can still join a shop that is already running.
- The new shop's screen switches between Co-op and Rival Shops with a slider; Uniquely Qualified applies in both.
- With Uniquely Qualified, a trade taken by one player is closed to the others, live in the lobby; Apprentice and Rock
  Bottom can always be shared. In Rival Shops a trade's machines and Joe Wild entries work only in its holder's shop.
- Rival Shops: a setting on the new shop's screen. Every player runs a shop of their own in their own save,
  with their own trade and perks on the host's difficulty.
- Two ways to win a Rival Shops run: a buyout race, where the first shop owned outright wins at that day's bedtime, or the
  best score at the bedtime of a last day the host sets. A buyout race also ends on its last day, on score.
- A Rival Shops run ends on the game's own end screen: a victory for the winning shop, a defeat with their place for the
  others. Its summary has a Rival Shops page with the final standings, and every player can keep playing their shop.
  The game's own buyout victory gives way to it. A tie on score goes to the shop that first had the cash for the
  buyout, then to the one that joined first.
- In a Rival Shops run the buyout costs the same for every shop on the same day, a player who joined late included.
- The Rival Shops score counts what a shop has gained since its start: cash, owned items at half their value and contraband
  at a quarter, half of what it spent on Joe Wild's upgrades, and a bought-out property at its full price, less debt, less
  everything the shop started with at full value.
- Buying out the shop in a Highest Score run no longer ends the run.
- A board over the shop ranks every player, with each rival's day, trade, cash, stock, debt, reputation and state.
- Rival Shops bedtime: every shop goes to sleep together once all are ready, or when the host's bedtime timer runs out; a
  shop still open then is closed. Soft chimes mark the timer's start, its last minute and its last five seconds. While any
  shop has a customer the day can't end on, the timer holds in red at one minute. A night the timer starts pays only the
  services the shop can afford, down the list. Story visitors still waiting come back the next morning.
- The host keeps a checked copy of every player's latest save.
- On the hosted shops' list, clicking a shop opens a drawer of its earlier saves, as in single player, for co-op shops and
  Rival Shops runs alike. Loading an earlier day of a Rival Shops run puts every shop and the run's market, requests,
  parcels and the rest back to that day; each player's shop follows from the host's copy when they join, their newer save
  kept in their own earlier saves. As many earlier saves are kept as the game's Save history option allows.
- Manage Saves on the host's Esc menu: the save list for the shop being played, with its earlier saves. Loading one
  reloads every connected player in place; a save whose players differ from those connected asks first.
- Return to lobby on the host's Esc menu takes the host and every player, still connected, back to the shop's lobby on
  the menu, behind the loading screen; the host's Start opens the shop again for everyone. The host is asked first
  before Return to lobby, and before Main menu or Exit, which disconnect every player.
- The Back Channel, in every player's phone book in a Rival Shops run, hires out jobs against a rival, each behind a standing
  with a faction and a price: a vandal, a petty thief, a burglar, a crew or a false informant (Black Market); a tip, a
  formal complaint or a watchlist (Security); a discount hunter, time-wasters or a poached regular (Lower Levels);
  aggressive advertising or a poached patron (Upper Levels); a power cut or a raid (Revolution). The buyer pays up front.
  Nobody can be targeted in their first 3 days or while not connected, one job per rival a day, each job once a week.
- Stolen goods from a hired theft arrive on the buyer's counter at their next opening, marked stolen; insurance
  replaces them for the victim at their next opening, and an alarm, cartel protection or Alert can stop the thieves. Thieves never take a
  machine or a container. Insurance also replaces any mod a raid breaks.
- When a run ends early in Rival Shops, the player opens a new shop with the same trade and perks either way: Freeze
  score keeps their score as it was, out of the race, and bedtime no longer waits for them; Start over counts again from
  the new shop, racing on. A frozen player whose shop fails again is asked again. At the run's end they get their place
  from their score.
- A player who rejoins a Rival Shops run gets their shop back from the host's copy if their own save is missing or differs.
- Rival Shops runs are on the host's list of shops with the co-op shops, each with its day, victory, players and whether it
  ended; an unfinished run continues from its entry, and any run can be deleted there.
- On each shop's first day a go-between comes to the counter and leaves the fixer's number.
- Customers sometimes gossip about rivals' doings; a shop hit by a fixer job may hear who ordered it from customers of a faction that likes it, from the second day on.
- The morning after a Back Channel job, an information dealer offers the shop the name of whoever ordered it, for a price.
  Information dealers in Rival Shops also sell word of who hired the Back Channel against whom. A false informant job makes
  the next intel its target buys false, and the truth comes out on the day the market event starts.
- In Rival Shops the city's market events are the same for every shop on the same lobby day.
- With the Marketplace Requests upgrade, players can post requests on their PC board for rivals to fill. The offer and a
  daily tax are paid up front; the offer comes back if the request runs out, and the items reach the poster's counter.
- The request window finds any item by name. An item only one trade supplies can't be requested while nobody in the run
  holds that trade; the window shows it greyed out and names the trade.
- Water bottles and jugs can be requested empty or full of Basewater, High Quality or Pure water; only full, correctly
  labelled bottles of that grade or better fill a water request.
- A broker fills a request at the poster's next opening for a steep price that rises with each order in the week, when no
  rival should have to.
- Marketplace Additions on the Rival Shops setup, on by default: without it there are no faction orders and no broker.
- A cheated customer in Rival Shops walks out for the rival their faction likes most, whether refunded or not, and for a week
  one customer of that faction a day goes there instead.
- A Scoreboard tab on the calendar screen in Rival Shops lists each shop's cash, starting trade, perks, yesterday's profit
  and score.
- A district mood in Rival Shops: feuds between shops push the district toward turmoil, good trade toward prosperity. While in turmoil
  or prosperity, prices for every shop move each day by 10 to 25%, more the further the mood has gone; many thefts bring a crackdown, a run of raids makes the Revolution bolder. The
  city news in the morning report and the newspaper tells of it, never naming who hired the Back Channel.
- Competing faction orders in Rival Shops: two opposed orders, one card each on every shop's request board, posted only when two
  shops with Marketplace Requests can each supply one side, by trade or by owning the machine that makes the goods. The first
  filled wins, the other is called off, a market event follows and the news reports it.
- Insider Trading (Upper Levels) and Outsider Trading (Lower Levels) at the Back Channel: a price surge or a boycott on goods
  chosen on the phone, starting two days later; the day before, a dealer offers the other shops the tip.
- In Rival Shops every player plays on the host's difficulty without the difficulty screen, and endless mode is not offered.
- A Rival Shops run has a shortest day (5 minutes unless the host sets it): the bedtime timer cannot end a day sooner than
  that after its morning.
- A shop started again after its run ended early starts on the lobby's current day, in its old save slot.
- The Back Channel's parcel service, from day 1: a courier takes goods with your asking prices to a rival's next opening, where
  they are offered like any seller's; what is not bought comes back the next day, for a cut of 15% (at least 50).
- The co-op player list shows in Rival Shops too, with each player's status and a view-only look at their display case.
  It can be dragged anywhere, and the bedtime timer and ready button now sit inside it instead of in a bar of their own.
- The co-op player list has a background slider (Options > Co-op player list > Panel background) and a -/+ button that
  collapses it to the server name and player count. Each player's choice is remembered.
- Getting ready for the night goes through the sleeping bag menu in co-op and Rival Shops: End the night readies you, and
  closing the menu takes it back.
- Hosting, joining and continuing a multiplayer shop show the game's own fade to black, as loading a save does.
- Random trade and Random perks work in Rival Shops runs: each player's own game draws for their shop, and For All Players
  deals them to everyone who joins. Two shops may have the same trade.

- Chat works in Rival Shops. The host's /visit <player> appraisal books the appraisal board's representative for a player.
- Customers talk of a rival's shop as it grows, once at each of four milestones. Only the game's ordinary customers gossip
  or walk out; story characters and augs keep to their own lines.
- On the hosted shops' list the host can duplicate a shop or rename it by clicking its name; in the lobby the host can
  change the save, keeping every connected player.

### Fixed
- Goods put on the counter at an opening count as delivered only once the game saves them, so a reload brings them again.
- Parcels and requests take scratchers and bottled water.
- The Back Channel reads a faction's standing as the game shows it.
- A duplicated Rival Shops run keeps each shop's start value.
- A calendar showing rent due in negative days is corrected when the shop loads.
- A player's own leave no longer shows a disconnect notice, and players go to the menu when the host leaves, as in co-op.
- A join or resync after a save made during the day no longer deletes the host's latest save.
- The game can approve a new mod while Probably Together is running.

## 0.10.4 - 2026-12-17

Protocol 22. Every player needs it, on game version 1.0.1.

### Changed
- Runs on the game's December 10 update (1.0.1.5) and no longer on 1.0.0.
- The night on every player's copy follows the update's night: the reactor feeds the Current Converters, Night Eating takes its share, items in the hidden stash age with the rest, and the Wild favor refund counts the difficulty's favor multiplier.
- Buttons in mod windows (for example paying bills on a mod phone) count for everyone: their saved mod data and cash or reputation changes reach every player. Mod data saved during a trip (for example at a mod's night location) reaches every player too.
- Mod windows opened by an item (for example a mod phone) open only for the player who used it.

### Fixed
- Items sent between players (a solo trip's bag, a new player's storage bay) arrived already destroyed on game 1.0.1.5. Solo trips show the bag again and bring everything carried home; a joining player gets their bay.
- A seller with more offers than the counter holds (the Retired Junker) no longer desyncs the shop: turning the counter's pages goes through the host, so every player sees the same page.
- Ruined machines: the outer section is filled once by the host when a player first opens it, so every player sees the same parts; dismantling asks only the player who used the tool, and their yes dismantles it for everyone.
- A player who rejoins in the middle of a day no longer desyncs on the members' sales ledger.
- A phone call left on through the night no longer makes the other players reload the shop the next morning.
- A departing gunsmith's trade also takes back the security supply permit that comes with their ammunition permit.
- A solo trip to a mod place that gives the night's outing back (for example the Probably More Jobs Rose Garden) no longer uses up a shared outing.

### Added
- The Junker can start a shared shop and can be picked by any player who joins. Its kit goes to that player's bay, Ruined Machine Scrapping entries on Joe Wild's list count as the Junker's, and /retrade gives the entry back.
- The update's new starting perks can be picked and dealt at random in a shop where every player has their own trade:
  - Secret Stash is each taker's own: their Mini Smuggler's Bay goes into their storage bay.
  - Supplier Connection is the shop's: one player holds it and every player's orders arrive sooner.
  - Specialist is the shop's: its extra perk slots are the holder's, and the Wild's Network prices count the holder's trade as their own.
  - Indiscriminate Night Eating Disorder is each holder's own: every holder has their own calorie balance, eats from anything the shop owns at night, and a ZeroChew Tab feeds the balance of the player who takes it.

## 0.10.1 - 2026-11-30

Same protocol (18). Every player needs it.

### Fixed
- An addicted player's withdrawal penalty now applies to every deal at the counter, whoever is at it, and every player's game agrees on it.

## 0.10.0 - 2026-11-27

Protocol 18. Every player needs it.

### Added
- Random trade and Random perks checkboxes on the game's trade and perk screens, for the host's new shop and for players who join. A random trade is drawn from the trades nobody has, Rock Bottom included; random perks spend the game's 3 points with good and bad perks mixed, and Colorful Character's extra slots can bring more perks.
- On a shop where every player has their own trade, the host can set Random trade, Random perks or both to For All Players, which deals them at random to every player who joins. Their screen shows Random ticked and locked; `/retrade` and `/reperk` follow the same rule.
- After loading in, a window shows the player only what was dealt to them at random, and scrolls when the deal is long. Other players are not told.
- A new run keeps what each player was dealt.

## 0.9.22 - 2026-11-22

Same protocol (17). Every player needs it.

### Fixed
- A player's own storage bay keeps taking machines, power blocks included, after a storage bay expansion kit is used on it.

## 0.9.21 - 2026-11-21

Same protocol (17). Only the host needs it.

### Fixed
- After hosting, the single-player load menu no longer shows only the hosted shops until the game restarts.

## 0.9.20 - 2026-11-21

Same protocol (17). Every player needs it.

### Fixed
- A morning no longer reloads the shop because a container's temperature differs by a fraction of a degree.
- A resync later in the day now always reloads, instead of being treated like the night's morning.

## 0.9.19 - 2026-11-21

Same protocol (17). Every player needs it.

### Changed
- When a player's copy came through the night exactly like the server's, the morning now loads in place without "catching up with the shop". Windows stay open, and the shop still reloads as before if anything differed.

## 0.9.18 - 2026-11-21

Same protocol (17). Every player needs it.

### Added
- The host's night steps (services, burglary, janitorial, events, health, debris) are sent to every copy, and the second part of the night is run and compared on every copy.

## 0.9.17 - 2026-11-21

Same protocol (17). Every player needs it.

### Added
- The first shared part of the night (projector, reactor, power, early item steps) now runs on every copy under the server's dice and is compared. On game 0.46D.

## 0.9.16 - 2026-11-21

Same protocol (17). Every player needs it.

### Added
- At nightfall every copy compares a fingerprint of every item with the server's and logs what differs.

### Fixed
- Machines and containers are sent to everybody right before the night, so none start it a tick behind.

## 0.9.15 - 2026-11-20

Same protocol (17). Every player needs it.

### Fixed
- Machine buttons no longer refuse every press ("That control is not there any more") when players' games are in different languages.
- Everyone now hears and sees the counter's bell, not only the player who rang it.

## 0.9.14 - 2026-11-20

Same protocol (17). Only players who want it need it.

### Changed
- A player's storage windows stay open, where they were and on the same tab, through the morning reload and after a resync. Kept per shop on the player's own PC, so a rejoin finds them too.

## 0.9.13 - 2026-11-20

Same protocol (17). Every player needs it.

### Fixed
- A player's copy no longer reloads every few seconds after a purchase when players have different "move bought items to inventory" settings. The buyer's setting now decides where the goods go on every copy.
- Repeated resyncs now wait longer each time (30 s, then 1, 2, 4 minutes) instead of looping.

## 0.9.12 - 2026-11-20

Same protocol (17). Every player needs it.

### Fixed
- Using the Mind Reprogrammer on someone else's unique perk no longer gives the perk to the player who clicked.
- The cassette player no longer changes track on a travelling player's copy, which made machines differ until morning.
- What a player pays Joe Wild for a specialization of their own now counts as theirs in the ledger; the rest of his list stays the shop's.

## 0.9.11 - 2026-11-20

Same protocol (17). Every player needs it.

### Fixed
- Reload replays stay silent without a patch on Unity's audio, following the game's mod rules.

## 0.9.10 - 2026-11-20

Same protocol (17). Every player needs it.

### Fixed
- Every player now sees the customer react to an aimed shotgun, without a resync.
- Buying a trade from Joe Wild no longer gives two starter sets. The buyer gets the game's set in their storage bay; a trade picked at the start still brings its full kit.

## 0.9.9 - 2026-11-20

Same protocol (17). Every player needs it.

### Fixed
- A shot aug's body no longer stays on the floor all day on the other players' copies after a reload.
- A reload no longer plays the whole day's sound effects at once.

## 0.9.8 - 2026-11-20

Same protocol (17). Every player needs it.

### Fixed
- A player's copy no longer reloads every 30 seconds for the rest of the day after a resync. Trade visitors' greetings now replay the same as on the server.
- The status tab and the run summary now show each player their own perks and addictions, plus the shop's, instead of one list for everyone.

## 0.9.7 - 2026-11-19

Same protocol (17). Every player needs it.

### Fixed
- A trade picked by a joining player brings its starting reputation again, counted in that player's ledger row. Its starting cash and rent are not charged to the shop.

## 0.9.6 - 2026-11-19

Same protocol (17). Every player needs it.

### Fixed
- Players no longer keep "catching up with the shop" while Dr. Jackson is at the counter. His stall leaves out the Commissary items only if every player is banned.
- A shop whose founder is banned from the Commissary now gets the Stamp Guide and the Logo Checker once a player who is not banned joins.

## 0.9.5 - 2026-11-19

Same protocol (17). The host needs it; every player needs it for trade picks.

### Fixed
- A hosted shop now starts with its starting reputation, permits and unlocks. Shops already started keep what they have.
- Picking a trade no longer moves the shop's reputation.

## 0.9.4 - 2026-11-18

Same protocol (17). Only the host needs it.

### Fixed
- Short Sleeper: the night's report no longer claims a customer was lost when only the short sleeper went out.

## 0.9.3 - 2026-11-16

Same protocol (17).

### Fixed
- Going back on the host screens shows the previous screen at once, without a one-frame flash.
- The corner button of "Your shops" is now a back arrow, not a cross.

## 0.9.2 - 2026-11-16

Same protocol (17).

### Fixed
- Going back through the host screens no longer shows the bare menu for a moment.

## 0.9.1 - 2026-11-16

Same protocol (17).

### Changed
- The released file no longer contains the test bots and is about half the size.
- The developer console is no longer closed through its library by name.
- The mod's network loops stop when the game stops the mod.
- `<GameVersions>` lists both `0.46D` and `1.0.0`.
- "Your shops" lists save files moved into the hosted folder by hand.

## 0.9.0 - 2026-11-15

Same protocol (17). Follows the game's December 10, 2026 mod rules.

### Changed
- Hosted shops are now kept in a `ProbablyTogether` subfolder of the game's save folder, so the game without the mod never lists or loads them. They are moved there once, the first time "Host a shop" is opened.
- The mod no longer patches the save library, runs threads of its own, starts coroutines on game objects, or patches Unity's audio.

## 0.8.7 - 2026-11-15

Same protocol (17).

### Fixed
- The About window's paragraphs no longer overlap.

## 0.8.6 - 2026-11-15

Same protocol (17).

### Fixed
- Buttons in the new panels are the game's size, evenly spaced, centred, and ordered from least to most drastic action.

## 0.8.5 - 2026-11-15

Same protocol (17).

### Changed
- Join a shop, Disconnected, Mods for this shop, the update notice, About and Leaving your shop now use the game's own panel. Join a shop takes an address pasted with its port.
- The upstream mod's name no longer appears in the game.

## 0.8.4 - 2026-11-15

Same protocol (17). Every player needs it for `/retrade` and `/reperk`.

### Changed
- `/retrade <player>` now offers the player the game's trade screen; nothing changes until they press Continue, and Back keeps everything.
- Joining, loading and starting a shop show a full-screen loading screen in the game's style instead of the mod's small window.

### Added
- `/reperk <player>` lets the founder let a player pick their perks again on the game's perk screen. Kept perks are untouched, dropped perks stop working, and new ones act as a first pick.

### Fixed
- The host now sees why their own perk pick was refused.
- The perk screen no longer opens empty for a player who has never finished a run.

## 0.8.3 - 2026-11-15

Same protocol (17). The host needs it; players should take it.

### Changed
- "Host a shop" shows the PC's local IP address (read-only) and a reminder to port-forward the port (TCP).

### Added
- A test suite that checks all 48 perks in a shop of two.

### Fixed
- Aug Menace: when its holder dies at night, every player now gets the next morning.
- A founder banned from the Commissary no longer closes it for the whole shop.
- Gambling Addiction's lottery unlock and other personal-perk checks now give the same answer on every copy.

## 0.8.2 - 2026-11-15

Same protocol (17). Only the host needs it.

### Changed
- Hosting runs in a new order, all in the game's style: host settings, then "Your shops", then "New shop" with the per-player rules, then the game's own new-game screens. Loading a shop hosts it at once, and Back goes one screen back.
- A shop keeps the rules it was made with; older shops use the rules last used.

## 0.8.1 - 2026-11-15

Same protocol (17).

### Fixed
- Layout fixes on the new host screens: overlapping and clipped text, and the "Start Game" button now reads "Continue".
- Continue on the trade screen looks disabled while waiting for the shop.

## 0.8.0 - 2026-11-15

Protocol 17. Every player needs it.

### Added
- Every player picks their own starting perks once. Each perk is unique to the shop, stacking per holder, or personal, as decided perk by perk; `/perks` lists who has what.
- A perk that would end the run ends its holder instead: they start over in their seat, or leave the shop if away.
- New players go through the game's own trade and perk screens; in older shops everybody picks perks at their next join.
- Hosting uses the game's own Load Game and New Game screens, with rename, duplicate, delete and earlier mornings to continue from.
- A shop whose run ended stays in the list and can be continued from its last or an earlier morning.

### Fixed
- The founder of a new shop no longer gets two fanny packs.
- The items every shop gets when skipping the intro now stay in the shop's storage instead of the founder's bay.
- A customer's own item can no longer be put into a player's storage bay.

## 0.7.6 - 2026-11-15

Protocol 16. Every player needs it.

### Changed
- A trade's visitors and weekly callers ask for its player by name again, with lines that fit the visit (news on the first day, "It's me again" on repeat visits).
- A random customer names a player only when the shop and that player have real standing with the customer's faction (10, 20 and 35 points for a remark, a request and a private offer).

## 0.7.5 - 2026-11-15

Protocol 15. Every player needs it.

### Changed
- A trade's visitors no longer ask for its player by name, except on the trade's first day.
- Customers who know a player are rarer: at most one a day for the shop, only buyers of goods that player has sold to their faction, and only after many such sales. Their private offer no longer gives a discount.
- Added lines are said once for certain and are written to the log.

## 0.7.4 - 2026-11-13

Same protocol (14). Every player needs it.

### Fixed
- Joining after someone moved items inside a storage that sits in their storage bay no longer causes endless reloads.
- A move the server made is applied even if the local game refuses it, instead of costing a reload.

### Changed
- When an item cannot be moved, the log now says which of the game's rules refused it.

## 0.7.3 - 2026-11-13

Same protocol (14). Every player needs it.

### Fixed
- Joe Wild's counter deliveries now land on the shop's counter, not Dr. Jackson's, while a player is at Dr. Jackson's.

## 0.7.2 - 2026-11-12

Same protocol (14). Every player should take it.

### Fixed
- Pressing a button on a chemistry machine with a module in it no longer makes copies appear to differ.
- The host's log always says what differs when a player's machine differs.

## 0.7.1 - 2026-11-12

Protocol 14. Every player needs it.

### Added
- Some customers know a player from that player's standing with their faction: they mention them, ask for them, or make an offer only that player can close.
- The reputation panel shows how much of each faction's standing each player earned.
- Deals made on a trip to Dr. Jackson's count for the traveller in the ledger.

### Changed
- The "X is at the counter" label is gone; the counter now only says when a shotgun is aimed or a customer will deal with one player only.

## 0.7.0 - 2026-11-12

Protocol 13. Every player needs it.

### Added
- The founder can use `/retrade <player>` to let a player give up their trade and pick again, and `/remove <player>` to remove an offline player for good. Only while the shop is closed; the trade's machines, kit, Joe Wild entries, permits and cartel ties go with it.
- A kit remembers which items it was, so a trade that leaves takes exactly those.
- A ledger tracks each player's cash in and out, goods sold and bought, and faction standing earned; `/ledger` prints it. A deal counts for the player who put the item on the counter.

## 0.6.2 - 2026-11-12

Protocol 12. Every player needs it.

### Fixed
- The Commissary's credit and stock are now shared: what one player spends on a trip is gone for the next.
- "Redeem all" on a trip now redeems what the traveller carries, and the server redeems what lies in the shop for everybody.

## 0.6.1 - 2026-11-12

Same protocol (11). Only the host needs it.

### Fixed
- A phone call left open when the night starts no longer makes players reload in a loop the next morning. The server hangs up open calls at nightfall and ends calls nobody holds.
- The host log no longer warns about "unexpected sys.ping" every ten seconds.

## 0.6.0 - 2026-11-12

Protocol 11. Every player needs it.

### Added
- In shops where everyone goes out alone, each player has their own wound, treated, healed and reported separately. Older shops start everyone from the shop's one wound.
- Every replayed action records which player did it.

### Changed
- A customer who asks for a player now says so in separate lines, paced like the game's conversations.

## 0.5.2 - 2026-11-12

Same protocol (10).

### Fixed
- Joe Wild's window now opens for a player at home while the host is at Dr. Jackson's.
- A travelling player's game no longer runs the shop's chemistry by itself.
- A travelling player's bag copy no longer logs a warning at every trip start.

### Added
- Desync reports now show both sides' conversations and each machine's fingerprint.

## 0.5.1 - 2026-11-11

Protocol 10. Every player needs it.

### Added
- A trade bought through Joe Wild brings its starting kit into the buyer's storage bay.
- A trade bought through Joe Wild has no scripted visitors; its weekly supplier still comes.
- Buying a new trade is refused while anyone is out on a trip.

### Changed
- Kit items that find no room anywhere are turned into cash, with a notice, instead of being lost.

## 0.5.0 - 2026-11-11

Protocol 9. Every player needs it.

### Added
- Joe Wild's trade entries are personal: a held trade's entries can only be bought by its holder, and buying an unheld trade's entry makes the buyer its holder. The list says who holds what.
- The rest of Joe Wild's list stays the shop's.
- A trade's weekly supplier comes for its holder and greets them.

### Fixed
- Weekly trade suppliers are now really tied to a player's trade.

## 0.4.9 - 2026-11-11

Protocol 8. Every player needs it.

### Changed
- Coming home from a trip no longer reloads the shop: the shop stays live underneath while a player is out.
- A player's deals at Dr. Jackson's now count for the shop.
- The shop's cash updates live on a traveller's screen.
- Customers who come for a player's trade now say so in their own words, replacing the on-screen notice.

## 0.4.8 - 2026-11-11

Protocol 7. Every player needs it.

### Added
- When a copy disagrees with the server, both sides are saved to a report in the shop's `desync-reports` folder and the log names what differed.
- Differences a copy sits out (at night, during trips) are reported too, at most once a minute.

### Fixed
- The host's spending on a trip now reaches the players as the full amount.
- The replay check no longer asks for a reload at night or while someone is out.

## 0.4.7 - 2026-11-11

Protocol 6. Every player needs it.

### Added
- A trade's scripted customers come for the player who holds it, on a calendar counted from when they picked it (the chemist's cartel, the fence's contact, the gunsmith's first buyers, the junker's introduction).
- Weekly trade suppliers come when any player holds that trade.
- A customer who came for a trade is announced with the player's name at the counter.

## 0.4.6 - 2026-11-11

Same protocol (5).

### Fixed
- Opening the Clientele panel before opening no longer makes customers differ from the start of the day.

## 0.4.5 - 2026-11-11

Same protocol (5).

### Fixed
- The first player to pick a trade no longer closes the pick window for everyone.
- A player is asked for a trade again right after rejoining or a reload.
- A host who picks through the window has it closed once the pick is in.

## 0.4.4 - 2026-11-11

Same protocol (5).

### Fixed
- In a hosted shop, chemistry (heating, cooling, reactions, the fridge) now runs all the time, not only while the host is out.
- A hosted shop now sends temperatures and liquid contents to players, every second.
- Hopper runs scheduled by the server are no longer dropped on a host.

## 0.4.3 - 2026-11-11

Same protocol (5).

### Fixed
- The host's sales at Dr. Jackson's no longer cause reload storms. Their effects are sent when the host is home, and copies no longer reload by themselves at night or while someone is out.
- Coming home at night after a reload no longer shows the morning report and an open shutter.
- Players at the dump on the same night no longer find the same items.

## 0.4.2 - 2026-11-11

Same protocol (5).

### Fixed
- Another player's drop no longer knocks the item out of your hand.

### Added
- An item another player is holding cannot be picked up until they let go.

## 0.4.1 - 2026-11-10

Same protocol (5).

### Fixed
- "Start a new run" keeps the players' seats; everyone gets a new storage bay and picks a trade again.
- The calendar and the morning screen show the scaled rent that is actually charged.
- Joe Wild's menu opens on the caller's screen, not the host's, while the host is at Dr. Jackson's.

### Added
- Every new storage bay comes with a fanny pack; a bag in another player's bay cannot be taken on a trip.
- The host's Leave prompt offers "Step away (the shop stays open)", "Close the server" and "Keep playing".

## 0.4.0 - 2026-11-10

Protocol 5. Every player needs it. Older saves load.

### Added
- Players are remembered with a permanent seat, matched by Steam id; `maxPlayers` caps seats, not connections.
- Rent and customers scale with the shop's players, connected or not (`rentPercentPerPlayer`, `customersPerPlayer`; default +50% rent and +2 customers per extra player).
- Each player gets a storage bay only they can open.
- Each player picks one trade; its kit goes into their bay and its machines are theirs alone.
- The Host window has the two scaling settings and a switch for bays and trades (`playerOwnership`).

### Fixed
- The protocol number is now checked, so mismatched builds can no longer join each other.

## 0.3.2 - 2026-11-10

Same protocol (4).

### Changed
- Clearing the counter at home while the host is out now works, including while the host is at Dr. Jackson's.

### Added
- Test tools for setting up a shop's state and starting tests from any save.

## 0.3.1 - 2026-11-10

Protocol 4. Every player needs it.

### Added
- The host can go out alone too when outings are individual, while players at home keep playing the shop.
- At Dr. Jackson's, players at home keep working on copies of the counters while the host uses the real ones.
- Each player in the shop at closing time gets one night trip when outings are individual.

### Changed
- With individual outings on, there is no group trip any more.
- The host cannot step out while on a night trip.

## 0.3.0 - 2026-11-10

Protocol 3. Not compatible with the upstream mod's clients or servers.

### Added
- Individual night outings (server setting, off by default): each player's trip is private and reconciled on return.
- The Host window can pick a saved shop or start a new one with scenario, difficulty, skip intro and endless.
- Instant counter takeover (`counterTakeoverSeconds`, default 1).
- A warning when the upstream mod is also turned on.
- The host can step out without closing the shop, then rejoin or stop hosting.
- A step-away key (C, rebindable) hands the counter over.
- "Host a shop" on the main menu: this game becomes the server and the host plays in it.
- Other players see a dragged item as a ghost under the dragger's hand.
- Host mode (`--br-host`) runs the server and the host's game in one process.
- Launchers for hosting and test joins.

### Fixed
- The per-player customer bonus counts the host as running the current version.
- The day can end and the map closes again after game update 1.0.0.12.

### Removed
- The public server list, the server announce, the rent buttons and upstream branding.

### Changed
- Rebuilt from the upstream mod 0.2.8 as a buildable source tree.
