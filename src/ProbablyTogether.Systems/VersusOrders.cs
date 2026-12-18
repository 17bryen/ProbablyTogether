using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// One kind of goods a side of an order pair asks for, and the trade groups (the game's SpecialistHelper groups) that
/// can supply it.
public sealed class VsOrderItem
{
	public string id = "";

	public int count = 1;

	public string[] groups = new string[0];
}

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

/// One side of a pair: a faction's order, one card on the board per kind of goods (filling any one fills the side).
public sealed class VsOrderSide
{
	public string faction = "";

	public string requester = "";

	public string title = "";

	public string desc = "";

	public List<VsOrderItem> items = new List<VsOrderItem>();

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
}

public sealed class VsOrderShop
{
	public string key = "";

	public string name = "";

	public string trade = "";

	public List<string> groups = new List<string>();
}

/// A copy to the host: its trade and the trade groups it has, its own and those opened through Joe Wild.
public sealed class MsgVsOrderTrades
{
	public string trade = "";

	public List<string> groups = new List<string>();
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
/// the paper reports it. A pair nobody fills lapses.
public static class VersusOrders
{
	internal const string KTrades = "vs.order.trades";

	internal const string KResult = "vs.order.result";

	/// Lobby days a pair stays on the boards.
	internal const int Days = 3;

	internal const int MinGap = 3;

	internal const int MaxGap = 4;

	internal const int FirstDay = 3;

	internal const int MinReward = 40;

	/// Groups of the generalist trades (apprentice, rock bottom, fence): goods any shop can buy in.
	private static readonly string[] G = new string[3] { "marketplace", "inspection", "underground_exchange" };

	private static readonly Random rng = new Random();

	// Host
	private static readonly List<VsOrderRecord> records = new List<VsOrderRecord>();

	private static readonly Dictionary<string, VsOrderShop> shops = new Dictionary<string, VsOrderShop>(StringComparer.Ordinal);

	private static int nextPost;

	private static string lastKey = "";

	private static string runId;

	// This copy
	private static bool wasUp;

	private static int reportedDay = -1;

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

	internal static IReadOnlyList<VsOrderRecord> Records => records;

	private static int LobbyDay => Versus.Rules?.lobbyDay ?? 1;

	[SystemInit]
	internal static void Init()
	{
		Versus.RegisterKind(KTrades, ServerTrades, null);
		Versus.RegisterKind(KResult, null, ClientResult);
	}

	private static void EnsureRun()
	{
		string text = Versus.Rules?.run ?? "";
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
		wasUp = false;
		reportedDay = -1;
		if (Net.LinkServer)
		{
			Load();
		}
	}

	// ---- The pairs

	private static VsOrderItem I(string id, int count, params string[] groups)
	{
		return new VsOrderItem
		{
			id = id,
			count = count,
			groups = groups
		};
	}

	private static string[] With(string[] a, params string[] more)
	{
		return a.Concat(more).ToArray();
	}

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

	/// The table of opposed orders. Text is English here and translated where it is shown.
	internal static readonly List<VsOrderPair> Pairs = new List<VsOrderPair>
	{
		new VsOrderPair
		{
			key = "launch",
			a = new VsOrderSide
			{
				faction = "FACTION_UPPER_LEVEL",
				requester = "The launch committee",
				title = "Product launch party",
				desc = "The Upper Levels throw a launch party for a new line and want fine things for the guests.",
				items = new List<VsOrderItem>
				{
					I("skincare_cream", 3, G),
					I("bottled_water_premium", 3, With(G, "water")),
					I("wine_bottle", 2, "winemaker")
				},
				pay = 180,
				rep = 6,
				win = Shift("Launch party glow", 2, "Launch party a glittering success", "{0} kept the Upper Levels' launch party stocked. The guests are spending: fine goods and treats sell dear for a while.", N("LUXURY_ITEM", 30), N("TREAT", 20))
			},
			b = new VsOrderSide
			{
				faction = "FACTION_REVOLUTION",
				requester = "A cell of the Revolution",
				title = "Crash the party",
				desc = "The Revolution means to crash the Upper Levels' launch party and needs tools and rounds.",
				items = new List<VsOrderItem>
				{
					I("crowbar", 3, With(G, "junker")),
					I("small_pistol_ammo", 4, "gunsmith")
				},
				pay = 180,
				rep = 6,
				win = Event("lower_level_mob_justice", 2, "Launch party crashed", "With tools from {0}, the Revolution broke up the Upper Levels' launch party. Panic follows: weapons, rounds and armour are in demand.")
			},
			lapseHeadline = "Launch party passes quietly",
			lapseBody = "Neither the launch committee nor the Revolution found a supplier, and the party came and went."
		},
		new VsOrderPair
		{
			key = "water",
			a = new VsOrderSide
			{
				faction = "FACTION_LOWER_LEVEL",
				requester = "The free water drive",
				title = "Free water drive",
				desc = "The Lower Levels hand out water to the dry blocks and need bottles to fill.",
				items = new List<VsOrderItem>
				{
					I("bottled_water", 5, "water"),
					I("water_ration", 5, With(G, "water"))
				},
				pay = 170,
				rep = 7,
				win = Shift("Free water", 2, "The dry blocks drink", "{0} supplied the Lower Levels' free water drive. With water flowing free, its price falls for a while.", N("WATER", -20), N("WATER_RATION", -20))
			},
			b = new VsOrderSide
			{
				faction = "FACTION_UPPER_LEVEL",
				requester = "A bottling company",
				title = "Premium bottling contract",
				desc = "An Upper Levels bottler wants premium water to sell as its own, and the dry blocks be hanged.",
				items = new List<VsOrderItem>
				{
					I("bottled_water_premium", 3, With(G, "water"))
				},
				pay = 180,
				rep = 6,
				win = Event("water_treatment_breakdown", 2, "Bottler corners the water", "{0} filled the bottler's contract. The treatment plant falls behind and water runs short across the station.")
			},
			lapseHeadline = "The water stays where it is",
			lapseBody = "Neither the free water drive nor the bottler found a shop to supply them."
		},
		new VsOrderPair
		{
			key = "kitchen",
			a = new VsOrderSide
			{
				faction = "FACTION_LOWER_LEVEL",
				requester = "The soup kitchen",
				title = "Soup kitchen",
				desc = "The Lower Levels' soup kitchen feeds the out-of-work and needs food for the pots.",
				items = new List<VsOrderItem>
				{
					I("raw_meat", 4, "rancher"),
					I("nutrifruit", 6, "farmer"),
					I("bottled_water", 4, "water")
				},
				pay = 170,
				rep = 7,
				win = Shift("Full bellies", 2, "The soup kitchen feeds the blocks", "{0} filled the soup kitchen's pots. Fed for free, the blocks buy less food for a while.", N("FOOD", -15))
			},
			b = new VsOrderSide
			{
				faction = "FACTION_BLACK_MARKET",
				requester = "A dealer's table",
				title = "Smugglers' banquet",
				desc = "The black market's bosses hold a banquet and want the best fish and wine on the table.",
				items = new List<VsOrderItem>
				{
					I("fish_fillet", 3, "aquaculture"),
					I("wine_bottle", 2, "winemaker")
				},
				pay = 180,
				rep = 6,
				win = Event("seedShortage", 2, "Bosses feast, the blocks go short", "{0} supplied the smugglers' banquet. The bosses bought up the stores: food and seed are short for a while.")
			},
			lapseHeadline = "No feast, no soup",
			lapseBody = "Neither the soup kitchen nor the smugglers' banquet found a supplier."
		},
		new VsOrderPair
		{
			key = "clinic",
			a = new VsOrderSide
			{
				faction = "FACTION_LOWER_LEVEL",
				requester = "The block clinic",
				title = "Block clinic",
				desc = "The Lower Levels' clinic runs low and needs supplies for the sick.",
				items = new List<VsOrderItem>
				{
					I("common_medical", 4, G),
					I("bandage_item", 4, G),
					I("bottled_water", 4, "water")
				},
				pay = 170,
				rep = 7,
				win = Shift("Clinic stocked", 2, "The clinic opens its doors", "{0} stocked the block clinic. With care for free, medical goods sell for less for a while.", N("MEDICAL", -20))
			},
			b = new VsOrderSide
			{
				faction = "FACTION_REVOLUTION",
				requester = "A cell of the Revolution",
				title = "Injector stash",
				desc = "The Revolution keeps its fighters on their feet with injectors and wants a stash.",
				items = new List<VsOrderItem>
				{
					I("pink_injector", 3, "chemist"),
					I("dream_dust", 2, "chemist")
				},
				pay = 180,
				rep = 6,
				win = Event("oxymoreWave", 2, "Injectors flood the blocks", "{0} filled the Revolution's injector stash, and the surplus reached the street. Medical goods are wanted.")
			},
			lapseHeadline = "The clinic and the cell go without",
			lapseBody = "Neither the block clinic nor the Revolution found a supplier."
		},
		new VsOrderPair
		{
			key = "crackdown",
			a = new VsOrderSide
			{
				faction = "FACTION_SECURITY",
				requester = "The precinct",
				title = "Crackdown",
				desc = "Security plans a crackdown on the dealers and needs batons and shells.",
				items = new List<VsOrderItem>
				{
					I("stun_baton", 2, G),
					I("crowbar", 2, With(G, "junker")),
					I("shotgun_ammo", 4, "gunsmith")
				},
				pay = 175,
				rep = 6,
				win = Shift("Crackdown", 2, "Security cracks down", "Armed by {0}, Security swept the dealers' corners. Narcotics are dumped cheap for a while.", N("NARCOTIC", -30))
			},
			b = new VsOrderSide
			{
				faction = "FACTION_BLACK_MARKET",
				requester = "A smuggler",
				title = "Smuggling run",
				desc = "The black market wants a load to move before Security strikes.",
				items = new List<VsOrderItem>
				{
					I("dream_dust", 3, "chemist"),
					I("dream_cap", 4, "farmer")
				},
				pay = 180,
				rep = 6,
				win = Shift("The run got through", 2, "The smugglers got through", "{0} loaded the smugglers' run before the crackdown. The street wants more: narcotics sell dear for a while.", N("NARCOTIC", 30))
			},
			lapseHeadline = "No crackdown, no run",
			lapseBody = "Neither Security nor the smugglers found a shop to supply them."
		},
		new VsOrderPair
		{
			key = "tower",
			a = new VsOrderSide
			{
				faction = "FACTION_UPPER_LEVEL",
				requester = "A developer",
				title = "New tower",
				desc = "An Upper Levels developer raises a new tower and wants metal and fine fabric for it.",
				items = new List<VsOrderItem>
				{
					I("metal_ingot", 3, "junker"),
					I("kotton_fabric", 3, "farmer")
				},
				pay = 175,
				rep = 6,
				win = Event("construction_project", 3, "The tower goes up", "{0} supplied the Upper Levels' new tower. Building materials are wanted across the station.")
			},
			b = new VsOrderSide
			{
				faction = "FACTION_LOWER_LEVEL",
				requester = "The repair crews",
				title = "Block repairs",
				desc = "The Lower Levels' crews patch the blocks themselves and need scrap and parts.",
				items = new List<VsOrderItem>
				{
					I("scrap_metal", 6, With(G, "junker")),
					I("common_electronic", 3, With(G, "junker"))
				},
				pay = 170,
				rep = 7,
				win = Event("miningExpeditionReturn", 2, "The blocks fix themselves", "{0} kept the repair crews supplied, and the tower lost its labour. Materials go cheap for a while.")
			},
			lapseHeadline = "No tower, no repairs",
			lapseBody = "Neither the developer nor the repair crews found a supplier."
		},
		new VsOrderPair
		{
			key = "strike",
			a = new VsOrderSide
			{
				faction = "FACTION_UPPER_LEVEL",
				requester = "The gala committee",
				title = "Charity gala",
				desc = "The Upper Levels hold a gala while the crews strike and want caviar and wine.",
				items = new List<VsOrderItem>
				{
					I("caviar", 2, "aquaculture"),
					I("wine_bottle", 2, "winemaker")
				},
				pay = 180,
				rep = 6,
				win = Shift("Gala season", 2, "The gala dazzles", "{0} supplied the Upper Levels' gala. Fine goods are in fashion for a while.", N("LUXURY_ITEM", 30))
			},
			b = new VsOrderSide
			{
				faction = "FACTION_LOWER_LEVEL",
				requester = "The strike fund",
				title = "Strike fund",
				desc = "The striking crews keep the picket awake and need drinks and pills.",
				items = new List<VsOrderItem>
				{
					I("energy_drink", 5, G),
					I("caffeine_pill", 5, With(G, "chemist"))
				},
				pay = 170,
				rep = 7,
				win = Shift("The strike holds", 2, "The strike holds", "{0} kept the picket awake. With the crews out, food and drink run short for a while.", N("FOOD", 15), N("BREVAGE", 25))
			},
			lapseHeadline = "Gala and strike fizzle",
			lapseBody = "Neither the gala committee nor the strike fund found a supplier."
		},
		new VsOrderPair
		{
			key = "militia",
			a = new VsOrderSide
			{
				faction = "FACTION_REVOLUTION",
				requester = "A cell of the Revolution",
				title = "Arm the militia",
				desc = "The Revolution arms a block militia and wants guns and anything that swings.",
				items = new List<VsOrderItem>
				{
					I("handmade_pistol", 1, "gunsmith"),
					I("pipe_weapon", 2, With(G, "junker"))
				},
				pay = 180,
				rep = 6,
				win = Event("lower_level_mob_justice", 2, "A militia walks the blocks", "Armed by {0}, a Revolution militia patrols the Lower Levels. Weapons, rounds and armour are in demand.")
			},
			b = new VsOrderSide
			{
				faction = "FACTION_SECURITY",
				requester = "The precinct",
				title = "Garrison rations",
				desc = "Security moves a garrison into the blocks to keep order and needs it fed and watered.",
				items = new List<VsOrderItem>
				{
					I("raw_meat", 4, "rancher"),
					I("processed_meat", 4, G),
					I("water_ration", 5, With(G, "water"))
				},
				pay = 170,
				rep = 6,
				win = Shift("Weapons seized", 2, "The garrison holds the blocks", "Fed by {0}, the garrison seized the blocks' weapons and sold them off. Weapons and rounds go cheap for a while.", N("WEAPON", -20), N("AMMUNITION", -20))
			},
			lapseHeadline = "Neither militia nor garrison",
			lapseBody = "The Revolution and Security both went without, and the blocks stay as they were."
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

	private static void Report()
	{
		PlayerStore store = Game.Store;
		if (store == null)
		{
			return;
		}
		MsgVsOrderTrades msgVsOrderTrades = new MsgVsOrderTrades
		{
			trade = store.startType.ToString(),
			groups = LocalGroups()
		};
		TradesReported++;
		LastGroups = string.Join(",", msgVsOrderTrades.groups);
		Log.Info("versus: telling the host our trade groups: " + msgVsOrderTrades.trade + " [" + LastGroups + "]");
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
		List<string> list = (m.groups ?? new List<string>()).Where((string g) => !string.IsNullOrEmpty(g)).Distinct().OrderBy((string g) => g, StringComparer.Ordinal).ToList();
		if (shops.TryGetValue(key, out var value) && value.trade == m.trade && value.groups.SequenceEqual(list))
		{
			return;
		}
		shops[key] = new VsOrderShop
		{
			key = key,
			name = vsRow.name,
			trade = m.trade ?? "",
			groups = list
		};
		Log.Info("versus: " + vsRow.name + " can supply " + m.trade + " [" + string.Join(",", list) + "]");
		Save();
	}

	/// The trade groups of every shop in the run, reported or from its starting trade.
	internal static List<KeyValuePair<string, HashSet<string>>> ShopGroups()
	{
		List<KeyValuePair<string, HashSet<string>>> list = new List<KeyValuePair<string, HashSet<string>>>();
		foreach (VsRow item in Versus.Board)
		{
			if (item.retired || item.state == "over")
			{
				continue;
			}
			HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
			if (shops.TryGetValue(ShopKey(item), out var value))
			{
				hashSet.UnionWith(value.groups);
			}
			else
			{
				hashSet.UnionWith(GroupsOfTrade(item.spec));
			}
			list.Add(new KeyValuePair<string, HashSet<string>>(item.name, hashSet));
		}
		return list;
	}

	private static HashSet<string> GroupsOf(VsOrderPair p)
	{
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		foreach (VsOrderItem item in p.a.items.Concat(p.b.items))
		{
			hashSet.UnionWith(item.groups);
		}
		return hashSet;
	}

	/// The shops that can supply at least one side of a pair.
	internal static int Covers(int index, List<KeyValuePair<string, HashSet<string>>> groups)
	{
		HashSet<string> hashSet = GroupsOf(Pairs[index]);
		return groups.Count((KeyValuePair<string, HashSet<string>> g) => g.Value.Overlaps(hashSet));
	}

	/// The pair to post: one every shop can supply if there is one (else the most shops), not the last one posted.
	internal static int Pick()
	{
		List<KeyValuePair<string, HashSet<string>>> groups = ShopGroups();
		List<int> list = Enumerable.Range(0, Pairs.Count).ToList();
		if (list.Count > 1)
		{
			list = list.Where((int i) => Pairs[i].key != lastKey).ToList();
		}
		int best = list.Max((int i) => Covers(i, groups));
		List<int> list2 = list.Where((int i) => Covers(i, groups) == best).ToList();
		int num = list2[rng.Next(list2.Count)];
		Log.Info("versus: picking an order pair for " + groups.Count + " shop(s) [" + string.Join("; ", groups.Select((KeyValuePair<string, HashSet<string>> g) => g.Key + ": " + string.Join(",", g.Value))) + "]: " + Pairs[num].key + " covers " + best);
		return num;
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

	private static string Post(int index)
	{
		VsOrderPair vsOrderPair = Pairs[index];
		int lobbyDay = LobbyDay;
		VsOrderRecord vsOrderRecord = new VsOrderRecord
		{
			id = Versus.Rules.run + "-o" + records.Count.ToString(CultureInfo.InvariantCulture),
			key = vsOrderPair.key,
			lobbyDay = lobbyDay,
			expires = lobbyDay + Days
		};
		int num = PostSide(vsOrderRecord, "a", vsOrderPair.a);
		int num2 = PostSide(vsOrderRecord, "b", vsOrderPair.b);
		if (num == 0 || num2 == 0)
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
		Log.Info("versus: posted order pair " + vsOrderRecord.id + " (" + vsOrderPair.key + "): " + vsOrderPair.a.faction + " against " + vsOrderPair.b.faction + " until lobby day " + vsOrderRecord.expires);
		VersusRequests.Publish();
		return null;
	}

	private static int PostSide(VsOrderRecord rec, string side, VsOrderSide s)
	{
		int num = 0;
		foreach (VsOrderItem item in s.items)
		{
			VsReqKind vsReqKind = VersusRequests.KindOf(item.id);
			if (vsReqKind == null || !vsReqKind.Allowed)
			{
				Log.Warn("versus: the order " + rec.key + ":" + side + " skips " + item.id + ": " + (vsReqKind?.Why ?? "no such item"));
				continue;
			}
			int reward = Math.Max(MinReward, (int)Math.Round((double)vsReqKind.Value * (double)item.count * (double)s.pay / 100.0, MidpointRounding.AwayFromZero));
			if (VersusRequests.AddOrder(rec.id + ":" + side, s.faction, s.requester, s.title, s.desc, item.id, item.count, reward, s.rep, rec.expires - rec.lobbyDay) != null)
			{
				num++;
			}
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
		if (Versus.Ended || Versus.Rules == null)
		{
			return;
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
		nextPost = lobbyDay + rng.Next(MinGap, MaxGap + 1);
		string text = Post(Pick());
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
				if (!wasUp || dayCounter != reportedDay)
				{
					reportedDay = dayCounter;
					Report();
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
		return "orders: posted " + PairsPosted + ", filled " + OrdersFilled + ", called off " + OrdersCalledOff + ", refused " + OrdersRefused + ", lapsed " + OrdersLapsed + ", market " + MarketEvents + " ('" + LastEvent + "'), news " + NewsPosted + " ('" + LastNews + "'), trades reported " + TradesReported + " [" + LastGroups + "], heard " + TradesHeard + ", pairs seen " + PairsSeen + ", results " + ResultsSeen + ", our fills " + OurFills + ", last pair '" + LastPair + "', last winner '" + LastWinner + "'; records [" + string.Join(", ", records.Select((VsOrderRecord r) => r.id + " " + r.key + " " + r.state + ((r.side.Length > 0) ? (" " + r.side) : "") + " to day " + r.expires)) + "], next " + nextPost;
	}
}
