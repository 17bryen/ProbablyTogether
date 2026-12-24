using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Components;
using UnityEngine.UI;
using Lang = ProbablyTogether.UI.Lang;
using Object = UnityEngine.Object;

namespace ProbablyTogether.Systems;

/// An item handed over for a request, as it travels through the host.
public sealed class VsReqItem
{
	public Subtree item;

	public string id = "";

	public string name = "";

	public int value;

	/// The item's heat when it was stolen, or -1.
	public int heat = -1;
}

/// A request on the host's list (requests.json).
public sealed class VsRequest
{
	public string id = "";

	public int player;

	public string name = "";

	public ulong steam;

	public string item = "";

	public string itemName = "";

	/// A water kind's grade (VersusRequests.GradePurity); 0, Basewater, for every other kind and older records.
	public int grade;

	public int count = 1;

	public int offer;

	public int tax;

	public int days;

	public int lobbyDay;

	/// The lobby day whose start expires it.
	public int expires;

	/// open, filled, expired.
	public string state = "open";

	public string filler = "";

	public int fillerId = -1;

	public List<VsReqItem> items = new List<VsReqItem>();

	/// The items or the refund reached the requester's copy.
	public bool done;

	/// A faction order (VersusOrders): the faction that asks, its order's key ("pair:side"), the card's words and the
	/// reputation it gives. Empty for a rival shop's request.
	public string faction = "";

	public string order = "";

	public string title = "";

	public string desc = "";

	public int rep;

	/// A broker's order: no board, no tax; the host sends fresh goods the next lobby day ("ordered" until then).
	public bool broker;
}

public sealed class MsgVsReqPost
{
	public int nonce;

	/// An order from the broker: offer is the broker's price, tax and days are 0.
	public bool broker;

	public string item = "";

	public int grade;

	public int count;

	public int offer;

	public int tax;

	public int days;
}

public sealed class MsgVsReqPosted
{
	public int nonce;

	public bool ok;

	public string why = "";

	public string id = "";

	public string item = "";

	public int count;

	public int offer;

	public int tax;

	public int days;
}

/// An open request as every copy sees it.
public sealed class MsgVsReqEntry
{
	public string id = "";

	public int player;

	public string name = "";

	public string item = "";

	public string itemName = "";

	public int grade;

	public int count;

	public int offer;

	/// Lobby days left.
	public int left;

	/// A faction order's faction, key, words and reputation; empty for a rival shop's request.
	public string faction = "";

	public string order = "";

	public string title = "";

	public string desc = "";

	public int rep;
}

public sealed class MsgVsReqList
{
	public int lobbyDay;

	public List<MsgVsReqEntry> open = new List<MsgVsReqEntry>();

	/// The factions' open orders.
	public List<MsgVsReqEntry> orders = new List<MsgVsReqEntry>();

	/// The broker's orders of each player in the lobby week brokerWeek.
	public int brokerWeek;

	public List<MsgVsReqUses> broker = new List<MsgVsReqUses>();

	/// The trades (StartType names) some shop of the run supplies, its own or opened through Joe Wild.
	public List<string> held = new List<string>();
}

public sealed class MsgVsReqUses
{
	public int player;

	public int uses;
}

public sealed class MsgVsReqAsk
{
	public int n;
}

public sealed class MsgVsReqFill
{
	public string id = "";

	public int offer;

	public List<VsReqItem> items = new List<VsReqItem>();

	/// A faction order: what the game's reward gave this copy, to take back if the host refuses.
	public int cash;

	public double rep;

	public int favor;
}

public sealed class MsgVsReqFilled
{
	public string id = "";

	public bool ok;

	public string why = "";

	public int offer;

	public string itemName = "";

	/// Back to the filler when the host refused.
	public List<VsReqItem> items = new List<VsReqItem>();

	/// A faction order: its faction, and the reward's cash, reputation and favour to take back on a refusal.
	public string faction = "";

	public int cash;

	public double rep;

	public int favor;
}

/// Host to the requester: the items of a filled request, or the offer of an expired one.
public sealed class MsgVsReqDeliver
{
	public string id = "";

	/// items, refund, broker.
	public string what = "";

	/// A broker's order: the kind of the goods the requester's copy makes.
	public string item = "";

	public string itemName = "";

	public int grade;

	public int count;

	public int amount;

	public string from = "";

	public List<VsReqItem> items = new List<VsReqItem>();
}

/// An item kind a request may ask for, as the game values it.
internal sealed class VsReqKind
{
	public string Id = "";

	public string Name = "";

	public int Value;

	public bool Allowed;

	public string Why = "";

	public Sprite Icon;

	/// A liquid container: asked for, priced and filled full of water of Grade or better.
	public bool Water;

	public int Grade;
}

/// Versus: requests between rival shops on the game's own marketplace board (the shop's PC). A player posts a request
/// for an item, pays a tax and has the offer held by the host; rivals see it on their own PC board as one of the game's
/// StoreRequests and fill it there; the host pays the filler's copy from the held offer and passes the items to the
/// requester's counter. An expired request returns the offer, not the tax. Faction orders (VersusOrders) ride the same
/// board, fill and refusal: the game's own reward pays the filler, the faction keeps the goods. A broker's order skips the
/// board: the player pays the broker's price, the host records it and sends fresh goods to their counter the next day.
public static class VersusRequests
{
	internal const string KPost = "vs.req.post";

	internal const string KPosted = "vs.req.posted";

	internal const string KList = "vs.req.list";

	internal const string KAsk = "vs.req.ask";

	internal const string KFill = "vs.req.fill";

	internal const string KFilled = "vs.req.filled";

	internal const string KDeliver = "vs.req.deliver";

	internal const string Upgrade = "MARKETPLACE_REQUESTS";

	/// The id of a rival's request on this copy's board.
	internal const string IdPrefix = "vsreq_";

	internal const int MinDays = 1;

	internal const int MaxDays = 7;

	internal const int MaxCount = 10;

	internal const int MaxOpen = 3;

	/// The offer within this share of the item's value either way, in percent.
	internal const int Spread = 75;

	/// Tax: this percent of the offer per day of duration, at least MinTax.
	internal const int TaxPercentPerDay = 5;

	internal const int MinTax = 10;

	/// The broker's price in percent of the value: BrokerPercent, and BrokerStep more for each order before it in the
	/// lobby week (7 lobby days).
	internal const int BrokerPercent = 250;

	internal const int BrokerStep = 50;

	internal const int WeekDays = 7;

	/// Kinds the game's own requests and the factions ask for, offered besides what the shop holds.
	internal static readonly string[] StationKinds = new string[20]
	{
		"bottled_water", "small_bottled_water", "toilet_paper", "processed_meat", "toothpaste", "scrap_metal", "common_medical", "common_electronic", "energy_drink", "caffeine_pill", "zerochew", "red_beer",
		"raw_meat", "kitchen_cleaver", "crowbar", "black_injector", "pink_injector", "stun_gun", "bottled_water_premium", "skincare_cream"
	};

	// Host
	private static readonly List<VsRequest> requests = new List<VsRequest>();

	private static int lastLobbyDay = -1;

	// This copy
	private static List<MsgVsReqEntry> list = new List<MsgVsReqEntry>();

	private static List<MsgVsReqEntry> orders = new List<MsgVsReqEntry>();

	/// Bots only: the host's lists wait here while this is on, so this copy's board stays as it was.
	internal static bool HoldBoard;

	private static MsgVsReqList held;

	// What this copy had before the game paid a faction order's reward.
	private static int fillCash;

	private static double fillRep;

	private static int fillFavor;

	private static readonly HashSet<string> known = new HashSet<string>(StringComparer.Ordinal);

	private static readonly Dictionary<int, MsgVsReqPost> pending = new Dictionary<int, MsgVsReqPost>();

	private static readonly HashSet<string> filling = new HashSet<string>(StringComparer.Ordinal);

	private static readonly List<MsgVsReqDeliver> waiting = new List<MsgVsReqDeliver>();

	private static readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

	// Deliveries put in the shop since the game's last save, and those the save being written commits.
	private static readonly List<MsgVsReqDeliver> placed = new List<MsgVsReqDeliver>();

	private static readonly List<MsgVsReqDeliver> committing = new List<MsgVsReqDeliver>();

	// The file waiting, seen and placed were read from, and the game load they were last checked against.
	private static string mineFor;

	private static int mineLoads;

	private static readonly Dictionary<string, VsReqKind> kinds = new Dictionary<string, VsReqKind>(StringComparer.Ordinal);

	private static int nonce;

	// The host's count of this copy's broker orders in the week brokerWeek.
	private static int brokerUses;

	private static int brokerWeek = -1;

	private static string runId;

	private static bool wasUp;

	private static bool syncDirty;

	private static GameObject postCard;

	/// This copy's requests the host took.
	public static int Posted;

	/// Requests this copy filled that the host confirmed.
	public static int Filled;

	/// This copy's requests that expired, their offer back.
	public static int Expired;

	/// Items of this copy's filled requests put on its counter.
	public static int Delivered;

	public static int TaxPaid;

	public static int Refunded;

	public static int Refused;

	public static int FilledCash;

	public static int HostPosted;

	public static int HostFilled;

	public static int HostExpired;

	/// This copy's broker orders the host took, what they cost, and their goods put on its counter.
	public static int BrokerOrdered;

	public static int BrokerPaid;

	public static int BrokerDelivered;

	public static int HostBrokered;

	public static int HostBrokerSent;

	/// Requests and orders the host turned down because nobody in the run has the kind's trade.
	public static int HostTradeRefused;

	public static string LastAnswer = "";

	internal static IReadOnlyList<MsgVsReqEntry> Open => list;

	/// The factions' open orders (VersusOrders), on every copy's board beside the rivals' requests.
	internal static IReadOnlyList<MsgVsReqEntry> Orders => orders;

	internal static int Waiting => Goods(waiting);

	/// Goods put in the shop since the game's last save.
	internal static int Placed => Goods(placed);

	private static int Goods(List<MsgVsReqDeliver> l)
	{
		return l.Sum((MsgVsReqDeliver d) => (d.what == "items") ? d.items.Count : ((d.what == "broker") ? d.count : 0));
	}

	internal static int LobbyDay => Versus.Rules?.lobbyDay ?? 1;

	[SystemInit]
	internal static void Init()
	{
		Versus.RegisterKind(KPost, ServerPost, null);
		Versus.RegisterKind(KPosted, null, ClientPosted);
		Versus.RegisterKind(KList, null, ClientList);
		Versus.RegisterKind(KAsk, ServerAsk, null);
		Versus.RegisterKind(KFill, ServerFill, null);
		Versus.RegisterKind(KFilled, null, ClientFilled);
		Versus.RegisterKind(KDeliver, null, ClientDeliver);
	}

	/// Starts afresh for a new run; the host reads the run's requests back.
	private static void EnsureRun()
	{
		string text = Versus.RunKey;
		if (text == runId)
		{
			return;
		}
		runId = text;
		requests.Clear();
		list = new List<MsgVsReqEntry>();
		orders = new List<MsgVsReqEntry>();
		held = null;
		known.Clear();
		pending.Clear();
		filling.Clear();
		waiting.Clear();
		seen.Clear();
		placed.Clear();
		committing.Clear();
		mineFor = null;
		wasUp = false;
		syncDirty = true;
		lastLobbyDay = -1;
		brokerUses = 0;
		brokerWeek = -1;
		heldTrades = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (Net.LinkServer)
		{
			LoadHost();
		}
	}

	// ---- Item kinds

	/// Grades of water a request may ask for: Basewater, High Quality, Pure; EmptyGrade asks for the empty container.
	internal const int Grades = 3;

	internal const int EmptyGrade = -1;

	/// An empty container's price when the game gives it none.
	private const int EmptyFloor = 5;

	/// Each grade's lowest purity and the game's water index for it.
	private static readonly int[] gradePurity = new int[3] { WaterFeatureHelper.BASE_WATER_PURITY, WaterFeatureHelper.HIGH_QUALITY_WATER_PURITY, WaterFeatureHelper.PURE_WATER_PURITY };

	private static readonly int[] gradeIndex = new int[3] { WaterFeatureHelper.BASE_WATER_INDEX, WaterFeatureHelper.HIGH_QUALITY_WATER_INDEX, WaterFeatureHelper.PURE_WATER_INDEX };

	internal static bool ValidGrade(int grade)
	{
		return grade >= EmptyGrade && grade < Grades;
	}

	internal static int GradePurity(int grade)
	{
		return gradePurity[(grade >= 0 && grade < Grades) ? grade : 0];
	}

	/// The game's own name of a grade's water, or "Empty".
	internal static string GradeName(int grade)
	{
		return (grade == EmptyGrade) ? Lang.Tr("Empty") : WaterFeatureHelper.GetWaterDisplayName(GradePurity(grade));
	}

	internal static VsReqKind KindOf(string id)
	{
		return KindOf(id, 0);
	}

	/// The kind as asked for at a grade; null for a grade other than 0 of a kind that holds no water.
	internal static VsReqKind KindOf(string id, int grade)
	{
		if (string.IsNullOrEmpty(id) || !ValidGrade(grade))
		{
			return null;
		}
		if (grade != 0)
		{
			VsReqKind vsReqKind = KindOf(id, 0);
			if (vsReqKind == null || !vsReqKind.Water)
			{
				return null;
			}
		}
		string key = (grade == 0) ? id : (id + "@" + grade.ToString(CultureInfo.InvariantCulture));
		if (kinds.TryGetValue(key, out var value))
		{
			return value;
		}
		// Some of the game's item factories roll the game's random numbers; the roll is put back.
		UnityEngine.Random.State state = UnityEngine.Random.state;
		try
		{
			return MakeKind(id, grade, key);
		}
		finally
		{
			UnityEngine.Random.state = state;
		}
	}

	private static VsReqKind MakeKind(string id, int grade, string key)
	{
		VsReqKind value;
		GameItem gameItem = null;
		try
		{
			gameItem = DirectoryMaster.Item(id, isOwned: false);
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the item kind " + id + " could not be made: " + ex.Message);
		}
		if (gameItem == null)
		{
			return null;
		}
		value = new VsReqKind
		{
			Id = id,
			Grade = grade
		};
		try
		{
			value.Name = gameItem.GetDisplayName();
			value.Value = (int)Math.Max(0L, Math.Min(100000L, gameItem.unitValue));
			if (IsWaterKind(gameItem))
			{
				// A bottle is worth its water: the reference copy is filled with the grade's water at its lowest purity,
				// and priced with its bottle and no events.
				value.Water = true;
				FillAtGrade(gameItem, grade);
				value.Value = (int)Math.Max(0L, Math.Min(100000L, gameItem.GetCurrentValue(useRetailMarkup: false, withChild: true, includeEvents: false, forceMarkup: false, 0L)));
				if (grade == EmptyGrade)
				{
					// The container alone: the game's value of a fresh empty one, its base price, or a small floor.
					if (value.Value <= 0)
					{
						value.Value = WaterHelper.GetContainerPrice(gameItem);
					}
					value.Value = (value.Value > 0) ? value.Value : EmptyFloor;
					value.Name = Lang.Trf("{0}, empty", value.Name);
				}
				else
				{
					value.Name = Lang.Trf("{0}, full of {1} or better", value.Name, GradeName(grade));
				}
				Log.Info("versus: the item kind " + id + " is asked for full of water: " + WaterHelper.GetTotalVolume(gameItem) / 1000 + " ml at purity " + WaterHelper.GetWaterPurity(gameItem) + " is worth " + value.Value);
			}
			value.Why = Disallowed(gameItem);
			if (value.Why == null && value.Value <= 0)
			{
				value.Why = Lang.Tr("It has no value to offer against.");
			}
			value.Allowed = value.Why == null;
			value.Why = value.Why ?? "";
			GameItemElement gameItemElement = gameItem as GameItemElement;
			if (gameItemElement != null)
			{
				value.Icon = gameItemElement.ResolveSpriteByName(gameItem.spritePath);
			}
		}
		catch (Exception ex2)
		{
			value.Allowed = false;
			value.Why = Lang.Tr("The game could not read this item.");
			Log.Warn("versus: reading the item kind " + id + " threw: " + ex2.Message);
			// Not kept: a water bottle is filled through the shop's own handlers, which may not be up yet.
			return value;
		}
		finally
		{
			try
			{
				gameItem.Destroy();
			}
			catch
			{
			}
		}
		kinds[key] = value;
		return value;
	}

	/// Fills a liquid container with the grade's water at the grade's lowest purity.
	internal static void FillAtGrade(GameItem item, int grade)
	{
		if (grade == EmptyGrade)
		{
			return;
		}
		int num = GradePurity(grade);
		WaterHelper.AddWater(item, gradeIndex[ValidGrade(grade) ? grade : 0], -1, useRange: true, num, num);
	}

	/// Why a request may not ask for this item, or null: no machines, containers or documents.
	internal static string Disallowed(GameItem item)
	{
		if (Specs.Machine(item) || item.IsGameItemType("MACHINE"))
		{
			return Lang.Tr("Machines cannot be requested.");
		}
		if (item.IsTag("CONTAINER_TAG") || item.IsGameItemType("CONTAINER_TAG") || item.IsTag("LOCKED_CONTAINER_TAG"))
		{
			return Lang.Tr("Containers cannot be requested.");
		}
		// Guides, permits and story papers are important; scratchers are plain documents.
		if (item.IsTag("IMPORTANT_TAG"))
		{
			return Lang.Tr("Documents cannot be requested.");
		}
		return null;
	}

	/// The game's water bottles, flasks and jugs; not wine bottles.
	internal static bool IsWaterKind(GameItem item)
	{
		return item != null && item.IsTag(WaterHelper.LIQUID_CONTAINER_TAG) && !item.IsTag("WINE_CONTAINER_TAG");
	}

	internal static string NotFullOfWater(GameItem item)
	{
		return NotFullOfWater(item, 0);
	}

	/// Why this liquid container does not fill a request for water of a grade, or null: it must be full or almost full by
	/// the game's own measure, of the grade's lowest purity or better, labelled as what it is. For EmptyGrade it must hold
	/// no liquid at all.
	internal static string NotFullOfWater(GameItem item, int grade)
	{
		if (!IsWaterKind(item) || item.IsTag("CHEMICAL_PRODUCT_TAG"))
		{
			return "not a water container";
		}
		if (grade == EmptyGrade)
		{
			return (WaterHelper.IsEmpty(item) && WaterHelper.GetTotalVolume(item) == 0) ? null : ("not empty (" + WaterHelper.GetTotalVolume(item) + ")");
		}
		string text = WaterHelper.GetEstimatedVolume(WaterHelper.GetTotalVolume(item), WaterHelper.GetTotalCapacity(item));
		if (text != "Full" && text != "Almost Full")
		{
			return "not full (" + text + ")";
		}
		int waterPurity = WaterHelper.GetWaterPurity(item);
		if (waterPurity < GradePurity(grade))
		{
			return "below the grade (purity " + waterPurity + ", wanted " + GradePurity(grade) + ")";
		}
		ItemFeature itemFeature = item.FindItemFeatureByCategory("CATEGORY_WATER_PURITY");
		if (itemFeature == null || itemFeature.isDisabled)
		{
			return "no purity";
		}
		int purity = itemFeature.IsExposed() ? waterPurity : itemFeature.customIntValue1;
		if (WaterFeatureHelper.GetPurityArrayIndex(purity) != WaterFeatureHelper.GetPurityArrayIndex(waterPurity) || VendingMachineHelper.IsMislabelled(item))
		{
			return "mislabelled (labelled " + purity + ", purity " + waterPurity + ")";
		}
		return null;
	}

	/// The game's check for a rival's request or a faction order: a water kind takes only bottles full of its grade.
	internal static bool CanFill(StoreRequest r, GameItem item)
	{
		VsReqKind vsReqKind = KindOf(r.requiredItem);
		return vsReqKind == null || !vsReqKind.Water || NotFullOfWater(item, GradeOf(r)) == null;
	}

	/// The grade of the run's request behind this board card; 0 for any other.
	internal static int GradeOf(StoreRequest r)
	{
		if (!IsRival(r))
		{
			return 0;
		}
		string id = r.id.Substring(IdPrefix.Length);
		MsgVsReqEntry msgVsReqEntry = list.FirstOrDefault((MsgVsReqEntry e) => e.id == id) ?? orders.FirstOrDefault((MsgVsReqEntry e) => e.id == id);
		return (msgVsReqEntry != null && ValidGrade(msgVsReqEntry.grade)) ? msgVsReqEntry.grade : 0;
	}

	/// Kinds of items this shop holds that a request may ask for, by name.
	internal static List<VsReqKind> ShopKinds(int max)
	{
		List<VsReqKind> list2 = new List<VsReqKind>();
		try
		{
			EmporiumEntry instance = EmporiumEntry.Instance;
			if ((Object)(object)instance == (Object)null)
			{
				return list2;
			}
			HashSet<GameItem> hashSet = new HashSet<GameItem>();
			if (instance.trashInvElement != null)
			{
				List<GameItem> list3 = new List<GameItem>();
				GraphUtils.CollectAllChildrenType(instance.trashInvElement, list3);
				hashSet.UnionWith(list3);
			}
			HashSet<string> hashSet2 = new HashSet<string>(StringComparer.Ordinal);
			foreach (GameItem item in instance.GetAllOwnedItems())
			{
				if (item != null && !hashSet.Contains(item) && !string.IsNullOrEmpty(item.identifier) && Disallowed(item) == null)
				{
					hashSet2.Add(item.identifier);
				}
			}
			foreach (string item2 in hashSet2)
			{
				VsReqKind vsReqKind = KindOf(item2);
				if (vsReqKind != null && vsReqKind.Allowed)
				{
					list2.Add(vsReqKind);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: listing the shop's item kinds threw: " + ex.Message);
		}
		return list2.OrderBy((VsReqKind k) => k.Name, StringComparer.CurrentCultureIgnoreCase).Take(max).ToList();
	}

	/// The kinds the game's own requests ask for, less those given.
	internal static List<VsReqKind> StationKindList(IEnumerable<VsReqKind> except, int max)
	{
		HashSet<string> hashSet = new HashSet<string>(except.Select((VsReqKind k) => k.Id), StringComparer.Ordinal);
		return StationKinds.Where((string id) => !hashSet.Contains(id)).Select((string id) => KindOf(id)).Where((VsReqKind k) => k != null && k.Allowed).Take(max).ToList();
	}

	// ---- Every item kind, for the window's search

	/// The game's item directories a request never draws from: furniture and bays, containers, kinds the game does
	/// not use, and the empty ones.
	private static readonly HashSet<string> catalogSkips = new HashSet<string>(StringComparer.Ordinal) { "FurnitureItemDirectory", "ShipSystemDirectory", "ShipItemDirectory", "ContainerItemDirectory", "UnusedDirectory", "KeyItemDirectory", "PlayerAbilityItemDirectory", "TechnicianBackpackDirectory", "OrganDirectory" };

	private const int CatalogPerTick = 40;

	private static List<string> catalogIds;

	private static int catalogAt;

	/// Id and name of every kind a request may ask for, in the game's directory order until done, then by name.
	private static readonly List<KeyValuePair<string, string>> catalog = new List<KeyValuePair<string, string>>();

	private static bool catalogWanted;

	internal static int CatalogSkipped;

	internal static bool CatalogDone => catalogIds != null && catalogAt >= catalogIds.Count;

	internal static int CatalogCount => catalog.Count;

	/// Asks for the catalog: the tick makes CatalogPerTick kinds a frame until it is done.
	internal static void WantCatalog()
	{
		catalogWanted = true;
	}

	/// Makes the whole catalog now.
	internal static void BuildCatalog()
	{
		catalogWanted = true;
		StepCatalog(int.MaxValue);
	}

	[SystemTick]
	private static void CatalogTick()
	{
		if (!catalogWanted || CatalogDone)
		{
			return;
		}
		try
		{
			StepCatalog(CatalogPerTick);
		}
		catch (Exception ex)
		{
			catalogWanted = false;
			Log.Warn("versus: listing every item kind threw: " + ex.Message);
		}
	}

	/// Makes and reads up to budget more kinds with the game's own factories, as its recycler does, and destroys them.
	private static void StepCatalog(int budget)
	{
		if (catalogIds == null)
		{
			List<string> list2 = new List<string>();
			HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
			foreach (string item in DirectoryMaster.GetDictionaryClassNameList<GameItem>())
			{
				if (catalogSkips.Contains(item))
				{
					continue;
				}
				foreach (string item2 in DirectoryMaster.GetIdentifierList<GameItem>(item))
				{
					if (!string.IsNullOrEmpty(item2) && !ItemSpawnerHiddenList.IsHidden(item2) && !Blacklist.Contains(item2) && hashSet.Add(item2))
					{
						list2.Add(item2);
					}
				}
			}
			if (list2.Count == 0)
			{
				return;
			}
			catalogIds = list2;
			catalogAt = 0;
			catalog.Clear();
		}
		bool flag = CatalogDone;
		UnityEngine.Random.State state = UnityEngine.Random.state;
		try
		{
			for (int i = 0; i < budget && catalogAt < catalogIds.Count; i++)
			{
				string text = catalogIds[catalogAt++];
				GameItem gameItem = null;
				try
				{
					gameItem = DirectoryMaster.Create<GameItem>(text);
					if (gameItem != null && Disallowed(gameItem) == null && (gameItem.unitValue > 0 || IsWaterKind(gameItem)))
					{
						catalog.Add(new KeyValuePair<string, string>(text, gameItem.GetDisplayName()));
					}
				}
				catch (Exception ex)
				{
					CatalogSkipped++;
					Log.Info("versus: the item kind " + text + " is left out of the search: " + ex.Message);
				}
				finally
				{
					try
					{
						gameItem?.Destroy();
					}
					catch
					{
					}
				}
			}
		}
		finally
		{
			UnityEngine.Random.state = state;
		}
		if (!flag && CatalogDone)
		{
			catalog.Sort((KeyValuePair<string, string> a, KeyValuePair<string, string> b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Value, b.Value));
			Log.Info("versus: " + catalog.Count + " of " + catalogIds.Count + " item kind(s) can be searched for (" + CatalogSkipped + " could not be made)");
			ProbablyTogether.UI.VersusRequestWindow.CatalogReady();
		}
	}

	/// Kinds whose name holds the text, those starting with it first, allowed and of value only.
	internal static List<VsReqKind> Search(string text, int max)
	{
		List<VsReqKind> list2 = new List<VsReqKind>();
		text = (text ?? "").Trim();
		if (text.Length == 0)
		{
			return list2;
		}
		IEnumerable<KeyValuePair<string, string>> source = catalog.Where((KeyValuePair<string, string> e) => e.Value != null && e.Value.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0).OrderBy((KeyValuePair<string, string> e) => (!e.Value.StartsWith(text, StringComparison.CurrentCultureIgnoreCase)) ? 1 : 0).ToList();
		foreach (KeyValuePair<string, string> item in source)
		{
			VsReqKind vsReqKind = KindOf(item.Key);
			if (vsReqKind != null && vsReqKind.Allowed && vsReqKind.Value > 0)
			{
				list2.Add(vsReqKind);
				if (list2.Count >= max)
				{
					break;
				}
			}
		}
		return list2;
	}

	// ---- Trades' own goods

	/// Kinds no request may ask for, set by hand.
	internal static readonly HashSet<string> Blacklist = new HashSet<string>(StringComparer.Ordinal);

	/// Every printer chip but the glass ones is the Gunsmith's: a recipe of their printer, sold by their supplier, their
	/// permits' and reloading's stock or paid for gun orders.
	private const string ChipPrefix = "printer_chip_";

	/// Chips the Inventor sells to any shop with a printer, which Joe Wild's Jackson and Winemaker give everyone.
	private static readonly HashSet<string> openChips = new HashSet<string>(StringComparer.Ordinal) { "printer_chip_empty_beer_bottle", "printer_chip_wine_bottle" };

	/// Kinds only one trade brings into the game (by the game's 1.0.1.5 code: made only by its machines or harvests,
	/// or sold only by its own supplier, kit or trade-group upgrades). A kind sold or dropped anywhere else is nobody's.
	private static readonly Dictionary<string, string> tradeKinds = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		{ "printer_module_metal", "GUNSMITH" },
		{ "printer_module_cnc", "GUNSMITH" },
		{ "printer_module_melee_batch", "GUNSMITH" },
		{ "handmade_pistol_frame", "GUNSMITH" },
		{ "heavy_handmade_pistol_frame", "GUNSMITH" },
		{ "stinger_smg_frame", "GUNSMITH" },
		{ "decker_smg_frame", "GUNSMITH" },
		{ "used_casing_22", "GUNSMITH" },
		{ "used_casing_10", "GUNSMITH" },
		{ "ammo_display", "GUNSMITH" },
		{ "grip_gel", "GUNSMITH" },
		{ "internal_springs", "GUNSMITH" },
		{ "internal_springs_improved", "GUNSMITH" },
		{ "match_barrel", "GUNSMITH" },
		{ "pistol_switch", "GUNSMITH" },
		{ "trigger_group", "GUNSMITH" },
		{ "laser_toy", "GUNSMITH" },
		{ "rds_makeshift", "GUNSMITH" },
		{ "mag_22", "GUNSMITH" },
		{ "mag_22_high", "GUNSMITH" },
		{ "mag_22_ext", "GUNSMITH" },
		{ "double_barrel_stock", "GUNSMITH" },
		{ "double_barrel_pistol_grip", "GUNSMITH" },
		{ "nightmare_dust", "DRUG_DEALER" },
		{ "evaporator_module_solvent_recovery", "DRUG_DEALER" },
		{ "chem_scanner", "DRUG_DEALER" },
		{ "chem_module", "DRUG_DEALER" },
		{ "1ml_dropper", "DRUG_DEALER" },
		{ "5ml_dropper", "DRUG_DEALER" },
		{ "25ml_cylinder", "DRUG_DEALER" },
		{ "100ml_cylinder", "DRUG_DEALER" },
		{ "pipette", "DRUG_DEALER" },
		{ "fillerweed", "FARMER" },
		{ "kotton_fiber", "FARMER" },
		{ "meal_cap", "FARMER" },
		{ "hydroreed_filter", "FARMER" },
		{ "plant_analyser", "FARMER" },
		{ "farm_module_nutrifruit", "FARMER" },
		{ "farm_module_dream_cap", "FARMER" },
		{ "farm_module_kotton_loom", "FARMER" },
		{ "farm_module_nightmare_cap", "FARMER" },
		{ "farm_module_fillerweed_production", "FARMER" },
		{ "farm_module_hydroreed_filter", "FARMER" },
		{ "farm_module_smuggler", "FARMER" },
		{ "dream_cap_seed", "FARMER" },
		{ "fillerweed_seed", "FARMER" },
		{ "bloomberry_seed", "FARMER" },
		{ "plant_dna_disk", "FARMER" },
		{ "dna_manipulator_module_stabilizer", "FARMER" },
		{ "dna_manipulator_module_positive_filter", "FARMER" },
		{ "dna_manipulator_module_negative_filter", "FARMER" },
		{ "dna_manipulator_module_precision", "FARMER" },
		{ "serum_red", "RANCHER" },
		{ "serum_green", "RANCHER" },
		{ "feces_small", "RANCHER" },
		{ "feces_medium", "RANCHER" },
		{ "feces_large", "RANCHER" },
		{ "tiny_fish_fillet", "AQUAFARMER" },
		{ "small_fish_fillet", "AQUAFARMER" },
		{ "fish_fillet", "AQUAFARMER" },
		{ "large_fish_fillet", "AQUAFARMER" },
		{ "small_eel_fillet", "AQUAFARMER" },
		{ "eel_fillet", "AQUAFARMER" },
		{ "fish_scrap", "AQUAFARMER" },
		{ "caviar", "AQUAFARMER" },
		{ "sturgeon_roe", "AQUAFARMER" },
		{ "industrial_fish_feed", "AQUAFARMER" },
		{ "gutterflow_pellet", "AQUAFARMER" },
		{ "tilapia", "AQUAFARMER" },
		{ "tilapia_roe", "AQUAFARMER" },
		{ "tilapia_fry", "AQUAFARMER" },
		{ "eel", "AQUAFARMER" },
		{ "electric_eel", "AQUAFARMER" },
		{ "sturgeon", "AQUAFARMER" },
		{ "tilapia_skin_graft", "AQUAFARMER" },
		{ "rm_screw_set", "SCAV" },
		{ "rm_access_panel", "SCAV" },
		{ "rm_access_panel_small", "SCAV" },
		{ "rm_card_swiper", "SCAV" },
		{ "rm_wire_set", "SCAV" },
		{ "rm_structural_panel", "SCAV" },
		{ "rm_reinforced_panel", "SCAV" },
		{ "rm_anti_tamper_powered", "SCAV" }
	};

	/// Each trade's own Specialist group (SpecialistHelper.UpgradeGroups): a shop that opened it gets the trade's supply.
	private static readonly Dictionary<string, string> tradeGroups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		{ "GUNSMITH", SpecialistHelper.GROUP_GUNSMITH },
		{ "DRUG_DEALER", SpecialistHelper.GROUP_CHEMIST },
		{ "FARMER", SpecialistHelper.GROUP_FARMER },
		{ "RANCHER", SpecialistHelper.GROUP_RANCHER },
		{ "AQUAFARMER", SpecialistHelper.GROUP_AQUACULTURE },
		{ "SCAV", SpecialistHelper.GROUP_JUNKER }
	};

	/// The host's trades held in the run, as its last list said.
	private static HashSet<string> heldTrades = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	internal static IEnumerable<string> TradeKinds => tradeKinds.Keys;

	/// The trade (its StartType name) whose goods this kind is, or null.
	internal static string TradeOf(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return null;
		}
		if (tradeKinds.TryGetValue(id, out var value))
		{
			return value;
		}
		return (id.StartsWith(ChipPrefix, StringComparison.Ordinal) && !openChips.Contains(id)) ? "GUNSMITH" : null;
	}

	/// Some shop of the run that is still in it supplies this trade: it is the shop's own, or the shop opened the trade's
	/// Specialist group through Joe Wild. This copy's own shop counts; a client takes the others' from the host's list.
	internal static bool TradeHeld(string trade)
	{
		if (string.IsNullOrEmpty(trade))
		{
			return true;
		}
		string group = tradeGroups.TryGetValue(trade, out var value) ? value : null;
		PlayerStore store = Game.Store;
		if (store != null && Versus.ShopUp)
		{
			if (!Net.LinkServer && string.Equals(store.startType.ToString(), trade, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
			if (group != null && VersusOrders.LocalGroups().Contains(group))
			{
				return true;
			}
		}
		if (Versus.RunRows.Any((VsRow r) => r != null && !r.retired && string.Equals(r.spec, trade, StringComparison.OrdinalIgnoreCase)))
		{
			return true;
		}
		if (Net.LinkServer)
		{
			return group != null && VersusOrders.ShopGroups().Any((KeyValuePair<string, HashSet<string>> s) => s.Value.Contains(group));
		}
		return heldTrades.Contains(trade);
	}

	/// Host: the trades some shop of the run supplies, for the copies' own checks.
	private static List<string> HeldTrades()
	{
		return tradeGroups.Keys.Where(TradeHeld).ToList();
	}

	/// Why nobody may ask for this kind in this run, or null: it is set by hand, or its trade is nobody's here.
	internal static string TradeRefusal(string id)
	{
		if (id != null && Blacklist.Contains(id))
		{
			return Lang.Tr("Nobody on the street deals in that.");
		}
		string text = TradeOf(id);
		if (text == null || TradeHeld(text))
		{
			return null;
		}
		return Lang.Trf("Nobody on the street deals in that. It is {0} work.", Specs.Label(text));
	}

	internal static int Base(VsReqKind kind, int count)
	{
		return (kind == null) ? 0 : (kind.Value * Math.Max(1, count));
	}

	internal static int MinOffer(VsReqKind kind, int count)
	{
		return Math.Max(1, (int)Math.Ceiling((double)Base(kind, count) * (double)(100 - Spread) / 100.0));
	}

	internal static int MaxOffer(VsReqKind kind, int count)
	{
		return Math.Max(MinOffer(kind, count), (int)Math.Floor((double)Base(kind, count) * (double)(100 + Spread) / 100.0));
	}

	internal static int Tax(int offer, int days)
	{
		return Math.Max(MinTax, (int)Math.Round((double)offer * (double)TaxPercentPerDay / 100.0 * (double)days, MidpointRounding.AwayFromZero));
	}

	internal static int Week(int lobbyDay)
	{
		return Math.Max(0, lobbyDay - 1) / WeekDays;
	}

	/// The broker's price for count of a kind after uses orders this week.
	internal static int BrokerPrice(VsReqKind kind, int count, int uses)
	{
		long num = (long)Base(kind, count) * (long)(BrokerPercent + BrokerStep * Math.Max(0, uses));
		return (int)Math.Max(1L, Math.Min(int.MaxValue, (long)Math.Round((double)num / 100.0, MidpointRounding.AwayFromZero)));
	}

	/// This copy's broker orders this week, those the host has not answered yet included.
	internal static int BrokerUses => ((brokerWeek == Week(LobbyDay)) ? brokerUses : 0) + pending.Values.Count((MsgVsReqPost p) => p.broker);

	internal static int BrokerPriceNow(VsReqKind kind, int count)
	{
		return BrokerPrice(kind, count, BrokerUses);
	}

	internal static bool Unlocked()
	{
		PlayerStore store = Game.Store;
		if (store?.networkUpgrade != null && store.networkUpgrade.TryGetValue(Upgrade, out var value) && value != null)
		{
			return value.IsUnlocked();
		}
		return false;
	}

	// ---- Posting (this copy)

	/// This copy's open requests and those the host has not answered yet.
	internal static int MyOpen => list.Count((MsgVsReqEntry e) => e.player == Net.LocalPlayer) + pending.Values.Count((MsgVsReqPost p) => !p.broker);

	internal static IEnumerable<MsgVsReqEntry> Mine => list.Where((MsgVsReqEntry e) => e.player == Net.LocalPlayer);

	/// Why this copy cannot post the request now, or null. The host checks again.
	internal static string LocalRefusal(string item, int count, int offer, int days, int grade = 0)
	{
		string text = BaseRefusal(item, count, grade);
		if (text != null)
		{
			return text;
		}
		VsReqKind vsReqKind = KindOf(item, grade);
		if (days < MinDays || days > MaxDays)
		{
			return Lang.Trf("A request lasts {0} to {1} days.", MinDays.ToString(CultureInfo.InvariantCulture), MaxDays.ToString(CultureInfo.InvariantCulture));
		}
		if (offer < MinOffer(vsReqKind, count) || offer > MaxOffer(vsReqKind, count))
		{
			return Lang.Trf("The offer must be {0} to {1}.", MinOffer(vsReqKind, count).ToString(CultureInfo.InvariantCulture), MaxOffer(vsReqKind, count).ToString(CultureInfo.InvariantCulture));
		}
		if (MyOpen >= MaxOpen)
		{
			return Lang.Trf("You have {0} open requests already.", MaxOpen.ToString(CultureInfo.InvariantCulture));
		}
		int num = offer + Tax(offer, days);
		PlayerStore store = Game.Store;
		if (store.playerCash < num)
		{
			return Lang.Trf("Costs {0} with the tax; you have {1}.", num.ToString(CultureInfo.InvariantCulture), store.playerCash.ToString(CultureInfo.InvariantCulture));
		}
		return null;
	}

	/// Why this copy cannot order from the broker now, or null. The host checks again.
	internal static string LocalBrokerRefusal(string item, int count, int grade = 0)
	{
		if (!Versus.MarketAdditions)
		{
			return Lang.Tr("There's no broker on this street.");
		}
		string text = BaseRefusal(item, count, grade);
		if (text != null)
		{
			return text;
		}
		int num = BrokerPriceNow(KindOf(item, grade), count);
		PlayerStore store = Game.Store;
		if (store.playerCash < num)
		{
			return Lang.Trf("The broker wants {0}; you have {1}.", num.ToString(CultureInfo.InvariantCulture), store.playerCash.ToString(CultureInfo.InvariantCulture));
		}
		return null;
	}

	/// What a request and a broker's order both need: the run, the shop, the upgrade, an allowed kind and a count.
	private static string BaseRefusal(string item, int count, int grade)
	{
		if (!Net.Versus || Versus.Rules == null)
		{
			return Lang.Tr("Not in a Rival Shops run.");
		}
		if (Versus.Ended)
		{
			return Lang.Tr("The run is over.");
		}
		PlayerStore store = Game.Store;
		if (!Versus.ShopUp || store == null)
		{
			return Lang.Tr("Your shop is not up.");
		}
		if (!Unlocked())
		{
			return Lang.Tr("Needs Joe Wild's Marketplace Requests.");
		}
		VsReqKind vsReqKind = KindOf(item, grade);
		if (vsReqKind == null)
		{
			return Lang.Tr("Pick an item.");
		}
		if (!vsReqKind.Allowed)
		{
			return vsReqKind.Why;
		}
		string text = TradeRefusal(item);
		if (text != null)
		{
			return text;
		}
		if (count < 1 || count > MaxCount)
		{
			return Lang.Trf("Ask for 1 to {0}.", MaxCount.ToString(CultureInfo.InvariantCulture));
		}
		return null;
	}

	/// Posts a request: the tax and the offer are paid now; the host's refusal pays both back.
	internal static string Post(string item, int count, int offer, int days, int grade = 0)
	{
		EnsureRun();
		string text = LocalRefusal(item, count, offer, days, grade);
		if (text != null)
		{
			LastAnswer = text;
			return text;
		}
		PlayerStore store = Game.Store;
		int num = Tax(offer, days);
		store.playerCash -= offer + num;
		MsgVsReqPost msgVsReqPost = new MsgVsReqPost
		{
			nonce = ++nonce,
			item = item,
			grade = grade,
			count = count,
			offer = offer,
			tax = num,
			days = days
		};
		pending[msgVsReqPost.nonce] = msgVsReqPost;
		LastAnswer = "sent";
		Log.Info("versus: posting a request for " + count + " " + item + " at " + offer + " for " + days + " day(s), tax " + num + "; cash now " + store.playerCash);
		Versus.ToHost(KPost, msgVsReqPost);
		return null;
	}

	/// Bots only: sends a request past this copy's own checks, so the host's are tried; paid and paid back as Post.
	internal static void PostUnchecked(string item, int count, int offer, int days, int grade = 0)
	{
		EnsureRun();
		PlayerStore store = Game.Store;
		int num = Tax(offer, days);
		store.playerCash -= offer + num;
		MsgVsReqPost msgVsReqPost = new MsgVsReqPost
		{
			nonce = ++nonce,
			item = item,
			grade = grade,
			count = count,
			offer = offer,
			tax = num,
			days = days
		};
		pending[msgVsReqPost.nonce] = msgVsReqPost;
		LastAnswer = "sent";
		Log.Info("versus: sending the host a request for " + count + " " + item + " at " + offer + " unchecked");
		Versus.ToHost(KPost, msgVsReqPost);
	}

	/// Bots only: sends a broker's order past this copy's own checks, so the host's are tried; paid and paid back as
	/// OrderFromBroker.
	internal static void OrderFromBrokerUnchecked(string item, int count, int offer)
	{
		EnsureRun();
		PlayerStore store = Game.Store;
		store.playerCash -= offer;
		MsgVsReqPost msgVsReqPost = new MsgVsReqPost
		{
			nonce = ++nonce,
			broker = true,
			item = item,
			count = count,
			offer = offer
		};
		pending[msgVsReqPost.nonce] = msgVsReqPost;
		LastAnswer = "sent";
		Log.Info("versus: sending the host a broker's order for " + count + " " + item + " at " + offer + " unchecked");
		Versus.ToHost(KPost, msgVsReqPost);
	}

	/// Orders from the broker: the price is paid now and not returned; the host's refusal pays it back.
	internal static string OrderFromBroker(string item, int count, int grade = 0)
	{
		EnsureRun();
		string text = LocalBrokerRefusal(item, count, grade);
		if (text != null)
		{
			LastAnswer = text;
			return text;
		}
		PlayerStore store = Game.Store;
		int num = BrokerPriceNow(KindOf(item, grade), count);
		store.playerCash -= num;
		MsgVsReqPost msgVsReqPost = new MsgVsReqPost
		{
			nonce = ++nonce,
			broker = true,
			item = item,
			grade = grade,
			count = count,
			offer = num
		};
		pending[msgVsReqPost.nonce] = msgVsReqPost;
		LastAnswer = "sent";
		Log.Info("versus: ordering " + count + " " + item + " from the broker at " + num + " (order " + (BrokerUses) + " this week); cash now " + store.playerCash);
		Versus.ToHost(KPost, msgVsReqPost);
		return null;
	}

	private static void ClientPosted(JToken d)
	{
		MsgVsReqPosted m = Wire.To<MsgVsReqPosted>(d);
		if (m == null || !pending.TryGetValue(m.nonce, out var value))
		{
			return;
		}
		pending.Remove(m.nonce);
		PlayerStore store = Game.Store;
		VsReqKind vsReqKind = KindOf(value.item, value.grade);
		string text = vsReqKind?.Name ?? value.item;
		if (value.broker)
		{
			BrokerPosted(m, value, text);
			return;
		}
		if (!m.ok)
		{
			Refused++;
			if (store != null)
			{
				store.playerCash += value.offer + value.tax;
			}
			LastAnswer = m.why;
			Log.Info("versus: the host refused our request for " + value.item + " (" + m.why + "); " + (value.offer + value.tax) + " paid back");
			ProbablyTogether.UI.Notices.Show(Lang.Trf("Your request was turned down: {0}. Your money is back.", m.why), "versus");
		}
		else
		{
			Posted++;
			TaxPaid += value.tax;
			LastAnswer = "ok";
			Log.Info("versus: our request " + m.id + " is up: " + value.count + " " + value.item + " at " + value.offer + " for " + value.days + " day(s); tax " + value.tax + " paid");
			ProbablyTogether.UI.Notices.Show(Lang.Trf("Your request for {0} {1} is on your rivals' boards. The tax of {2} is paid; the host holds your offer of {3}.", value.count.ToString(CultureInfo.InvariantCulture), text, value.tax.ToString(CultureInfo.InvariantCulture), value.offer.ToString(CultureInfo.InvariantCulture)), "versus");
		}
		ProbablyTogether.UI.VersusRequestWindow.Refresh();
	}

	private static void BrokerPosted(MsgVsReqPosted m, MsgVsReqPost value, string name)
	{
		PlayerStore store = Game.Store;
		if (!m.ok)
		{
			Refused++;
			if (store != null)
			{
				store.playerCash += value.offer;
			}
			LastAnswer = m.why;
			Log.Info("versus: the host refused our broker's order for " + value.item + " (" + m.why + "); " + value.offer + " paid back");
			ProbablyTogether.UI.Notices.Show(Lang.Trf("The broker turned the order down: {0}. Your money is back.", m.why), "versus");
		}
		else
		{
			BrokerOrdered++;
			BrokerPaid += value.offer;
			if (brokerWeek != Week(LobbyDay))
			{
				brokerWeek = Week(LobbyDay);
				brokerUses = 0;
			}
			brokerUses++;
			LastAnswer = "ok";
			Log.Info("versus: the broker took our order " + m.id + ": " + value.count + " " + value.item + " for " + value.offer + "; tomorrow on our counter");
			ProbablyTogether.UI.Notices.Show(Lang.Trf("The broker will find {0} {1} by tomorrow morning.", value.count.ToString(CultureInfo.InvariantCulture), name), "versus");
		}
		ProbablyTogether.UI.VersusRequestWindow.Refresh();
	}

	// ---- Host: the list

	private static string HostFile => (Versus.RunFolder != null) ? (Versus.RunFolder + "/requests.json") : null;

	private static void SaveHost()
	{
		try
		{
			if (HostFile != null)
			{
				File.WriteAllText(HostFile, JArray.FromObject(requests, Wire.Serializer).ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: requests.json could not be written: " + ex.Message);
		}
	}

	private static void LoadHost()
	{
		requests.Clear();
		try
		{
			if (HostFile != null && File.Exists(HostFile))
			{
				requests.AddRange(JArray.Parse(File.ReadAllText(HostFile)).ToObject<List<VsRequest>>(Wire.Serializer) ?? new List<VsRequest>());
				Log.Info("versus: " + requests.Count((VsRequest q) => q.state == "open") + " open request(s) read back from requests.json");
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: requests.json could not be read: " + ex.Message);
		}
	}

	private static MsgVsReqList BuildList()
	{
		int lobbyDay = LobbyDay;
		List<MsgVsReqEntry> source = requests.Where((VsRequest q) => q.state == "open").Select((VsRequest q) => new MsgVsReqEntry
		{
			id = q.id,
			player = q.player,
			name = q.name,
			item = q.item,
			itemName = q.itemName,
			grade = q.grade,
			count = q.count,
			offer = q.offer,
			left = Math.Max(1, q.expires - lobbyDay),
			faction = q.faction ?? "",
			order = q.order ?? "",
			title = q.title ?? "",
			desc = q.desc ?? "",
			rep = q.rep
		}).ToList();
		return new MsgVsReqList
		{
			lobbyDay = lobbyDay,
			open = source.Where((MsgVsReqEntry e) => e.faction.Length == 0).ToList(),
			orders = source.Where((MsgVsReqEntry e) => e.faction.Length > 0).ToList(),
			brokerWeek = Week(lobbyDay),
			broker = Versus.Board.Select((VsRow r) => new MsgVsReqUses
			{
				player = r.player,
				uses = BrokerUsesOf(r.player)
			}).Where((MsgVsReqUses u) => u.uses > 0).ToList(),
			held = HeldTrades()
		};
	}

	/// Host: a player's broker orders in this lobby week, from the run's own record.
	private static int BrokerUsesOf(int player)
	{
		int week = Week(LobbyDay);
		return requests.Count((VsRequest q) => q.broker && Same(q, player) && Week(q.lobbyDay) == week);
	}

	// ---- Host: faction orders (VersusOrders posts, settles and calls them off)

	internal static bool IsOrder(VsRequest q)
	{
		return q != null && !string.IsNullOrEmpty(q.faction);
	}

	/// Host: a faction's order on every board; the game's own reward pays whoever fills it. Not sent until Publish.
	internal static VsRequest AddOrder(string order, string faction, string requester, string title, string desc, string item, int count, int reward, int rep, int days)
	{
		EnsureRun();
		VsReqKind vsReqKind = KindOf(item);
		if (vsReqKind == null || !vsReqKind.Allowed)
		{
			Log.Warn("versus: the order " + order + " may not ask for " + item + ": " + (vsReqKind?.Why ?? "no such item"));
			return null;
		}
		// One open card per side: posting a side again keeps its card.
		VsRequest open = requests.FirstOrDefault((VsRequest q) => IsOrder(q) && q.state == "open" && q.order == (order ?? ""));
		if (open != null)
		{
			Log.Warn("versus: the order " + order + " is already on the board as " + open.id);
			return open;
		}
		int lobbyDay = LobbyDay;
		VsRequest vsRequest = new VsRequest
		{
			id = Versus.Rules.run + "-q" + requests.Count.ToString(CultureInfo.InvariantCulture),
			player = -1,
			name = requester ?? "",
			item = item,
			itemName = vsReqKind.Name,
			count = Math.Max(1, count),
			offer = Math.Max(1, reward),
			days = Math.Max(1, days),
			lobbyDay = lobbyDay,
			expires = lobbyDay + Math.Max(1, days),
			faction = faction ?? "",
			order = order ?? "",
			title = title ?? "",
			desc = desc ?? "",
			rep = rep
		};
		requests.Add(vsRequest);
		SaveHost();
		Log.Info("versus: " + faction + " order " + vsRequest.id + " (" + order + "): " + vsRequest.count + " " + item + " for " + vsRequest.offer + " and " + rep + " reputation until lobby day " + vsRequest.expires);
		return vsRequest;
	}

	/// Host: the open requests of an order (a key, or every key starting with prefix + ":") are called off.
	internal static int CallOff(string prefix, string except)
	{
		EnsureRun();
		int num = 0;
		foreach (VsRequest item in requests)
		{
			if (IsOrder(item) && item.state == "open" && item.id != except && (item.order == prefix || item.order.StartsWith(prefix + ":", StringComparison.Ordinal)))
			{
				item.state = "off";
				item.done = true;
				num++;
				Log.Info("versus: " + item.faction + " order " + item.id + " (" + item.count + " " + item.item + ") is called off");
			}
		}
		if (num > 0)
		{
			SaveHost();
		}
		return num;
	}

	/// Host: every faction's open orders.
	internal static List<VsRequest> OpenOrders()
	{
		EnsureRun();
		return requests.Where((VsRequest q) => IsOrder(q) && q.state == "open").ToList();
	}

	/// Host: the orders of a key or prefix, open or not.
	internal static List<VsRequest> OrdersOf(string prefix)
	{
		EnsureRun();
		return requests.Where((VsRequest q) => IsOrder(q) && (q.order == prefix || q.order.StartsWith(prefix + ":", StringComparison.Ordinal))).ToList();
	}

	/// Host: the lists to every copy now.
	internal static void Publish()
	{
		EnsureRun();
		SendList();
	}

	private static void SendList()
	{
		Versus.Broadcast(KList, BuildList());
	}

	private static bool Connected(int player)
	{
		return player == Net.LocalPlayer || Server.ByPlayer.ContainsKey(player);
	}

	/// The requester's player id now (it changes on a rejoin), or -1 while they are away.
	private static int RequesterNow(VsRequest q)
	{
		if (Connected(q.player))
		{
			VsRow vsRow = Versus.Row(q.player);
			if (vsRow == null || q.steam == 0L || vsRow.steam == q.steam)
			{
				return q.player;
			}
		}
		if (q.steam != 0L)
		{
			VsRow vsRow2 = Versus.Board.FirstOrDefault((VsRow r) => r.steam == q.steam && Connected(r.player));
			if (vsRow2 != null)
			{
				q.player = vsRow2.player;
				return q.player;
			}
		}
		return -1;
	}

	/// Host: whether a shop posted a request of its own on the board this run, broker orders and faction orders aside.
	internal static bool HasPosted(int player, ulong steam)
	{
		EnsureRun();
		return requests.Any((VsRequest q) => !IsOrder(q) && !q.broker && (q.player == player || (steam != 0L && q.steam == steam)));
	}

	private static bool Same(VsRequest q, int player)
	{
		if (q.player == player)
		{
			return true;
		}
		VsRow vsRow = Versus.Row(player);
		return q.steam != 0L && vsRow != null && vsRow.steam == q.steam;
	}

	private static void ServerPost(int from, JToken d)
	{
		EnsureRun();
		MsgVsReqPost m = Wire.To<MsgVsReqPost>(d);
		if (m == null)
		{
			return;
		}
		if (m.broker)
		{
			ServerBroker(from, m);
			return;
		}
		VsRow vsRow = Versus.Row(from);
		VsReqKind vsReqKind = KindOf(m.item, m.grade);
		string text = null;
		if (Versus.Ended)
		{
			text = "the run is over";
		}
		else if (vsRow == null || vsRow.state == "starting" || vsRow.state == "loading" || vsRow.state == "over")
		{
			text = "your shop is not up";
		}
		else if (vsReqKind == null)
		{
			text = (KindOf(m.item) != null) ? "no such grade of water" : "no such item";
		}
		else if (!vsReqKind.Allowed)
		{
			text = vsReqKind.Why;
		}
		else if (TradeRefusal(m.item) != null)
		{
			text = TradeRefusal(m.item);
			HostTradeRefused++;
		}
		else if (m.count < 1 || m.count > MaxCount)
		{
			text = "ask for 1 to " + MaxCount;
		}
		else if (m.days < MinDays || m.days > MaxDays)
		{
			text = "a request lasts " + MinDays + " to " + MaxDays + " days";
		}
		else if (m.offer < MinOffer(vsReqKind, m.count) || m.offer > MaxOffer(vsReqKind, m.count))
		{
			text = "the offer must be " + MinOffer(vsReqKind, m.count) + " to " + MaxOffer(vsReqKind, m.count);
		}
		else if (m.tax != Tax(m.offer, m.days))
		{
			text = "the tax is " + Tax(m.offer, m.days);
		}
		else if (requests.Count((VsRequest q) => q.state == "open" && Same(q, from)) >= MaxOpen)
		{
			text = "you have " + MaxOpen + " open requests already";
		}
		if (text != null)
		{
			Log.Info("versus: " + Net.PlayerName(from) + " may not post a request for " + m.item + ": " + text);
			Versus.ToPlayer(from, KPosted, new MsgVsReqPosted
			{
				nonce = m.nonce,
				ok = false,
				why = text
			});
			return;
		}
		int lobbyDay = LobbyDay;
		VsRequest vsRequest = new VsRequest
		{
			id = Versus.Rules.run + "-q" + requests.Count.ToString(CultureInfo.InvariantCulture),
			player = from,
			name = vsRow.name,
			steam = vsRow.steam,
			item = m.item,
			itemName = vsReqKind.Name,
			grade = m.grade,
			count = m.count,
			offer = m.offer,
			tax = m.tax,
			days = m.days,
			lobbyDay = lobbyDay,
			expires = lobbyDay + m.days
		};
		requests.Add(vsRequest);
		HostPosted++;
		SaveHost();
		Log.Info("versus: " + vsRow.name + " posted request " + vsRequest.id + ": " + m.count + " " + m.item + " at " + m.offer + " (tax " + m.tax + ") until lobby day " + vsRequest.expires + "; the host holds the offer");
		Versus.ToPlayer(from, KPosted, new MsgVsReqPosted
		{
			nonce = m.nonce,
			ok = true,
			id = vsRequest.id,
			item = m.item,
			count = m.count,
			offer = m.offer,
			tax = m.tax,
			days = m.days
		});
		SendList();
	}

	/// Host: an order from the broker. Recorded "ordered" off the board; HostTick sends its goods the next lobby day.
	private static void ServerBroker(int from, MsgVsReqPost m)
	{
		VsRow vsRow = Versus.Row(from);
		VsReqKind vsReqKind = KindOf(m.item, m.grade);
		int num = BrokerUsesOf(from);
		string text = null;
		if (Versus.Ended)
		{
			text = "the run is over";
		}
		else if (!Versus.MarketAdditions)
		{
			text = "there's no broker on this street";
		}
		else if (vsRow == null || vsRow.state == "starting" || vsRow.state == "loading" || vsRow.state == "over")
		{
			text = "your shop is not up";
		}
		else if (vsReqKind == null)
		{
			text = (KindOf(m.item) != null) ? "no such grade of water" : "no such item";
		}
		else if (!vsReqKind.Allowed)
		{
			text = vsReqKind.Why;
		}
		else if (TradeRefusal(m.item) != null)
		{
			text = TradeRefusal(m.item);
			HostTradeRefused++;
		}
		else if (m.count < 1 || m.count > MaxCount)
		{
			text = "ask for 1 to " + MaxCount;
		}
		else if (m.tax != 0 || m.days != 0)
		{
			text = "the broker takes no tax";
		}
		else if (m.offer != BrokerPrice(vsReqKind, m.count, num))
		{
			text = "the broker's price is " + BrokerPrice(vsReqKind, m.count, num);
		}
		if (text != null)
		{
			Log.Info("versus: " + Net.PlayerName(from) + " may not order " + m.item + " from the broker: " + text);
			Versus.ToPlayer(from, KPosted, new MsgVsReqPosted
			{
				nonce = m.nonce,
				ok = false,
				why = text
			});
			return;
		}
		int lobbyDay = LobbyDay;
		VsRequest vsRequest = new VsRequest
		{
			id = Versus.Rules.run + "-q" + requests.Count.ToString(CultureInfo.InvariantCulture),
			player = from,
			name = vsRow.name,
			steam = vsRow.steam,
			item = m.item,
			itemName = vsReqKind.Name,
			grade = m.grade,
			count = m.count,
			offer = m.offer,
			lobbyDay = lobbyDay,
			expires = lobbyDay + 1,
			state = "ordered",
			broker = true
		};
		requests.Add(vsRequest);
		HostBrokered++;
		SaveHost();
		Log.Info("versus: " + vsRow.name + " ordered " + m.count + " " + m.item + " from the broker as " + vsRequest.id + " for " + m.offer + " (order " + (num + 1) + " in lobby week " + Week(lobbyDay) + "); sent on lobby day " + vsRequest.expires);
		Versus.ToPlayer(from, KPosted, new MsgVsReqPosted
		{
			nonce = m.nonce,
			ok = true,
			id = vsRequest.id,
			item = m.item,
			count = m.count,
			offer = m.offer
		});
		SendList();
	}

	private static void ServerAsk(int from, JToken d)
	{
		EnsureRun();
		VsRow vsRow = Versus.Row(from);
		foreach (VsRequest item in requests)
		{
			if (vsRow != null && item.steam != 0L && item.steam == vsRow.steam && item.player != from && !Connected(item.player))
			{
				item.player = from;
			}
		}
		Versus.ToPlayer(from, KList, BuildList());
		foreach (VsRequest item2 in requests.Where((VsRequest q) => q.state != "open" && q.state != "ordered" && !q.done).ToList())
		{
			if (RequesterNow(item2) == from)
			{
				Deliver(item2);
			}
		}
	}

	/// The items of a filled request, or the offer of an expired one, to the requester when connected; held otherwise.
	private static void Deliver(VsRequest q)
	{
		int num = RequesterNow(q);
		if (num < 0)
		{
			Log.Info("versus: " + q.name + " is away; request " + q.id + " (" + q.state + ") waits for them");
			return;
		}
		bool flag = q.state == "filled";
		Versus.ToPlayer(num, KDeliver, new MsgVsReqDeliver
		{
			id = q.id,
			what = q.broker ? "broker" : (flag ? "items" : "refund"),
			item = q.item,
			itemName = q.itemName,
			grade = q.grade,
			count = q.count,
			amount = (flag || q.broker) ? 0 : q.offer,
			from = q.filler,
			items = (flag && !q.broker) ? q.items : new List<VsReqItem>()
		});
		if (q.broker)
		{
			HostBrokerSent++;
			Log.Info("versus: the broker's goods of " + q.id + " (" + q.count + " " + q.item + ") go to " + q.name);
		}
		q.done = true;
		SaveHost();
	}

	private static void ServerFill(int from, JToken d)
	{
		EnsureRun();
		MsgVsReqFill m = Wire.To<MsgVsReqFill>(d);
		if (m == null)
		{
			return;
		}
		VsRequest q = requests.FirstOrDefault((VsRequest r) => r.id == m.id);
		List<VsReqItem> list2 = m.items ?? new List<VsReqItem>();
		string text = null;
		if (q == null)
		{
			text = "no such request";
		}
		else if (q.state != "open")
		{
			text = (q.state == "filled") ? "someone filled it first" : ((q.state == "off") ? "another shop filled the other order first" : "it expired");
		}
		else if (Same(q, from))
		{
			text = "that is your own request";
		}
		else if (Versus.Ended)
		{
			text = "the run is over";
		}
		else if (list2.Count != q.count || list2.Any((VsReqItem i) => i == null || i.item == null || i.id != q.item))
		{
			text = "it needs " + q.count + " " + q.item;
		}
		else if (m.offer != q.offer)
		{
			text = "the offer is " + q.offer;
		}
		string text2 = Versus.Row(from)?.name ?? Net.PlayerName(from);
		if (text != null)
		{
			Log.Info("versus: " + text2 + " may not fill request " + m.id + ": " + text + "; their items go back");
			Versus.ToPlayer(from, KFilled, new MsgVsReqFilled
			{
				id = m.id,
				ok = false,
				why = text,
				offer = m.offer,
				itemName = q?.itemName ?? "",
				items = list2,
				faction = q?.faction ?? "",
				cash = m.cash,
				rep = m.rep,
				favor = m.favor
			});
			return;
		}
		q.state = "filled";
		q.filler = text2;
		q.fillerId = from;
		q.items = list2;
		if (IsOrder(q))
		{
			// The faction takes the goods: nothing to deliver.
			q.done = true;
			q.items = new List<VsReqItem>();
			SaveHost();
			Log.Info("versus: " + text2 + " filled " + q.faction + " order " + q.id + " (" + q.count + " " + q.item + "); their game paid " + m.cash + " and the faction's reputation");
			Versus.ToPlayer(from, KFilled, new MsgVsReqFilled
			{
				id = q.id,
				ok = true,
				offer = q.offer,
				itemName = q.itemName,
				faction = q.faction
			});
			VersusOrders.Settle(q, from, text2);
			SendList();
			return;
		}
		HostFilled++;
		SaveHost();
		VersusMood.RequestFilled();
		Log.Info("versus: " + text2 + " filled " + q.name + "'s request " + q.id + " (" + q.count + " " + q.item + ") and is paid " + q.offer + " from the held offer");
		Versus.ToPlayer(from, KFilled, new MsgVsReqFilled
		{
			id = q.id,
			ok = true,
			offer = q.offer,
			itemName = q.itemName
		});
		Deliver(q);
		SendList();
	}

	/// The lobby's day moved on: requests whose time is up expire and their offer goes back.
	private static void HostTick()
	{
		int lobbyDay = LobbyDay;
		if (lobbyDay == lastLobbyDay)
		{
			return;
		}
		lastLobbyDay = lobbyDay;
		List<VsRequest> list4 = requests.Where((VsRequest q) => q.broker && q.state == "ordered" && q.lobbyDay < lobbyDay).ToList();
		foreach (VsRequest item4 in list4)
		{
			item4.state = "filled";
			item4.filler = "broker";
			Log.Info("versus: the broker found " + item4.count + " " + item4.item + " for " + item4.name + "'s order " + item4.id);
		}
		List<VsRequest> list2 = requests.Where((VsRequest q) => q.state == "open" && q.expires <= lobbyDay).ToList();
		List<VsRequest> list3 = list2.Where(IsOrder).ToList();
		list2 = list2.Where((VsRequest q) => !IsOrder(q)).ToList();
		foreach (VsRequest item in list2)
		{
			item.state = "expired";
			HostExpired++;
			Log.Info("versus: " + item.name + "'s request " + item.id + " (" + item.count + " " + item.item + ") expired unfilled; the offer of " + item.offer + " goes back, the tax of " + item.tax + " does not");
		}
		foreach (VsRequest item3 in list3)
		{
			item3.state = "expired";
			item3.done = true;
			Log.Info("versus: " + item3.faction + " order " + item3.id + " (" + item3.count + " " + item3.item + ") expired unfilled");
		}
		SaveHost();
		foreach (VsRequest item2 in list2.Concat(list4))
		{
			Deliver(item2);
		}
		if (list3.Count > 0)
		{
			VersusOrders.Lapsed(list3);
		}
		SendList();
	}

	// ---- This copy: the board

	private static void ClientList(JToken d)
	{
		EnsureRun();
		MsgVsReqList msgVsReqList = Wire.To<MsgVsReqList>(d);
		if (msgVsReqList == null)
		{
			return;
		}
		if (HoldBoard)
		{
			held = msgVsReqList;
			Log.Info("versus: the requests' list is held (bots)");
			return;
		}
		ApplyList(msgVsReqList);
	}

	/// Bots: lets a held list through.
	internal static void ReleaseBoard()
	{
		HoldBoard = false;
		MsgVsReqList msgVsReqList = held;
		held = null;
		if (msgVsReqList != null)
		{
			ApplyList(msgVsReqList);
		}
	}

	private static void ApplyList(MsgVsReqList msgVsReqList)
	{
		list = msgVsReqList.open ?? new List<MsgVsReqEntry>();
		orders = msgVsReqList.orders ?? new List<MsgVsReqEntry>();
		brokerWeek = msgVsReqList.brokerWeek;
		brokerUses = (msgVsReqList.broker ?? new List<MsgVsReqUses>()).FirstOrDefault((MsgVsReqUses u) => u.player == Net.LocalPlayer)?.uses ?? 0;
		heldTrades = new HashSet<string>(msgVsReqList.held ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
		foreach (string item in filling.ToList())
		{
			if (!list.Any((MsgVsReqEntry e) => e.id == item) && !orders.Any((MsgVsReqEntry e) => e.id == item))
			{
				filling.Remove(item);
			}
		}
		List<MsgVsReqEntry> list3 = orders.Where((MsgVsReqEntry e) => known.Add(e.id)).ToList();
		if (list3.Count > 0 && Versus.ShopUp && Unlocked())
		{
			VersusOrders.NewOnBoard(list3);
		}
		List<MsgVsReqEntry> list2 = list.Where((MsgVsReqEntry e) => e.player != Net.LocalPlayer && known.Add(e.id)).ToList();
		if (list2.Count > 0 && Versus.ShopUp && Unlocked())
		{
			MsgVsReqEntry msgVsReqEntry = list2[0];
			ProbablyTogether.UI.Notices.Show(Lang.Trf("{0} wants {1} {2} for {3}. It is on your PC's request board.", Who(msgVsReqEntry.name), msgVsReqEntry.count.ToString(CultureInfo.InvariantCulture), msgVsReqEntry.itemName, msgVsReqEntry.offer.ToString(CultureInfo.InvariantCulture)), "versus");
		}
		Log.Info("versus: " + list.Count + " open request(s) in the run: " + string.Join(", ", list.Select((MsgVsReqEntry e) => e.name + " " + e.count + " " + e.item + " at " + e.offer + " (" + e.left + " day(s))")) + ((orders.Count > 0) ? ("; " + orders.Count + " faction order(s): " + string.Join(", ", orders.Select((MsgVsReqEntry e) => e.faction + " " + e.count + " " + e.item + " for " + e.offer + " (" + e.left + " day(s))"))) : ""));
		Sync();
		ProbablyTogether.UI.VersusRequestWindow.Refresh();
	}

	internal static bool IsRival(StoreRequest r)
	{
		return r?.id != null && r.id.StartsWith(IdPrefix, StringComparison.Ordinal);
	}

	private static string Who(string name)
	{
		return (name ?? "").Replace("<", "").Replace(">", "").Trim();
	}

	private static StoreRequest ToStoreRequest(MsgVsReqEntry e)
	{
		StoreRequest storeRequest = NewStoreRequest(e);
		VsReqKind vsReqKind = KindOf(e.item, e.grade);
		if (vsReqKind != null && vsReqKind.Water)
		{
			// The card names what fills it: full bottles of clean water.
			storeRequest.useCustomItemName = true;
			storeRequest.requestedItem = vsReqKind.Name;
		}
		return storeRequest;
	}

	private static StoreRequest NewStoreRequest(MsgVsReqEntry e)
	{
		if (!string.IsNullOrEmpty(e.faction))
		{
			return new StoreRequest
			{
				id = IdPrefix + e.id,
				title = string.IsNullOrEmpty(e.title) ? (KindOf(e.item)?.Name ?? e.item) : Lang.Tr(e.title),
				description = Lang.Tr(e.desc ?? ""),
				factionId = e.faction,
				requesterName = Lang.Tr(Who(e.name)),
				requiredItem = e.item,
				requiredItemCount = Math.Max(1, e.count),
				creditReward = e.offer,
				reputationReward = e.rep,
				duration = Math.Max(1, e.left),
				isUnique = false
			};
		}
		return new StoreRequest
		{
			id = IdPrefix + e.id,
			title = KindOf(e.item, e.grade)?.Name ?? (string.IsNullOrEmpty(e.itemName) ? e.item : e.itemName),
			description = Lang.Trf("A rival shop wants this. The host holds {0}'s offer and pays it to the first shop that delivers.", Who(e.name)),
			factionId = "",
			requesterName = Who(e.name),
			requiredItem = e.item,
			requiredItemCount = Math.Max(1, e.count),
			creditReward = e.offer,
			reputationReward = 0,
			duration = Math.Max(1, e.left),
			isUnique = false
		};
	}

	/// Puts the rivals' open requests on this copy's board as the game's own requests; the game's own stay as they are.
	internal static void Sync()
	{
		PlayerStore store = Game.Store;
		if (store?.storeRequests == null || !Game.ShopLoaded)
		{
			syncDirty = true;
			return;
		}
		syncDirty = false;
		HashSet<string> hashSet = new HashSet<string>(store.storeRequests.Where(IsRival).Select((StoreRequest r) => r.id), StringComparer.Ordinal);
		store.storeRequests.RemoveAll(IsRival);
		bool flag = false;
		if (Net.Versus && Unlocked())
		{
			foreach (MsgVsReqEntry item in list)
			{
				if (item.player != Net.LocalPlayer && !filling.Contains(item.id))
				{
					store.storeRequests.Add(ToStoreRequest(item));
					flag |= !hashSet.Contains(IdPrefix + item.id);
				}
			}
			// One card per side of a pair, whatever an older host sends.
			HashSet<string> sides = new HashSet<string>(StringComparer.Ordinal);
			foreach (MsgVsReqEntry order in orders)
			{
				if (!filling.Contains(order.id) && sides.Add(string.IsNullOrEmpty(order.order) ? order.id : order.order))
				{
					store.storeRequests.Add(ToStoreRequest(order));
					flag |= !hashSet.Contains(IdPrefix + order.id);
				}
			}
		}
		try
		{
			PCUIManager instance = PCUIManager.Instance;
			if ((Object)(object)instance == (Object)null)
			{
				return;
			}
			if ((Object)(object)instance.storePC != (Object)null)
			{
				if (flag)
				{
					instance.storePC.SetState(2);
				}
				else
				{
					instance.storePC.RefreshState();
				}
			}
			if ((Object)(object)instance.panel != (Object)null && instance.panel.activeSelf)
			{
				instance.OnChange();
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: refreshing the PC board threw: " + ex.Message);
		}
	}

	/// The rivals' requests on this copy's board now.
	internal static List<StoreRequest> OnBoard()
	{
		return (Game.Store?.storeRequests ?? new List<StoreRequest>()).Where(IsRival).ToList();
	}

	// ---- This copy: filling a rival's request through the game's own FillRequest

	/// Before the game takes the items: the ones it will take, encoded for the requester. False stops the fill.
	internal static bool BeforeFill(StoreRequest r, out List<VsReqItem> picked)
	{
		picked = null;
		EnsureRun();
		string text = null;
		string id = r.id.Substring(IdPrefix.Length);
		if (!Unlocked())
		{
			text = Lang.Tr("Needs Joe Wild's Marketplace Requests.");
		}
		else if (Versus.Ended)
		{
			text = Lang.Tr("The run is over.");
		}
		else if ((!list.Any((MsgVsReqEntry e) => e.id == id) && !orders.Any((MsgVsReqEntry e) => e.id == id)) || filling.Contains(id))
		{
			text = Lang.Tr("That request is no longer open.");
		}
		else if (!r.CanFillRequest())
		{
			text = Need(r);
		}
		List<VsReqItem> list2 = new List<VsReqItem>();
		if (text == null)
		{
			// The same items, in the same order, as StoreRequest.FillRequest takes them.
			List<GameItem> allOwnedItems = EmporiumEntry.Instance.GetAllOwnedItems();
			for (int num = allOwnedItems.Count - 1; num >= 0; num--)
			{
				if (list2.Count >= r.requiredItemCount)
				{
					break;
				}
				GameItem gameItem = allOwnedItems[num];
				if (!r.CanThisItemFillRequest(gameItem))
				{
					continue;
				}
				Subtree subtree = Items.Encode(gameItem);
				if (subtree == null)
				{
					text = Lang.Trf("{0} could not be packed for the trip.", gameItem.GetDisplayName());
					break;
				}
				list2.Add(new VsReqItem
				{
					item = subtree,
					id = gameItem.identifier,
					name = gameItem.GetDisplayName(),
					value = (int)Math.Max(0L, Math.Min(int.MaxValue, gameItem.GetCurrentValue(useRetailMarkup: false, withChild: true, includeEvents: true, forceMarkup: false, 0L))),
					heat = StolenHelper.IsStolenItem(gameItem) ? StolenHelper.GetFoundChance(gameItem) : (-1)
				});
			}
			if (text == null && list2.Count < r.requiredItemCount)
			{
				text = Need(r);
			}
		}
		if (text != null)
		{
			LastAnswer = text;
			Log.Info("versus: filling request " + id + " stopped: " + text);
			ProbablyTogether.UI.Notices.Show(text, "versus");
			return false;
		}
		picked = list2;
		PlayerStore store = Game.Store;
		fillCash = store?.playerCash ?? 0;
		fillFavor = store?.wildFavor ?? 0;
		fillRep = (!string.IsNullOrEmpty(r.factionId) && store != null) ? (StoreReputation.GetStoreReputation(r.factionId)?.GetReputationExact() ?? 0.0) : 0.0;
		return true;
	}

	/// What a request still needs, in the words of the card.
	private static string Need(StoreRequest r)
	{
		string text = r.requiredItemCount.ToString(CultureInfo.InvariantCulture);
		VsReqKind vsReqKind = KindOf(r.requiredItem);
		if (vsReqKind != null && vsReqKind.Water && GradeOf(r) == EmptyGrade)
		{
			return Lang.Trf("You need {0} of them, empty.", text);
		}
		return (vsReqKind != null && vsReqKind.Water) ? Lang.Trf("You need {0} of them, full of {1} or better and labelled as what they hold.", text, GradeName(GradeOf(r))) : Lang.Trf("You need {0} of them.", text);
	}

	/// After the game took the items and paid the reward: the host is told, and holds the items for the requester.
	internal static void AfterFill(StoreRequest r, List<VsReqItem> picked)
	{
		PlayerStore store = Game.Store;
		if (store?.storeRequests != null && store.storeRequests.Contains(r))
		{
			return;
		}
		string text = r.id.Substring(IdPrefix.Length);
		filling.Add(text);
		LastAnswer = "sent";
		Log.Info("versus: we filled request " + text + " for " + r.requesterName + " with " + picked.Count + " " + r.requiredItem + " (" + string.Join(", ", picked.Select((VsReqItem i) => i.name + ((i.heat >= 0) ? (" hot " + i.heat) : ""))) + "); paid " + r.creditReward + "; cash now " + store?.playerCash);
		MsgVsReqFill msgVsReqFill = new MsgVsReqFill
		{
			id = text,
			offer = r.creditReward,
			items = picked
		};
		if (!string.IsNullOrEmpty(r.factionId) && store != null)
		{
			msgVsReqFill.cash = store.playerCash - fillCash;
			msgVsReqFill.favor = store.wildFavor - fillFavor;
			msgVsReqFill.rep = (StoreReputation.GetStoreReputation(r.factionId)?.GetReputationExact() ?? 0.0) - fillRep;
			Log.Info("versus: the " + r.factionId + " order paid us " + msgVsReqFill.cash + ", reputation " + msgVsReqFill.rep.ToString("0.##", CultureInfo.InvariantCulture) + ", favour " + msgVsReqFill.favor);
		}
		Versus.ToHost(KFill, msgVsReqFill);
	}

	private static void ClientFilled(JToken d)
	{
		MsgVsReqFilled m = Wire.To<MsgVsReqFilled>(d);
		if (m == null)
		{
			return;
		}
		filling.Remove(m.id);
		if (!string.IsNullOrEmpty(m.faction))
		{
			OrderFilled(m);
			return;
		}
		if (m.ok)
		{
			Filled++;
			FilledCash += m.offer;
			LastAnswer = "ok";
			Log.Info("versus: the host confirmed our fill of request " + m.id + " (" + m.offer + ")");
			ProbablyTogether.UI.Notices.Show(Lang.Trf("Delivered: {0} for {1}. The host passes it on.", string.IsNullOrEmpty(m.itemName) ? Lang.Tr("the request") : m.itemName, m.offer.ToString(CultureInfo.InvariantCulture)), "versus");
			return;
		}
		Refused++;
		LastAnswer = m.why;
		if (!seen.Add("back:" + m.id))
		{
			return;
		}
		PlayerStore store = Game.Store;
		if (store != null)
		{
			store.playerCash -= m.offer;
			foreach (VsReqItem item in m.items ?? new List<VsReqItem>())
			{
				PutOnCounter(store, item);
			}
		}
		Log.Info("versus: the host refused our fill of request " + m.id + " (" + m.why + "); " + m.offer + " taken back, " + (m.items?.Count ?? 0) + " item(s) back on our counter");
		ProbablyTogether.UI.Notices.Show(Lang.Trf("That request could not be filled: {0}. Your goods are back on your counter.", m.why), "versus");
		Sync();
	}

	/// The host's answer to this copy's fill of a faction order: kept, or the game's reward taken back and the goods returned.
	private static void OrderFilled(MsgVsReqFilled m)
	{
		if (m.ok)
		{
			LastAnswer = "ok";
			VersusOrders.FillConfirmed(m);
			return;
		}
		LastAnswer = m.why;
		if (!seen.Add("back:" + m.id))
		{
			return;
		}
		PlayerStore store = Game.Store;
		if (store != null)
		{
			store.playerCash -= m.cash;
			store.wildFavor -= m.favor;
			StoreReputation storeReputation = StoreReputation.GetStoreReputation(m.faction);
			if (storeReputation != null && m.rep != 0.0)
			{
				storeReputation.SetReputation(storeReputation.GetReputationExact() - m.rep);
			}
			foreach (VsReqItem item in m.items ?? new List<VsReqItem>())
			{
				PutOnCounter(store, item);
			}
		}
		Log.Info("versus: the host refused our fill of " + m.faction + " order " + m.id + " (" + m.why + "); " + m.cash + " cash, " + m.rep.ToString("0.##", CultureInfo.InvariantCulture) + " reputation and " + m.favor + " favour taken back, " + (m.items?.Count ?? 0) + " item(s) back on our counter");
		ProbablyTogether.UI.Notices.Show(Lang.Trf("That order could not be filled: {0}. Your goods are back on your counter and the reward is taken back.", m.why), "versus");
		VersusOrders.FillRefused(m);
		Sync();
	}

	// ---- This copy: what its own requests bring

	private static string MineFile => (Versus.RunFolder != null) ? (Versus.RunFolder + "/request-deliveries.json") : null;

	private static void SaveMine()
	{
		try
		{
			if (MineFile != null)
			{
				File.WriteAllText(MineFile, new JObject
				{
					["waiting"] = JArray.FromObject(waiting, Wire.Serializer),
					["placed"] = JArray.FromObject(placed, Wire.Serializer),
					["seen"] = new JArray(seen)
				}.ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the requests' deliveries could not be kept: " + ex.Message);
		}
	}

	private static void LoadMine()
	{
		waiting.Clear();
		seen.Clear();
		placed.Clear();
		committing.Clear();
		mineFor = MineFile;
		try
		{
			if (MineFile != null && File.Exists(MineFile))
			{
				JObject jObject = JObject.Parse(File.ReadAllText(MineFile));
				waiting.AddRange((jObject["waiting"] as JArray)?.ToObject<List<MsgVsReqDeliver>>(Wire.Serializer) ?? new List<MsgVsReqDeliver>());
				placed.AddRange((jObject["placed"] as JArray)?.ToObject<List<MsgVsReqDeliver>>(Wire.Serializer) ?? new List<MsgVsReqDeliver>());
				foreach (JToken item in (jObject["seen"] as JArray) ?? new JArray())
				{
					seen.Add((string)item);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the requests' deliveries could not be read: " + ex.Message);
		}
	}

	/// Reads the file first if this copy has not yet, so a delivery before the shop is up does not write over it.
	private static void EnsureMine()
	{
		if (MineFile != null && mineFor != MineFile)
		{
			LoadMine();
		}
	}

	/// After a game load: what was placed since the last save is not in the save loaded, so it waits again.
	private static void CheckLoad()
	{
		if (mineLoads == VersusUnsaved.Loads)
		{
			return;
		}
		mineLoads = VersusUnsaved.Loads;
		if (placed.Count == 0)
		{
			return;
		}
		Log.Info("versus: the game loaded a save from before " + placed.Count + " of our deliveries were saved (" + string.Join(", ", placed.Select((MsgVsReqDeliver d) => d.what + " " + d.id)) + "); they wait for our next opening again");
		waiting.InsertRange(0, placed);
		placed.Clear();
		SaveMine();
	}

	/// The game is about to write its save, holding everything placed so far.
	internal static void SaveStarting()
	{
		EnsureMine();
		CheckLoad();
		if (placed.Count == 0)
		{
			return;
		}
		committing.AddRange(placed);
		placed.Clear();
		SaveMine();
		Log.Info("versus: the game's save holds " + committing.Count + " of our deliveries (" + string.Join(", ", committing.Select((MsgVsReqDeliver d) => d.what + " " + d.id)) + "); they are delivered");
	}

	internal static void SaveFailed()
	{
		if (committing.Count == 0)
		{
			return;
		}
		Log.Warn("versus: the game's save failed; " + committing.Count + " of our deliveries stay unsaved");
		placed.AddRange(committing);
		committing.Clear();
		SaveMine();
	}

	internal static void SaveDone()
	{
		committing.Clear();
	}

	/// Bots: the game's load of the shop, as PlayerStore.LoadGame tells it.
	internal static void ReloadForBots()
	{
		VersusUnsaved.GameLoaded();
		CheckLoad();
	}

	private static void ClientDeliver(JToken d)
	{
		EnsureRun();
		EnsureMine();
		MsgVsReqDeliver m = Wire.To<MsgVsReqDeliver>(d);
		if (m == null || !seen.Add(m.what + ":" + m.id))
		{
			return;
		}
		waiting.Add(m);
		SaveMine();
		PlayerStore store = Game.Store;
		if (m.what == "items")
		{
			bool flag = store != null && (int)store.storeState == 1;
			Log.Info("versus: " + m.from + " filled our request " + m.id + " (" + m.items.Count + " " + m.itemName + ")" + (flag ? "; to our counter now" : "; to our counter at the next opening"));
			ProbablyTogether.UI.Notices.Show(flag ? Lang.Trf("{0} filled your request for {1}. It is on your counter.", Who(m.from), m.itemName) : Lang.Trf("{0} filled your request for {1}. It will be on your counter when you open.", Who(m.from), m.itemName), "versus");
		}
		else if (m.what == "broker")
		{
			bool flag2 = store != null && (int)store.storeState == 1;
			Log.Info("versus: the broker's goods of our order " + m.id + " are in (" + m.count + " " + m.item + ")" + (flag2 ? "; to our counter now" : "; to our counter at the next opening"));
			ProbablyTogether.UI.Notices.Show(flag2 ? Lang.Trf("The broker came through: {0} {1} on your counter.", m.count.ToString(CultureInfo.InvariantCulture), m.itemName) : Lang.Trf("The broker came through: {0} {1} on your counter when you open.", m.count.ToString(CultureInfo.InvariantCulture), m.itemName), "versus");
		}
		else
		{
			Log.Info("versus: our request " + m.id + " expired; the offer of " + m.amount + " comes back");
			ProbablyTogether.UI.Notices.Show(Lang.Trf("Nobody filled your request for {0}. Your offer of {1} is back; the tax is not.", m.itemName, m.amount.ToString(CultureInfo.InvariantCulture)), "versus");
		}
		Apply(openNow: store != null && (int)store.storeState == 1);
		ProbablyTogether.UI.VersusRequestWindow.Refresh();
	}

	/// Refunds as soon as the shop is up; items when it is open.
	private static void Apply(bool openNow)
	{
		PlayerStore store = Game.Store;
		if (store == null || !Game.ShopLoaded)
		{
			return;
		}
		EnsureMine();
		CheckLoad();
		if (waiting.Count == 0)
		{
			return;
		}
		bool flag = false;
		foreach (MsgVsReqDeliver item in waiting.ToList())
		{
			if (item.what == "refund")
			{
				store.playerCash += item.amount;
				Expired++;
				Refunded += item.amount;
				Log.Info("versus: the offer of " + item.amount + " for our expired request " + item.id + " is back; cash now " + store.playerCash);
			}
			else
			{
				if (!openNow)
				{
					continue;
				}
				if (item.what == "broker")
				{
					BrokerGoods(store, item);
				}
				else
				{
					foreach (VsReqItem item2 in item.items)
					{
						PutOnCounter(store, item2);
						Delivered++;
					}
				}
			}
			waiting.Remove(item);
			placed.Add(item);
			flag = true;
		}
		if (flag)
		{
			SaveMine();
		}
	}

	/// An item from a request on this copy's counter, owned; a stolen one keeps its heat.
	private static void PutOnCounter(PlayerStore ps, VsReqItem it)
	{
		try
		{
			GameItem gameItem = Items.Decode(it.item);
			if (gameItem == null)
			{
				ps.playerCash += it.value;
				Log.Warn("versus: " + it.name + " did not unpack; its value " + it.value + " instead");
				return;
			}
			Outings.Renumber(gameItem);
			bool flag = it.heat >= 0;
			if (!ps.TryAddDirectSellingItemToTable(gameItem, isOwend: true, isStolen: flag, ignorePerk: true, forcedHeat: flag ? it.heat : 0))
			{
				ps.playerCash += it.value;
				Log.Warn("versus: " + it.name + " did not fit on our counter; its value " + it.value + " instead");
				return;
			}
			if (flag)
			{
				StolenHelper.SetHeat(gameItem, it.heat);
			}
			Log.Info("versus: " + it.name + " is on our counter" + (flag ? (" (hot " + it.heat + ")") : ""));
		}
		catch (Exception ex)
		{
			ps.playerCash += it.value;
			Log.Error("versus: putting " + it.name + " on our counter threw (its value " + it.value + " instead): " + ex);
		}
	}

	/// A broker's order on this copy's counter: fresh items of the kind, owned, not stolen; a water kind full of the
	/// grade's water KindOf prices it with. One that does not fit pays its value instead.
	private static void BrokerGoods(PlayerStore ps, MsgVsReqDeliver m)
	{
		int grade = ValidGrade(m.grade) ? m.grade : 0;
		VsReqKind vsReqKind = KindOf(m.item, grade) ?? KindOf(m.item);
		int num = vsReqKind?.Value ?? 0;
		for (int i = 0; i < m.count; i++)
		{
			GameItem gameItem = null;
			try
			{
				gameItem = BrokerItem(m.item, grade);
				if (gameItem == null)
				{
					ps.playerCash += num;
					Log.Warn("versus: the game made no " + m.item + " for the broker's order " + m.id + "; its value " + num + " instead");
					continue;
				}
				if (!ps.TryAddDirectSellingItemToTable(gameItem, isOwend: true, isStolen: false, ignorePerk: true, forcedHeat: 0))
				{
					ps.playerCash += num;
					Log.Warn("versus: the broker's " + m.item + " did not fit on our counter; its value " + num + " instead");
					continue;
				}
				BrokerDelivered++;
				Log.Info("versus: the broker's " + gameItem.GetDisplayName() + " is on our counter");
			}
			catch (Exception ex)
			{
				ps.playerCash += num;
				Log.Error("versus: putting the broker's " + m.item + " on our counter threw (its value " + num + " instead): " + ex);
				if (gameItem != null)
				{
					try
					{
						GraphUtils.DestroyIfUnplaced(gameItem, "broker's item not placed");
					}
					catch
					{
					}
				}
			}
		}
	}

	/// A fresh item of a broker's order: a water kind filled at the grade, empty for EmptyGrade.
	internal static GameItem BrokerItem(string id, int grade)
	{
		GameItem gameItem = DirectoryMaster.Item(id);
		if (gameItem != null && IsWaterKind(gameItem))
		{
			FillAtGrade(gameItem, grade);
		}
		return gameItem;
	}

	/// Asks the host for the open requests and whatever it holds for this copy.
	internal static void Ask()
	{
		if (Net.Versus && Versus.Rules != null)
		{
			EnsureRun();
			Versus.ToHost(KAsk, new MsgVsReqAsk());
		}
	}

	internal static void Opened()
	{
		Apply(openNow: true);
	}

	// ---- The board's card to post a request

	internal const string PostCardId = "bellun_probably_together_post_request";

	/// The game's own request card, first on the board, whose button opens the posting window.
	internal static void AddPostCard(PCUIManager pc)
	{
		if ((Object)(object)postCard != (Object)null)
		{
			Object.Destroy(postCard);
			postCard = null;
		}
		if ((Object)(object)pc == (Object)null || (Object)(object)pc.prefab == (Object)null || (Object)(object)pc.gridLayout == (Object)null || !Unlocked() || Versus.Rules == null)
		{
			return;
		}
		GameObject gameObject = Object.Instantiate(pc.prefab, pc.gridLayout.transform);
		gameObject.name = PostCardId;
		gameObject.transform.SetAsFirstSibling();
		postCard = gameObject;
		StoreRequestElement component = gameObject.GetComponent<StoreRequestElement>();
		if ((Object)(object)component == (Object)null)
		{
			return;
		}
		component.Init(new StoreRequest
		{
			id = PostCardId,
			title = Lang.Tr("Ask your rivals"),
			description = Lang.Tr("Post a request for an item to every rival shop's board. You pay a tax now; the host holds your offer and pays it to whoever delivers first, or gives it back if nobody does."),
			factionId = "",
			requesterName = Lang.Tr("you"),
			useCustomItemName = true,
			requestedItem = "",
			requiredItem = "",
			requiredItemCount = 0,
			duration = MaxDays
		});
		Text(component.title, Lang.Tr("Ask your rivals"));
		Text(component.faction, Lang.Tr("Rival shops"));
		Text(component.requester, Lang.Trf("Your open requests: {0} of {1}", MyOpen.ToString(CultureInfo.InvariantCulture), MaxOpen.ToString(CultureInfo.InvariantCulture)));
		Text(component.requestedItem, Lang.Tr("Any item that is not a machine, container or document"));
		Text(component.duration, Lang.Trf("{0} to {1} days", MinDays.ToString(CultureInfo.InvariantCulture), MaxDays.ToString(CultureInfo.InvariantCulture)));
		Text(component.reward, Lang.Trf("Tax: {0}% of the offer per day, at least {1}", TaxPercentPerDay.ToString(CultureInfo.InvariantCulture), MinTax.ToString(CultureInfo.InvariantCulture)));
		if ((Object)(object)component.image != (Object)null)
		{
			component.image.color = RivalColor;
		}
		Button acceptButton = component.acceptButton;
		if ((Object)(object)acceptButton != (Object)null)
		{
			acceptButton.onClick = new Button.ButtonClickedEvent();
			acceptButton.onClick.AddListener(OpenWindow);
			acceptButton.interactable = !Versus.Ended;
			TextMeshProUGUI componentInChildren = acceptButton.GetComponentInChildren<TextMeshProUGUI>(includeInactive: true);
			if ((Object)(object)componentInChildren != (Object)null)
			{
				foreach (LocalizeStringEvent componentsInChild in acceptButton.GetComponentsInChildren<LocalizeStringEvent>(includeInactive: true))
				{
					componentsInChild.enabled = false;
				}
				componentInChildren.text = Lang.Tr("Post");
			}
		}
		component.storeRequest = null;
	}

	internal static bool PostCardShown => (Object)(object)postCard != (Object)null;

	/// The post card's button.
	internal static void PressPostCard()
	{
		Button button = ((Object)(object)postCard != (Object)null) ? postCard.GetComponent<StoreRequestElement>()?.acceptButton : null;
		if ((Object)(object)button != (Object)null && button.interactable)
		{
			button.onClick.Invoke();
		}
	}

	private static void OpenWindow()
	{
		try
		{
			PCUIManager instance = PCUIManager.Instance;
			if ((Object)(object)instance != (Object)null && (Object)(object)instance.panel != (Object)null && instance.panel.activeSelf)
			{
				instance.HideUI();
			}
		}
		catch
		{
		}
		ProbablyTogether.UI.VersusRequestWindow.Open();
	}

	private static readonly Color RivalColor = new Color(0.77f, 0.64f, 0.35f, 1f);

	private static void Text(TextMeshProUGUI t, string value)
	{
		if ((Object)(object)t != (Object)null)
		{
			t.text = value;
		}
	}

	/// A rival's request on the game's card: who asks, in the rivals' colour, no faction.
	internal static void DressCard(StoreRequestElement el, StoreRequest r)
	{
		Text(el.faction, Lang.Tr("Rival shop"));
		if ((Object)(object)el.image != (Object)null)
		{
			el.image.color = RivalColor;
		}
	}

	/// The opposing side's entry of a faction order on this copy's board, or null.
	internal static MsgVsReqEntry Opposing(string id)
	{
		MsgVsReqEntry e = orders.FirstOrDefault((MsgVsReqEntry o) => o.id == id);
		int num = (e?.order ?? "").LastIndexOf(':');
		if (num <= 0)
		{
			return null;
		}
		string pair = e.order.Substring(0, num + 1);
		return orders.FirstOrDefault((MsgVsReqEntry o) => o.order != e.order && o.order.StartsWith(pair, StringComparison.Ordinal));
	}

	/// A faction order of a pair on the game's card: marked contested.
	internal static void DressOrderCard(StoreRequestElement el, StoreRequest r)
	{
		if ((Object)(object)el.faction != (Object)null && !el.faction.text.StartsWith(Lang.Tr("Contested"), StringComparison.Ordinal))
		{
			el.faction.text = Lang.Trf("Contested: {0}", el.faction.text);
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
			if (flag && !wasUp)
			{
				LoadMine();
				syncDirty = true;
				Ask();
			}
			wasUp = flag;
			if (flag)
			{
				EnsureMine();
				CheckLoad();
				if (syncDirty)
				{
					Sync();
				}
				if (waiting.Count > 0)
				{
					Apply((int)Game.Store.storeState == 1);
				}
			}
		}
		catch (Exception ex)
		{
			if (Log.Allow("versus|requests", 10000L, out var skipped))
			{
				Log.Error("versus: the requests' tick threw" + Log.More(skipped) + ": " + ex);
			}
		}
	}

	internal static string Describe()
	{
		return "requests: posted " + Posted + ", filled " + Filled + " (" + FilledCash + "), expired " + Expired + " (refunded " + Refunded + "), delivered " + Delivered + ", tax paid " + TaxPaid + ", refused " + Refused + ", waiting " + Waiting + ", placed unsaved " + Placed + ", last '" + LastAnswer + "'; host: posted " + HostPosted + ", filled " + HostFilled + ", expired " + HostExpired + "; open [" + string.Join(", ", list.Select((MsgVsReqEntry e) => e.id + " " + e.name + " " + e.count + " " + e.item + " at " + e.offer + " (" + e.left + "d)")) + "]; orders [" + string.Join(", ", orders.Select((MsgVsReqEntry e) => e.id + " " + e.faction + " " + e.count + " " + e.item + " for " + e.offer + " (" + e.left + "d)")) + "]" + (HoldBoard ? " (board held)" : "") + "; on our board " + OnBoard().Count + "; broker: ordered " + BrokerOrdered + " (" + BrokerPaid + "), delivered " + BrokerDelivered + ", uses this week " + BrokerUses + "; host: brokered " + HostBrokered + ", sent " + HostBrokerSent + "; search " + CatalogCount + (CatalogDone ? "" : " (listing)") + "; host refused " + HostTradeRefused + " for the trade";
	}
}

[HarmonyPatch(typeof(StoreRequest), "FillRequest")]
internal static class VersusRequestFillPatch
{
	private static bool Prefix(StoreRequest __instance, out List<VsReqItem> __state)
	{
		__state = null;
		if (!Net.Versus || !VersusRequests.IsRival(__instance))
		{
			return true;
		}
		try
		{
			return VersusRequests.BeforeFill(__instance, out __state);
		}
		catch (Exception ex)
		{
			Log.Error("versus: getting a rival's request ready to fill threw: " + ex);
			__state = null;
			return false;
		}
	}

	private static void Postfix(StoreRequest __instance, List<VsReqItem> __state)
	{
		if (__state == null)
		{
			return;
		}
		try
		{
			VersusRequests.AfterFill(__instance, __state);
		}
		catch (Exception ex)
		{
			Log.Error("versus: sending a filled request to the host threw: " + ex);
		}
	}
}

/// The game matches a request's items by kind only: a rival's request or a faction order for water takes only bottles
/// full of clean, rightly labelled water. CanFillRequest, FillRequest and BeforeFill all ask this.
[HarmonyPatch(typeof(StoreRequest), "CanThisItemFillRequest")]
internal static class VersusRequestItemPatch
{
	private static void Postfix(StoreRequest __instance, GameItem item, ref bool __result)
	{
		if (!__result || !Net.Versus || !VersusRequests.IsRival(__instance))
		{
			return;
		}
		try
		{
			__result = VersusRequests.CanFill(__instance, item);
		}
		catch (Exception ex)
		{
			__result = false;
			if (Log.Allow("versus|request-item", 10000L, out var skipped))
			{
				Log.Warn("versus: judging " + item?.identifier + " for request " + __instance.id + " threw" + Log.More(skipped) + ": " + ex.Message);
			}
		}
	}
}

/// The morning's countdown has run: the rivals' requests go back on with the host's days left.
[HarmonyPatch(typeof(StoreStation), "HandleStoreRequests")]
internal static class VersusRequestDayPatch
{
	private static void Postfix()
	{
		if (Net.Versus)
		{
			VersusRequests.Sync();
		}
	}
}

[HarmonyPatch(typeof(PCUIManager), "OnChange")]
internal static class VersusRequestBoardPatch
{
	private static void Postfix(PCUIManager __instance)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusRequests.AddPostCard(__instance);
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the board's card to post a request threw: " + ex.Message);
		}
	}
}

[HarmonyPatch(typeof(StoreRequestElement), "Init")]
internal static class VersusRequestCardPatch
{
	private static void Postfix(StoreRequestElement __instance, StoreRequest request)
	{
		if (Net.Versus && VersusRequests.IsRival(request))
		{
			if (string.IsNullOrEmpty(request.factionId))
			{
				VersusRequests.DressCard(__instance, request);
			}
			else
			{
				VersusRequests.DressOrderCard(__instance, request);
			}
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "BeginDay")]
internal static class VersusRequestMorningPatch
{
	private static void Postfix()
	{
		if (Net.Versus)
		{
			VersusRequests.Ask();
		}
	}
}

[HarmonyPatch(typeof(StoreShutterButton), "OnShutterDoorOpenMorning")]
internal static class VersusRequestOpeningPatch
{
	private static void Postfix()
	{
		if (Net.Versus)
		{
			VersusRequests.Opened();
		}
	}
}
