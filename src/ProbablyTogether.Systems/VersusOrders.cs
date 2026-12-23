using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// What the city's market does when a side wins: one of the game's events, or a price shift.
public sealed class VsOrderOutcome
{
	public string eventId = "";

	public List<VsMarketNeg> shifts = new List<VsMarketNeg>();

	public string shiftName = "";

	public int duration = 2;

	/// The paper's lines; {0} is the winning shop.
	public string headline = "";

	public string body = "";
}

/// One side of a pair: a faction's order, one card on the board for one kind of goods. The goods come from one trade
/// group (the game's SpecialistHelper groups), never a generalist one.
public sealed class VsOrderSide
{
	public string faction = "";

	public string group = "";

	public string requester = "";

	public string title = "";

	public string desc = "";

	public string item = "";

	public int count = 1;

	/// The game's machines that make the goods (item identifiers); a shop owning one supplies the side without the
	/// trade group. Empty for goods only a supplier or a kit gives.
	public string[] machines = new string[0];

	/// The reward: this percent of the goods' value.
	public int pay = 175;

	public int rep = 6;

	public VsOrderOutcome win = new VsOrderOutcome();
}

public sealed class VsOrderPair
{
	public string key = "";

	public VsOrderSide a = new VsOrderSide();

	public VsOrderSide b = new VsOrderSide();

	public string lapseHeadline = "";

	public string lapseBody = "";

	public VsOrderSide Side(string s)
	{
		return (s == "b") ? b : a;
	}
}

/// A posted pair on the host (orders.json).
public sealed class VsOrderRecord
{
	public string id = "";

	public string key = "";

	public int lobbyDay;

	public int expires;

	/// open, won, lapsed.
	public string state = "open";

	public string side = "";

	public string winner = "";

	public int winnerPlayer = -1;

	/// The shops the pair was matched to when posted: one for each side.
	public string shopA = "";

	public string shopB = "";
}

public sealed class VsOrderShop
{
	public string key = "";

	public string name = "";

	public string trade = "";

	public List<string> groups = new List<string>();

	/// The report's version: 0 from older copies, which send no machines and no Marketplace Requests.
	public int v;

	public List<string> machines = new List<string>();

	public bool requests;
}

/// A copy to the host: its trade and the trade groups it has, its own and those opened through Joe Wild; from version
/// 2, also the production machines it owns and whether it has Joe Wild's Marketplace Requests.
public sealed class MsgVsOrderTrades
{
	public string trade = "";

	public List<string> groups = new List<string>();

	public int v;

	public List<string> machines = new List<string>();

	public bool requests;
}

/// What a shop of the run can supply, as the host matches pairs to it.
public sealed class VsOrderSupply
{
	public string name = "";

	public HashSet<string> groups = new HashSet<string>(StringComparer.Ordinal);

	public HashSet<string> machines = new HashSet<string>(StringComparer.Ordinal);

	/// Joe Wild's Marketplace Requests: only such a shop can fill a faction's card.
	public bool requests;

	public override string ToString()
	{
		return name + ": " + string.Join(",", groups) + ((machines.Count > 0) ? (" +" + string.Join(",", machines)) : "") + (requests ? "" : " (no requests)");
	}
}

/// Host to every copy: how a pair ended.
public sealed class MsgVsOrderResult
{
	public string id = "";

	public string key = "";

	/// won, lapsed.
	public string state = "";

	public string side = "";

	public string winner = "";

	public int winnerPlayer = -1;
}

/// Versus: competing faction orders. Every few lobby days the host posts a pair of opposed faction orders on every
/// shop's PC board, as the game's own StoreRequests (through VersusRequests). The first shop to fill either side gets
/// the game's reward; the other side is called off everywhere, a matching market event follows for every shop, and
/// the paper reports it. A pair nobody fills lapses. The two sides ask for different trades' goods, and a pair is only
/// posted when two different shops, each with Joe Wild's Marketplace Requests, can supply one side each: through the
/// side's trade group, or by owning a machine that makes its goods.
public static class VersusOrders
{
	internal const string KTrades = "vs.order.trades";

	internal const string KResult = "vs.order.result";

	/// Lobby days a pair stays on the boards.
	internal const int Days = 3;

	internal const int MinGap = 3;

	internal const int MaxGap = 6;

	internal const int FirstDay = 3;

	internal const int MinReward = 40;

	/// Posted pairs whose shops count as recent when matching the next one.
	internal const int RecentPairs = 2;

	/// The trades report's version this copy sends (MsgVsOrderTrades.v).
	internal const int ReportVersion = 2;

	/// Seconds between this copy's looks for a changed report.
	internal const float ReportEvery = 10f;

	private static readonly Random rng = new Random();

	// Host
	private static readonly List<VsOrderRecord> records = new List<VsOrderRecord>();

	private static readonly Dictionary<string, VsOrderShop> shops = new Dictionary<string, VsOrderShop>(StringComparer.Ordinal);

	private static int nextPost;

	private static string lastKey = "";

	private static string runId;

	/// The run's leftover cards were tidied once.
	private static bool tidied;

	// This copy
	private static bool wasUp;

	private static int reportedDay = -1;

	private static string reported = "";

	private static bool reportedRequests;

	private static float nextReportLook;

	private static readonly HashSet<string> seenPairs = new HashSet<string>(StringComparer.Ordinal);

	public static int PairsPosted;

	public static int OrdersFilled;

	public static int OrdersCalledOff;

	public static int OrdersRefused;

	public static int OrdersLapsed;

	public static int MarketEvents;

	public static int NewsPosted;

	public static int TradesReported;

	public static int TradesHeard;

	public static int PairsSeen;

	public static int ResultsSeen;

	public static int OurFills;

	public static string LastPair = "";

	public static string LastWinner = "";

	public static string LastEvent = "";

	public static string LastNews = "";

	public static string LastGroups = "";

	public static string LastMachines = "";

	public static bool LastRequests;

	internal static IReadOnlyList<VsOrderRecord> Records => records;

	/// The lobby day the host posts its next pair from; 0 until the host has planned one.
	internal static int NextPost => nextPost;

	private static int LobbyDay => Versus.Rules?.lobbyDay ?? 1;

	[SystemInit]
	internal static void Init()
	{
		Versus.RegisterKind(KTrades, ServerTrades, null);
		Versus.RegisterKind(KResult, null, ClientResult);
	}

	private static void EnsureRun()
	{
		string text = Versus.RunKey;
		if (text == runId)
		{
			return;
		}
		runId = text;
		records.Clear();
		shops.Clear();
		seenPairs.Clear();
		nextPost = 0;
		lastKey = "";
		tidied = false;
		wasUp = false;
		reportedDay = -1;
		reported = "";
		reportedRequests = false;
		nextReportLook = 0f;
		if (Net.LinkServer)
		{
			Load();
		}
	}

	// ---- The pairs

	private static VsOrderOutcome Event(string id, int duration, string headline, string body)
	{
		return new VsOrderOutcome
		{
			eventId = id,
			duration = duration,
			headline = headline,
			body = body
		};
	}

	private static VsOrderOutcome Shift(string name, int duration, string headline, string body, params VsMarketNeg[] shifts)
	{
		return new VsOrderOutcome
		{
			shiftName = name,
			shifts = shifts.ToList(),
			duration = duration,
			headline = headline,
			body = body
		};
	}

	private static VsMarketNeg N(string type, int value)
	{
		return new VsMarketNeg
		{
			type = type,
			value = value
		};
	}

	/// The table of opposed orders. Each side asks for one kind of goods from its trade group, and the two sides' groups
	/// differ. Counts are about a day or two of that trade's work; pay is a percent of the goods' value. Text is English
	/// here and translated where it is shown. A side's machines are those whose own code makes its goods: the ammo press
	/// (rounds and shells), the bottle printer (bottles), the furnace (ingots), the hydroponic bay (fruit and caps), the
	/// animal cage (meat), the chem finisher (dust and pills), the recycler (scrap from junk), the RAS (caviar) and the
	/// printer (pistol frames).
	internal static readonly List<VsOrderPair> Pairs = new List<VsOrderPair>
	{
		new VsOrderPair
		{
			key = "launch",
			a = new VsOrderSide
			{
				faction = "FACTION_UPPER_LEVEL",
				group = "water",
				requester = "The launch committee",
				title = "Product launch party",
				desc = "An Upper Levels brand unveils its new line tonight, and its guest of honour will drink nothing that came out of a station tap. The committee wants a sealed bottle of premium water for the head table.",
				item = "bottled_water_premium",
				count = 1,
				pay = 170,
				rep = 6,
				win = Shift("Launch party glow", 2, "Launch party a glittering success", "Thanks to {0}, not a glass ran dry at the Upper Levels launch. By morning every guest who mattered was showing off the new line, and anyone who could afford it was rushing to keep up.", N("LUXURY_ITEM", 30), N("TREAT", 20))
			},
			b = new VsOrderSide
			{
				faction = "FACTION_REVOLUTION",
				group = "gunsmith",
				requester = "A cell of the Revolution",
				title = "Crash the party",
				desc = "The Upper Levels pour water like wine at a party while the Lower Levels ration theirs. The Revolution means to spoil the evening, and its cell wants pistol rounds.",
				item = "small_pistol_ammo",
				machines = new string[1] { "ammo_press" },
				count = 12,
				pay = 190,
				rep = 6,
				win = Event("lower_level_mob_justice", 2, "Launch party crashed", "Revolutionaries armed by {0} stormed the Upper Levels launch last night, and guests fled in their finery. By morning the Lower Levels were braced for reprisals, and nobody who could find a weapon was going without one.")
			},
			lapseHeadline = "Launch party passes quietly",
			lapseBody = "The Upper Levels launch went ahead with a thin guest list and thinner refreshments. The Revolution, it seems, could not find the rounds to object."
		},
		new VsOrderPair
		{
			key = "water",
			a = new VsOrderSide
			{
				faction = "FACTION_LOWER_LEVEL",
				group = "water",
				requester = "The free water drive",
				title = "Free water drive",
				desc = "Whole corridors of the Lower Levels have run dry. Volunteers are handing out water door to door and need bottles to give.",
				item = "bottled_water",
				machines = new string[1] { "bottle_printer" },
				count = 8,
				pay = 170,
				rep = 7,
				win = Shift("Free water", 2, "The dry corridors drink", "Supplied by {0}, volunteers went door to door through the driest corridors of the Lower Levels. With free bottles in every kitchen, few residents are in a hurry to pay for more.", N("WATER", -20), N("WATER_RATION", -20))
			},
			b = new VsOrderSide
			{
				faction = "FACTION_UPPER_LEVEL",
				group = "junker",
				requester = "A bottling company",
				title = "Private pumping line",
				desc = "An Upper Levels bottler means to sink its own pumps into the Lower Levels main and sell the dry corridors their own water back. It needs metal ingots for the pump housings.",
				item = "metal_ingot",
				machines = new string[1] { "furnace" },
				count = 5,
				pay = 180,
				rep = 6,
				win = Event("water_treatment_breakdown", 2, "Bottler taps the main", "Its pumps built with metal from {0}, the bottler has been drawing on the Lower Levels main day and night. Engineers at the central Water Treatment Plant say their own pumps cannot keep up, and something is bound to give.")
			},
			lapseHeadline = "The water stays where it is",
			lapseBody = "The free water drive packed up its tables early, and the bottler's pump plans went back in the drawer. Neither found a shop to supply them."
		},
		new VsOrderPair
		{
			key = "kitchen",
			a = new VsOrderSide
			{
				faction = "FACTION_LOWER_LEVEL",
				group = "farmer",
				requester = "The soup kitchen",
				title = "Soup kitchen",
				desc = "The Lower Levels soup kitchen feeds the out-of-work, and its pots are nearly empty. It needs Nutrifruit, and plenty of it.",
				item = "nutrifruit",
				machines = new string[1] { "hydroponic" },
				count = 20,
				pay = 190,
				rep = 7,
				win = Shift("Full bellies", 2, "The soup kitchen feeds the Lower Levels", "With Nutrifruit from {0}, the soup kitchen served a hot meal to anyone who joined the queue. Plenty of families went home full, and their grocery credits stayed in their pockets.", N("FOOD", -15))
			},
			b = new VsOrderSide
			{
				faction = "FACTION_BLACK_MARKET",
				group = "rancher",
				requester = "A dealer's table",
				title = "Smugglers' banquet",
				desc = "The Black Market's bosses are holding a banquet to settle old scores. Nobody at that table will touch PEAT: they want fresh meat, butchered this week.",
				item = "raw_meat",
				machines = new string[1] { "animal_cage" },
				count = 2,
				pay = 150,
				rep = 6,
				win = Event("seedShortage", 2, "Bosses feast, the Lower Levels go short", "Supplied by {0}, the Black Market's banquet ran late into the night. Its guests left with more than dinner: the same night, a hydroponic farm's seed store was emptied, and nobody believes that was a coincidence.")
			},
			lapseHeadline = "No feast, no soup",
			lapseBody = "The soup kitchen served thin broth, and the bosses settled their scores over cold PEAT. Neither found a supplier in time."
		},
		new VsOrderPair
		{
			key = "clinic",
			a = new VsOrderSide
			{
				faction = "FACTION_LOWER_LEVEL",
				group = "water",
				requester = "The Lower Levels Clinic",
				title = "Clinic water",
				desc = "A fever is going round the Lower Levels, and the Clinic is turning the sick away. It needs clean bottled water to keep its patients alive.",
				item = "bottled_water",
				machines = new string[1] { "bottle_printer" },
				count = 8,
				pay = 170,
				rep = 7,
				win = Shift("Clinic stocked", 2, "The clinic opens its doors", "With clean water from {0}, the Lower Levels Clinic treated a queue that wound around the corner, free of charge. For once, the sick have somewhere to go besides the pharmacy counter.", N("MEDICAL", -20))
			},
			b = new VsOrderSide
			{
				faction = "FACTION_REVOLUTION",
				group = "chemist",
				requester = "A cell of the Revolution",
				title = "Dream Dust stash",
				desc = "The Revolution pays its fighters in Dream Dust when it has nothing else to pay them with, and wants a fresh stash cooked.",
				item = "dream_dust",
				machines = new string[1] { "chem_finisher" },
				count = 12,
				pay = 190,
				rep = 6,
				win = Event("oxymoreWave", 2, "The stash goes missing", "{0} cooked the Revolution's stash, and not all of it reached the fighters. What went missing was sold on alongside Oxymore, and the clinics report a wave of overdoses.")
			},
			lapseHeadline = "The clinic and the cell go without",
			lapseBody = "The clinic kept turning the sick away, and the Revolution's fighters went unpaid. Neither found a supplier."
		},
		new VsOrderPair
		{
			key = "crackdown",
			a = new VsOrderSide
			{
				faction = "FACTION_SECURITY",
				group = "gunsmith",
				requester = "The precinct",
				title = "Crackdown",
				desc = "Station Security plans a sweep of the dealers' corners and needs shotgun shells for its raiding parties.",
				item = "shotgun_ammo",
				machines = new string[1] { "ammo_press" },
				count = 6,
				pay = 180,
				rep = 6,
				win = Shift("Crackdown", 2, "Dealers' corners swept", "Equipped by {0}, Station Security swept the dealers' corners overnight. The dealers who slipped the net are said to be getting rid of their stock at any price before the next raid.", N("NARCOTIC", -30))
			},
			b = new VsOrderSide
			{
				faction = "FACTION_BLACK_MARKET",
				group = "farmer",
				requester = "A smuggler",
				title = "Smuggling run",
				desc = "Word is that Security is about to strike. The Black Market wants one last load of Dream Caps moved off the grow-racks before it does.",
				item = "dream_cap",
				machines = new string[1] { "hydroponic" },
				count = 10,
				pay = 180,
				rep = 6,
				win = Shift("The run got through", 2, "The smugglers got through", "{0} loaded the run, and it slipped past every checkpoint before the sweep. The Black Market is pleased with itself, and its dealers are charging like it.", N("NARCOTIC", 30))
			},
			lapseHeadline = "No crackdown, no run",
			lapseBody = "Security postponed its sweep for want of shells, and the smugglers never loaded their run. The dealers' corners carry on as before."
		},
		new VsOrderPair
		{
			key = "tower",
			a = new VsOrderSide
			{
				faction = "FACTION_UPPER_LEVEL",
				group = "gunsmith",
				requester = "A developer",
				title = "Clear the block",
				desc = "An Upper Levels developer means to raise a new tower on a Lower Levels block, and the families living there will not move. Its hired guards want shotgun shells to move them.",
				item = "shotgun_ammo",
				machines = new string[1] { "ammo_press" },
				count = 6,
				pay = 180,
				rep = 6,
				win = Event("construction_project", 3, "The tower goes up", "With the block cleared by guards armed by {0}, the developer broke ground on the new tower. Every crew and every sheet of metal on the station seems to be spoken for, and smaller builders are left waiting.")
			},
			b = new VsOrderSide
			{
				faction = "FACTION_LOWER_LEVEL",
				group = "junker",
				requester = "The repair crews",
				title = "Hold the block",
				desc = "The Lower Levels repair crews mean to patch up the block the developer wants and bar it against the developer's guards. They need scrap metal, and a lot of it.",
				item = "scrap_metal",
				machines = new string[1] { "recycler" },
				count = 20,
				pay = 190,
				rep = 7,
				win = Event("miningExpeditionReturn", 2, "The block holds", "Kept in scrap by {0}, the repair crews patched and barred the block before the developer's guards arrived. With the tower stalled, the mining haul ordered for it has lost its buyer.")
			},
			lapseHeadline = "No tower, no repairs",
			lapseBody = "The developer's guards never came, and the block is still patched with tape. Neither the developer nor the repair crews found a supplier."
		},
		new VsOrderPair
		{
			key = "strike",
			a = new VsOrderSide
			{
				faction = "FACTION_UPPER_LEVEL",
				group = "aquaculture",
				requester = "The gala committee",
				title = "Charity gala",
				desc = "The Upper Levels hold a charity gala while the crews strike below. A jar of caviar is expected at the head table.",
				item = "caviar",
				machines = new string[1] { "ras" },
				count = 1,
				pay = 180,
				rep = 6,
				win = Shift("Gala season", 2, "The gala dazzles", "Catered by {0}, the Upper Levels gala raised a modest sum for charity and an immodest amount of envy. Everyone who missed it now wants whatever the guests were seen with.", N("LUXURY_ITEM", 30))
			},
			b = new VsOrderSide
			{
				faction = "FACTION_LOWER_LEVEL",
				group = "chemist",
				requester = "The strike fund",
				title = "Strike fund",
				desc = "The striking crews hold the picket line around the clock and need caffeine pills to stay awake on it.",
				item = "caffeine_pill",
				machines = new string[1] { "chem_finisher" },
				count = 20,
				pay = 190,
				rep = 7,
				win = Shift("The strike holds", 2, "The strike holds", "Kept awake by {0}, the picket held for another night. With the crews out, deliveries have stalled, and the kitchens and drink stalls of the Lower Levels are running low.", N("FOOD", 15), N("BREVAGE", 25))
			},
			lapseHeadline = "Gala and strike fizzle",
			lapseBody = "The gala was called off for want of caterers, and the picket went home to sleep. Neither the gala committee nor the strike fund found a supplier."
		},
		new VsOrderPair
		{
			key = "militia",
			a = new VsOrderSide
			{
				faction = "FACTION_REVOLUTION",
				group = "gunsmith",
				requester = "A cell of the Revolution",
				title = "Arm the militia",
				desc = "The Revolution is arming a neighborhood militia and wants pistols to hand out.",
				item = "handmade_pistol",
				machines = new string[1] { "printer" },
				count = 2,
				pay = 180,
				rep = 6,
				win = Event("lower_level_mob_justice", 2, "A militia walks the Lower Levels", "Armed by {0}, a Revolution militia now patrols the Lower Levels and settles disputes its own way. Residents who do not trust it are arming themselves.")
			},
			b = new VsOrderSide
			{
				faction = "FACTION_SECURITY",
				group = "water",
				requester = "The precinct",
				title = "Garrison water",
				desc = "Station Security is moving a garrison into the Lower Levels and will not have its men drinking from the corridor taps. It needs bottled water to hold the blocks.",
				item = "bottled_water",
				machines = new string[1] { "bottle_printer" },
				count = 8,
				pay = 170,
				rep = 6,
				win = Shift("Weapons seized", 2, "The garrison holds the Lower Levels", "Watered by {0}, the garrison went door to door and seized every weapon it found. Plenty of the confiscated guns have since turned up for sale, and nobody at the precinct will say how.", N("WEAPON", -20), N("AMMUNITION", -20))
			},
			lapseHeadline = "Neither militia nor garrison",
			lapseBody = "The Revolution and Security both went without, and the Lower Levels stay as they were."
		}
	};

	internal static VsOrderPair PairOf(string key)
	{
		return Pairs.FirstOrDefault((VsOrderPair p) => p.key == key);
	}

	private static string FactionName(string id)
	{
		try
		{
			string text = (Game.Store != null) ? StoreReputation.GetFactionNameByID(id) : null;
			if (!string.IsNullOrEmpty(text) && text != "NONE")
			{
				return text;
			}
		}
		catch
		{
		}
		return id;
	}

	// ---- Trades: each copy reports what it can supply

	/// This copy's trade groups: its own trade's and those it opened through Joe Wild.
	internal static List<string> LocalGroups()
	{
		List<string> list = new List<string>();
		try
		{
			foreach (string key in SpecialistHelper.GroupOwners.Keys)
			{
				if (SpecialistHelper.IsOwnGroup(key) || SpecialistHelper.IsGroupOpened(key))
				{
					list.Add(key);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: reading our trade groups threw: " + ex.Message);
		}
		return list;
	}

	/// Every machine a side of the table names.
	internal static HashSet<string> ProductionMachines()
	{
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		foreach (VsOrderPair pair in Pairs)
		{
			hashSet.UnionWith(pair.a.machines);
			hashSet.UnionWith(pair.b.machines);
		}
		return hashSet;
	}

	/// The table's machines this copy owns, placed or in storage, leaving out those another player's exclusive trade
	/// locks here.
	internal static List<string> LocalMachines()
	{
		List<string> list = new List<string>();
		try
		{
			EmporiumEntry instance = EmporiumEntry.Instance;
			if (instance == null)
			{
				return list;
			}
			HashSet<string> wanted = ProductionMachines();
			foreach (GameItem item in instance.GetAllOwnedItems())
			{
				if (item != null && item.identifier != null && wanted.Contains(item.identifier) && !list.Contains(item.identifier) && VersusTrades.MachineRefusal(item) == null)
				{
					list.Add(item.identifier);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: reading our machines threw: " + ex.Message);
		}
		list.Sort(StringComparer.Ordinal);
		return list;
	}

	/// A trade's own groups, for a shop that has not reported.
	internal static List<string> GroupsOfTrade(string trade)
	{
		List<string> list = new List<string>();
		if (!Enum.TryParse<NewGameData.StartType>(trade ?? "", ignoreCase: true, out NewGameData.StartType result))
		{
			return list;
		}
		foreach (KeyValuePair<string, NewGameData.StartType[]> groupOwner in SpecialistHelper.GroupOwners)
		{
			if (Array.IndexOf(groupOwner.Value, result) >= 0)
			{
				list.Add(groupOwner.Key);
			}
		}
		return list;
	}

	/// Tells the host what this copy can supply; unless forced, only when it changed since the last report.
	private static void Report(bool force)
	{
		PlayerStore store = Game.Store;
		if (store == null)
		{
			return;
		}
		MsgVsOrderTrades msgVsOrderTrades = new MsgVsOrderTrades
		{
			trade = store.startType.ToString(),
			groups = LocalGroups(),
			v = ReportVersion,
			machines = LocalMachines(),
			requests = VersusRequests.Unlocked()
		};
		string text = msgVsOrderTrades.trade + "|" + string.Join(",", msgVsOrderTrades.groups) + "|" + string.Join(",", msgVsOrderTrades.machines) + "|" + msgVsOrderTrades.requests;
		reportedRequests = msgVsOrderTrades.requests;
		if (!force && text == reported)
		{
			return;
		}
		reported = text;
		TradesReported++;
		LastGroups = string.Join(",", msgVsOrderTrades.groups);
		LastMachines = string.Join(",", msgVsOrderTrades.machines);
		LastRequests = msgVsOrderTrades.requests;
		Log.Info("versus: telling the host what we supply: " + msgVsOrderTrades.trade + " [" + LastGroups + "], machines [" + LastMachines + "], marketplace requests " + LastRequests);
		Versus.ToHost(KTrades, msgVsOrderTrades);
	}

	private static string ShopKey(VsRow row)
	{
		return (row.steam != 0L) ? ("s" + row.steam.ToString(CultureInfo.InvariantCulture)) : ("p" + row.player.ToString(CultureInfo.InvariantCulture));
	}

	private static void ServerTrades(int from, JToken d)
	{
		EnsureRun();
		MsgVsOrderTrades m = Wire.To<MsgVsOrderTrades>(d);
		VsRow vsRow = Versus.Row(from);
		if (m == null || vsRow == null)
		{
			return;
		}
		TradesHeard++;
		string key = ShopKey(vsRow);
		List<string> list = Tidied(m.groups);
		List<string> list2 = Tidied(m.machines);
		if (shops.TryGetValue(key, out var value) && value.trade == m.trade && value.groups.SequenceEqual(list) && value.v == m.v && (value.machines ?? new List<string>()).SequenceEqual(list2) && value.requests == m.requests)
		{
			return;
		}
		shops[key] = new VsOrderShop
		{
			key = key,
			name = vsRow.name,
			trade = m.trade ?? "",
			groups = list,
			v = m.v,
			machines = list2,
			requests = m.requests
		};
		Log.Info("versus: " + vsRow.name + " can supply " + m.trade + " [" + string.Join(",", list) + "], machines [" + string.Join(",", list2) + "], marketplace requests " + ((m.v >= ReportVersion) ? m.requests.ToString() : "not reported (an older copy)"));
		Save();
	}

	private static List<string> Tidied(List<string> ids)
	{
		return (ids ?? new List<string>()).Where((string g) => !string.IsNullOrEmpty(g)).Distinct().OrderBy((string g) => g, StringComparer.Ordinal).ToList();
	}

	/// The trade groups of every shop in the run, reported or from its starting trade.
	internal static List<KeyValuePair<string, HashSet<string>>> ShopGroups()
	{
		return ShopSupplies().Select((VsOrderSupply s) => new KeyValuePair<string, HashSet<string>>(s.name, s.groups)).ToList();
	}

	/// What every shop in the run can supply. A shop that has not reported has its starting trade's groups; one whose
	/// copy does not report Marketplace Requests has it if it posted a request of its own this run.
	internal static List<VsOrderSupply> ShopSupplies()
	{
		List<VsOrderSupply> list = new List<VsOrderSupply>();
		foreach (VsRow item in Versus.Board)
		{
			if (item.retired || item.state == "over")
			{
				continue;
			}
			VsOrderSupply vsOrderSupply = new VsOrderSupply
			{
				name = item.name
			};
			if (shops.TryGetValue(ShopKey(item), out var value))
			{
				vsOrderSupply.groups.UnionWith(value.groups);
				vsOrderSupply.machines.UnionWith(value.machines ?? new List<string>());
				vsOrderSupply.requests = (value.v >= ReportVersion) ? value.requests : VersusRequests.HasPosted(item.player, item.steam);
			}
			else
			{
				vsOrderSupply.groups.UnionWith(GroupsOfTrade(item.spec));
				vsOrderSupply.requests = VersusRequests.HasPosted(item.player, item.steam);
			}
			list.Add(vsOrderSupply);
		}
		return list;
	}

	/// Whether a shop can supply a side: it has the side's trade group or owns a machine that makes its goods.
	internal static bool Supplies(VsOrderSide s, VsOrderSupply shop)
	{
		return shop.groups.Contains(s.group) || s.machines.Any(shop.machines.Contains);
	}

	/// The shops that can supply a side and fill its card: those with Marketplace Requests that supply it.
	internal static List<int> Suppliers(VsOrderSide s, List<VsOrderSupply> supplies)
	{
		List<int> list = new List<int>();
		for (int i = 0; i < supplies.Count; i++)
		{
			if (supplies[i].requests && Supplies(s, supplies[i]))
			{
				list.Add(i);
			}
		}
		return list;
	}

	/// The shops of the last few posted pairs.
	private static HashSet<string> RecentShops()
	{
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		foreach (VsOrderRecord item in records.Skip(Math.Max(0, records.Count - RecentPairs)))
		{
			hashSet.Add(item.shopA ?? "");
			hashSet.Add(item.shopB ?? "");
		}
		hashSet.Remove("");
		return hashSet;
	}

	/// Two different shops for a pair, side a's and side b's (indexes into supplies), the fewest of them from a recent
	/// pair; null if no two different shops with Marketplace Requests can supply one side each.
	internal static int[] Match(int index, List<VsOrderSupply> supplies)
	{
		VsOrderPair vsOrderPair = Pairs[index];
		HashSet<string> hashSet = RecentShops();
		int[] result = null;
		int num = int.MaxValue;
		foreach (int item in Suppliers(vsOrderPair.a, supplies))
		{
			foreach (int item2 in Suppliers(vsOrderPair.b, supplies))
			{
				if (item == item2)
				{
					continue;
				}
				int num2 = (hashSet.Contains(supplies[item].name) ? 1 : 0) + (hashSet.Contains(supplies[item2].name) ? 1 : 0);
				if (num2 < num)
				{
					result = new int[2] { item, item2 };
					num = num2;
				}
			}
		}
		return result;
	}

	/// The names of the shops a pair would be matched to now, side a's then side b's; null if it cannot be matched.
	internal static string[] MatchNames(int index)
	{
		List<VsOrderSupply> supplies = ShopSupplies();
		int[] array = Match(index, supplies);
		return (array == null) ? null : new string[2]
		{
			supplies[array[0]].name,
			supplies[array[1]].name
		};
	}

	/// Lower is better: pairs whose sides each have a single supplier first, then pairs with fewer recent shops.
	private static int Rank(int index, List<VsOrderSupply> supplies, HashSet<string> recent)
	{
		VsOrderPair vsOrderPair = Pairs[index];
		int[] array = Match(index, supplies);
		int num = (Suppliers(vsOrderPair.a, supplies).Count == 1 && Suppliers(vsOrderPair.b, supplies).Count == 1) ? 0 : 10;
		return num + (recent.Contains(supplies[array[0]].name) ? 1 : 0) + (recent.Contains(supplies[array[1]].name) ? 1 : 0);
	}

	/// The pair to post: one that sets two different shops against each other, never the last one posted; -1 if none.
	internal static int Pick()
	{
		return Pick(ShopSupplies());
	}

	internal static int Pick(List<VsOrderSupply> supplies)
	{
		HashSet<string> recent = RecentShops();
		string text = string.Join("; ", supplies.Select((VsOrderSupply s) => s.ToString()));
		int num = supplies.Count((VsOrderSupply s) => s.requests);
		if (num < 2)
		{
			Log.Info("versus: " + num + " of " + supplies.Count + " shop(s) have Marketplace Requests [" + text + "]; no order pair until two do, trying again tomorrow");
			return -1;
		}
		List<int> list = Enumerable.Range(0, Pairs.Count).Where((int i) => Pairs[i].key != lastKey && Match(i, supplies) != null).ToList();
		// The last pair again only when it is the one pair these shops can take.
		if (list.Count == 0)
		{
			list = Enumerable.Range(0, Pairs.Count).Where((int i) => Match(i, supplies) != null).ToList();
		}
		if (list.Count == 0)
		{
			Log.Info("versus: no order pair sets two different shops against each other among " + supplies.Count + " shop(s) [" + text + "]; trying again tomorrow");
			return -1;
		}
		int best = list.Min((int i) => Rank(i, supplies, recent));
		List<int> list2 = list.Where((int i) => Rank(i, supplies, recent) == best).ToList();
		int num2 = list2[rng.Next(list2.Count)];
		int[] array = Match(num2, supplies);
		VsOrderPair vsOrderPair = Pairs[num2];
		Log.Info("versus: picking an order pair for " + supplies.Count + " shop(s) [" + text + "]: " + vsOrderPair.key + " of " + list.Count + " eligible, " + supplies[array[0]].name + " (" + vsOrderPair.a.group + ") against " + supplies[array[1]].name + " (" + vsOrderPair.b.group + "), rank " + best + ", recent [" + string.Join(",", recent) + "]");
		return num2;
	}

	// ---- Host: posting, settling, lapsing

	/// Bots only: posts a pair now.
	internal static string ForcePair(int index)
	{
		if (!Net.LinkServer || Versus.Rules == null)
		{
			return "only the host posts orders";
		}
		EnsureRun();
		if (index < 0 || index >= Pairs.Count)
		{
			return "no such pair";
		}
		return Post(index);
	}

	/// A record id no record and no order on the board has used.
	private static string NewRecordId()
	{
		int num = records.Count;
		string text;
		do
		{
			text = Versus.Rules.run + "-o" + num.ToString(CultureInfo.InvariantCulture);
			num++;
		}
		while (records.Any((VsOrderRecord r) => r.id == text) || VersusRequests.OrdersOf(text).Count > 0);
		return text;
	}

	private static string Post(int index)
	{
		Tidy();
		// One pair on the boards at a time.
		VsOrderRecord open = records.FirstOrDefault((VsOrderRecord r) => r.state == "open");
		if (open != null)
		{
			Log.Warn("versus: the order pair " + Pairs[index].key + " waits: " + open.id + " (" + open.key + ") is still open");
			return "a pair is still open";
		}
		VsOrderPair vsOrderPair = Pairs[index];
		int lobbyDay = LobbyDay;
		string[] array = MatchNames(index);
		VsOrderRecord vsOrderRecord = new VsOrderRecord
		{
			id = NewRecordId(),
			key = vsOrderPair.key,
			lobbyDay = lobbyDay,
			expires = lobbyDay + Days,
			shopA = (array != null) ? array[0] : "",
			shopB = (array != null) ? array[1] : ""
		};
		bool flag = PostSide(vsOrderRecord, "a", vsOrderPair.a);
		bool flag2 = PostSide(vsOrderRecord, "b", vsOrderPair.b);
		if (!flag || !flag2)
		{
			VersusRequests.CallOff(vsOrderRecord.id, null);
			Log.Warn("versus: the order pair " + vsOrderPair.key + " could not be posted: a side has no goods the game can ask for");
			return "a side has no goods";
		}
		records.Add(vsOrderRecord);
		lastKey = vsOrderPair.key;
		LastPair = vsOrderPair.key;
		PairsPosted++;
		Save();
		Log.Info("versus: posted order pair " + vsOrderRecord.id + " (" + vsOrderPair.key + "): " + vsOrderPair.a.faction + " (" + vsOrderPair.a.group + ", for " + ((array != null) ? array[0] : "no shop") + ") against " + vsOrderPair.b.faction + " (" + vsOrderPair.b.group + ", for " + ((array != null) ? array[1] : "no shop") + ") until lobby day " + vsOrderRecord.expires);
		VersusRequests.Publish();
		return null;
	}

	/// A side's one card on the board.
	private static bool PostSide(VsOrderRecord rec, string side, VsOrderSide s)
	{
		VsReqKind vsReqKind = VersusRequests.KindOf(s.item);
		if (vsReqKind == null || !vsReqKind.Allowed)
		{
			Log.Warn("versus: the order " + rec.key + ":" + side + " cannot ask for " + s.item + ": " + (vsReqKind?.Why ?? "no such item"));
			return false;
		}
		int reward = Math.Max(MinReward, (int)Math.Round((double)vsReqKind.Value * (double)s.count * (double)s.pay / 100.0, MidpointRounding.AwayFromZero));
		return VersusRequests.AddOrder(rec.id + ":" + side, s.faction, s.requester, s.title, s.desc, s.item, s.count, reward, s.rep, rec.expires - rec.lobbyDay) != null;
	}

	/// Host: one open card per side of an open pair, and none for a pair that is not open. Older runs posted a card per
	/// kind of goods: the side keeps the card for its goods now, or else its first.
	internal static int Tidy()
	{
		int num = 0;
		foreach (IGrouping<string, VsRequest> item in VersusRequests.OpenOrders().GroupBy((VsRequest q) => q.order))
		{
			VsOrderRecord vsOrderRecord = RecordOf(item.Key);
			if (vsOrderRecord == null || vsOrderRecord.state != "open")
			{
				num += VersusRequests.CallOff(item.Key, null);
				continue;
			}
			if (item.Count() < 2)
			{
				continue;
			}
			string text = item.Key.Substring(item.Key.LastIndexOf(':') + 1);
			VsOrderPair vsOrderPair = PairOf(vsOrderRecord.key);
			string want = vsOrderPair?.Side(text).item;
			VsRequest vsRequest = item.FirstOrDefault((VsRequest q) => q.item == want) ?? item.First();
			num += VersusRequests.CallOff(item.Key, vsRequest.id);
		}
		if (num > 0)
		{
			Log.Info("versus: " + num + " leftover faction card(s) called off; one card per side stays");
			VersusRequests.Publish();
		}
		return num;
	}

	private static VsOrderRecord RecordOf(string order)
	{
		int num = (order ?? "").LastIndexOf(':');
		string id = (num > 0) ? order.Substring(0, num) : (order ?? "");
		return records.FirstOrDefault((VsOrderRecord r) => r.id == id);
	}

	/// Host (from VersusRequests): a shop filled one side first. The rest of the pair is called off.
	internal static void Settle(VsRequest q, int from, string name)
	{
		EnsureRun();
		VsOrderRecord vsOrderRecord = RecordOf(q.order);
		if (vsOrderRecord == null || vsOrderRecord.state != "open")
		{
			Log.Warn("versus: a fill of " + q.order + " found no open pair");
			return;
		}
		string text = q.order.Substring(q.order.LastIndexOf(':') + 1);
		vsOrderRecord.state = "won";
		vsOrderRecord.side = text;
		vsOrderRecord.winner = name ?? "";
		vsOrderRecord.winnerPlayer = from;
		int num = VersusRequests.CallOff(vsOrderRecord.id, q.id);
		OrdersFilled++;
		OrdersCalledOff += num;
		LastWinner = vsOrderRecord.winner;
		LastPair = vsOrderRecord.key;
		nextPost = Math.Max(nextPost, LobbyDay + 1);
		Save();
		VsOrderPair vsOrderPair = PairOf(vsOrderRecord.key);
		Log.Info("versus: " + name + " won order pair " + vsOrderRecord.id + " (" + vsOrderRecord.key + ") for " + q.faction + "; " + num + " order(s) called off");
		if (vsOrderPair != null)
		{
			VsOrderOutcome win = vsOrderPair.Side(text).win;
			StartMarket(win);
			News(Lang.Trf(win.headline, Clean(name)), Lang.Trf(win.body, Clean(name)));
		}
		Versus.Broadcast(KResult, ResultOf(vsOrderRecord));
	}

	/// Host (from VersusRequests): orders expired unfilled; a pair with nothing left open lapses.
	internal static void Lapsed(List<VsRequest> expired)
	{
		EnsureRun();
		foreach (VsOrderRecord item in expired.Select((VsRequest q) => RecordOf(q.order)).Where((VsOrderRecord r) => r != null).Distinct().ToList())
		{
			if (item.state != "open" || VersusRequests.OrdersOf(item.id).Any((VsRequest q) => q.state == "open"))
			{
				continue;
			}
			item.state = "lapsed";
			OrdersLapsed++;
			LastPair = item.key;
			Save();
			Log.Info("versus: order pair " + item.id + " (" + item.key + ") lapsed unfilled");
			VsOrderPair vsOrderPair = PairOf(item.key);
			if (vsOrderPair != null)
			{
				News(Lang.Tr(vsOrderPair.lapseHeadline), Lang.Tr(vsOrderPair.lapseBody));
			}
			Versus.Broadcast(KResult, ResultOf(item));
		}
	}

	private static MsgVsOrderResult ResultOf(VsOrderRecord r)
	{
		return new MsgVsOrderResult
		{
			id = r.id,
			key = r.key,
			state = r.state,
			side = r.side,
			winner = r.winner,
			winnerPlayer = r.winnerPlayer
		};
	}

	private static string Clean(string name)
	{
		return (name ?? "").Replace("<", "").Replace(">", "").Trim();
	}

	/// The winning side's market event, from tomorrow, on every copy's calendar.
	private static void StartMarket(VsOrderOutcome o)
	{
		try
		{
			if (!string.IsNullOrEmpty(o.eventId))
			{
				VersusMarket.StartForAll(o.eventId, 1, o.duration, known: true);
				LastEvent = o.eventId;
			}
			else if (o.shifts.Count > 0)
			{
				VersusMarket.PriceShiftForAll(o.shifts, 1, o.duration, known: true, Lang.Tr(o.shiftName), "order_");
				LastEvent = string.Join(",", o.shifts.Select((VsMarketNeg n) => n.type + ((n.value > 0) ? "+" : "") + n.value));
			}
			else
			{
				return;
			}
			MarketEvents++;
			Log.Info("versus: the order's market event for every shop from tomorrow: " + LastEvent + " for " + o.duration + " day(s)");
		}
		catch (Exception ex)
		{
			Log.Error("versus: starting the order's market event threw: " + ex);
		}
	}

	private static void News(string headline, string body)
	{
		try
		{
			VersusNews.Post(headline, body);
			NewsPosted++;
			LastNews = headline;
			Log.Info("versus: the paper reports: " + headline);
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the paper could not take the order's news: " + ex.Message);
		}
	}

	private static void HostTick()
	{
		if (Versus.Ended || Versus.Rules == null || !Versus.MarketAdditions)
		{
			return;
		}
		if (!tidied)
		{
			tidied = true;
			Tidy();
		}
		int lobbyDay = LobbyDay;
		if (nextPost == 0)
		{
			nextPost = FirstDay + rng.Next(0, 2);
			Save();
		}
		if (lobbyDay < 2 || lobbyDay < nextPost || records.Any((VsOrderRecord r) => r.state == "open") || Versus.Rules.days - lobbyDay < 1)
		{
			return;
		}
		if (Versus.Board.Count((VsRow r) => !r.retired && r.state != "starting" && r.state != "loading" && r.state != "over") == 0)
		{
			return;
		}
		int num = Pick();
		if (num < 0)
		{
			nextPost = lobbyDay + 1;
			Save();
			return;
		}
		nextPost = lobbyDay + rng.Next(MinGap, MaxGap + 1);
		string text = Post(num);
		if (text != null)
		{
			Save();
		}
	}

	// ---- This copy

	/// New orders reached this copy's board (from VersusRequests).
	internal static void NewOnBoard(List<MsgVsReqEntry> entries)
	{
		foreach (IGrouping<string, MsgVsReqEntry> item in entries.GroupBy((MsgVsReqEntry e) => RecordId(e.order)))
		{
			if (!seenPairs.Add(item.Key))
			{
				continue;
			}
			PairsSeen++;
			List<string> list = entries.Where((MsgVsReqEntry e) => RecordId(e.order) == item.Key).Select((MsgVsReqEntry e) => e.faction).Distinct().Select(FactionName).ToList();
			Log.Info("versus: an order pair is on our board: " + item.Key + " [" + string.Join(", ", item.Select((MsgVsReqEntry e) => e.faction + " " + e.count + " " + e.item)) + "]");
			if (list.Count >= 2)
			{
				ProbablyTogether.UI.Notices.Show(Lang.Trf("{0} and {1} posted opposed orders on your PC's request board. The first shop to fill one is paid; the other is called off.", list[0], list[1]), "versus");
			}
			else
			{
				ProbablyTogether.UI.Notices.Show(Lang.Trf("{0} posted an order on your PC's request board.", (list.Count > 0) ? list[0] : Lang.Tr("A faction")), "versus");
			}
		}
	}

	private static string RecordId(string order)
	{
		int num = (order ?? "").LastIndexOf(':');
		return (num > 0) ? order.Substring(0, num) : (order ?? "");
	}

	internal static void FillConfirmed(MsgVsReqFilled m)
	{
		OurFills++;
		Log.Info("versus: the host confirmed our fill of " + m.faction + " order " + m.id);
	}

	internal static void FillRefused(MsgVsReqFilled m)
	{
		OrdersRefused++;
	}

	private static void ClientResult(JToken d)
	{
		EnsureRun();
		MsgVsOrderResult m = Wire.To<MsgVsOrderResult>(d);
		if (m == null)
		{
			return;
		}
		ResultsSeen++;
		LastPair = m.key;
		if (m.state == "won")
		{
			LastWinner = m.winner;
		}
		VsOrderPair vsOrderPair = PairOf(m.key);
		Log.Info("versus: order pair " + m.id + " (" + m.key + ") " + m.state + ((m.state == "won") ? (" by " + m.winner + ", side " + m.side) : ""));
		if (vsOrderPair == null || !Versus.ShopUp)
		{
			return;
		}
		if (m.state == "won")
		{
			VsOrderSide vsOrderSide = vsOrderPair.Side(m.side);
			VsOrderSide vsOrderSide2 = vsOrderPair.Side((m.side == "a") ? "b" : "a");
			ProbablyTogether.UI.Notices.Show((m.winnerPlayer == Net.LocalPlayer) ? Lang.Trf("You filled the order of {0} first. The order of {1} is called off.", FactionName(vsOrderSide.faction), FactionName(vsOrderSide2.faction)) : Lang.Trf("{0} filled the order of {1} first. The order of {2} is called off.", Clean(m.winner), FactionName(vsOrderSide.faction), FactionName(vsOrderSide2.faction)), "versus");
		}
		else
		{
			ProbablyTogether.UI.Notices.Show(Lang.Trf("Nobody filled the orders of {0} and {1}. Both lapsed.", FactionName(vsOrderPair.a.faction), FactionName(vsOrderPair.b.faction)), "versus");
		}
	}

	// ---- orders.json

	private static string FilePath => (Versus.RunFolder != null) ? (Versus.RunFolder + "/orders.json") : null;

	private static void Save()
	{
		try
		{
			if (FilePath != null)
			{
				File.WriteAllText(FilePath, new JObject
				{
					["records"] = JArray.FromObject(records, Wire.Serializer),
					["shops"] = JArray.FromObject(shops.Values.ToList(), Wire.Serializer),
					["nextPost"] = nextPost,
					["last"] = lastKey
				}.ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: orders.json could not be written: " + ex.Message);
		}
	}

	private static void Load()
	{
		records.Clear();
		shops.Clear();
		try
		{
			if (FilePath == null || !File.Exists(FilePath))
			{
				return;
			}
			JObject jObject = JObject.Parse(File.ReadAllText(FilePath));
			records.AddRange((jObject["records"] as JArray)?.ToObject<List<VsOrderRecord>>(Wire.Serializer) ?? new List<VsOrderRecord>());
			foreach (VsOrderShop item in (jObject["shops"] as JArray)?.ToObject<List<VsOrderShop>>(Wire.Serializer) ?? new List<VsOrderShop>())
			{
				if (item != null && !string.IsNullOrEmpty(item.key))
				{
					shops[item.key] = item;
				}
			}
			nextPost = (int?)jObject["nextPost"] ?? 0;
			lastKey = (string)jObject["last"] ?? "";
			Log.Info("versus: " + records.Count((VsOrderRecord r) => r.state == "open") + " open order pair(s) of " + records.Count + " read back from orders.json; next pair from lobby day " + nextPost);
		}
		catch (Exception ex)
		{
			Log.Warn("versus: orders.json could not be read: " + ex.Message);
		}
	}

	// ---- Tick

	[SystemTick]
	private static void Tick()
	{
		if (!Net.Versus || Versus.Rules == null)
		{
			wasUp = false;
			return;
		}
		try
		{
			EnsureRun();
			if (Net.LinkServer)
			{
				HostTick();
			}
			bool flag = Versus.ShopUp && Game.ShopLoaded && Game.Store != null;
			if (flag)
			{
				int dayCounter = StoreStation.GetDayCounter();
				float now = UnityEngine.Time.realtimeSinceStartup;
				if (!wasUp || dayCounter != reportedDay)
				{
					reportedDay = dayCounter;
					nextReportLook = now + ReportEvery;
					Report(force: true);
				}
				// A machine bought or Marketplace Requests unlocked during the day: told when it changes.
				else if (now >= nextReportLook || VersusRequests.Unlocked() != reportedRequests)
				{
					nextReportLook = now + ReportEvery;
					Report(force: false);
				}
			}
			wasUp = flag;
		}
		catch (Exception ex)
		{
			if (Log.Allow("versus|orders", 10000L, out var skipped))
			{
				Log.Error("versus: the orders' tick threw" + Log.More(skipped) + ": " + ex);
			}
		}
	}

	internal static string Describe()
	{
		return "orders: posted " + PairsPosted + ", filled " + OrdersFilled + ", called off " + OrdersCalledOff + ", refused " + OrdersRefused + ", lapsed " + OrdersLapsed + ", market " + MarketEvents + " ('" + LastEvent + "'), news " + NewsPosted + " ('" + LastNews + "'), trades reported " + TradesReported + " [" + LastGroups + "] machines [" + LastMachines + "] requests " + LastRequests + ", heard " + TradesHeard + ", pairs seen " + PairsSeen + ", results " + ResultsSeen + ", our fills " + OurFills + ", last pair '" + LastPair + "', last winner '" + LastWinner + "'; records [" + string.Join(", ", records.Select((VsOrderRecord r) => r.id + " " + r.key + " " + r.state + ((r.side.Length > 0) ? (" " + r.side) : "") + " to day " + r.expires)) + "], next " + nextPost;
	}
}
