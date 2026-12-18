using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

public sealed class VsMarketNeg
{
	/// The game's item type tag (FOOD, WEAPON, HOUSEHOLD_GOOD, ...).
	public string type = "";

	/// Percent on the price: above 0 dearer (a shortage), below 0 cheaper (a surplus).
	public int value;
}

/// One market event of the shared city, by lobby day.
public sealed class MsgVsMarket
{
	/// Given by the host.
	public string uid = "";

	/// Given by the copy whose own game made the event; that copy already has it.
	public string tok = "";

	public string id = "";

	/// The lobby day it starts.
	public int start;

	public int duration;

	/// Known on every copy's calendar.
	public bool known;

	/// The one player whose copy knows it (0: none but the maker, or all with known).
	public int knownBy;

	public int from;

	/// roll, forecast, request.
	public string why = "";

	/// A custom price shift: its name (empty: made on each copy from the goods) and its prices.
	public string name = "";

	public List<VsMarketNeg> negs = new List<VsMarketNeg>();
}

public sealed class MsgVsMarketList
{
	public List<MsgVsMarket> events = new List<MsgVsMarket>();
}

public sealed class MsgVsMarketAsk
{
	public int lobbyDay;
}

/// Versus: one city. The host's game rolls the market events (shortages, surpluses, harvests, breakdowns); every
/// copy gets the same ones on the same lobby day. A forecast a copy's own dealer sells becomes the city's event too,
/// known only on that copy. The players' own random rolls of these events are off.
public static class VersusMarket
{
	internal const string KStart = "vs.market.start";

	internal const string KEvent = "vs.market.event";

	internal const string KAsk = "vs.market.ask";

	internal const string KList = "vs.market.list";

	internal const string CustomPrefix = "vs_market_";

	private const int KeepDays = 2;

	// The city's events: on the host the run's own list, on a player what it was sent.
	private static readonly List<MsgVsMarket> records = new List<MsgVsMarket>();

	// This copy: what is already in the shop's game, and what its own game made.
	private static readonly HashSet<string> applied = new HashSet<string>(StringComparer.Ordinal);

	private static readonly HashSet<string> mine = new HashSet<string>(StringComparer.Ordinal);

	private static string loadedFor;

	private static PlayerStore seenStore;

	private static PlayerStore offsetFor;

	private static int offset;

	private static bool applying;

	private static bool rolling;

	private static StoreEvent slipped;

	public static int EventsShared;

	public static int EventsReceived;

	public static int EventsApplied;

	public static int RollsSuppressed;

	public static int HostBroadcasts;

	public static string LastEvent = "";

	internal static IReadOnlyList<MsgVsMarket> Records => records;

	[SystemInit]
	private static void Init()
	{
		Versus.RegisterKind(KStart, ServerStart, null);
		Versus.RegisterKind(KAsk, ServerAsk, null);
		Versus.RegisterKind(KEvent, null, ClientEvent);
		Versus.RegisterKind(KList, null, ClientList);
	}

	// ---- Days

	private static int LobbyToday => Versus.Rules?.lobbyDay ?? 1;

	/// This copy's game day less the lobby day (a reset or late shop counts its own days).
	internal static int Offset
	{
		get
		{
			PlayerStore store = Game.Store;
			if (store != offsetFor && Game.ShopLoaded)
			{
				offsetFor = store;
				offset = Game.Day - LobbyToday;
			}
			return offset;
		}
	}

	internal static int GameDayOf(int lobbyDay)
	{
		return lobbyDay + Offset;
	}

	internal static int LobbyDayOf(int gameDay)
	{
		return gameDay - Offset;
	}

	/// The morning, before the game's day counter moves: the lobby day was moved at bedtime.
	internal static void DayStarting(StoreStation station)
	{
		if (Versus.Rules == null || station == null)
		{
			return;
		}
		offsetFor = Game.Store;
		offset = station.dayCounter + 1 - Versus.Rules.lobbyDay;
	}

	// ---- Which events

	private static StoreEventBlueprint Blueprint(string id)
	{
		return StoreEventManager.normalEventBlueprints.FirstOrDefault((StoreEventBlueprint b) => b != null && b.identifier == id);
	}

	/// The city's market events: the game's random normal events, the dealers' harvest, and custom price shifts.
	internal static bool Shared(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return false;
		}
		return id == "nutrifruitHarvest" || id.StartsWith(CustomPrefix, StringComparison.Ordinal) || Blueprint(id) != null;
	}

	internal static IEnumerable<string> SharedIds => StoreEventManager.normalEventBlueprints.Where((StoreEventBlueprint b) => b != null).Select((StoreEventBlueprint b) => b.identifier).Concat(new string[1] { "nutrifruitHarvest" });

	private static string Describe(MsgVsMarket m)
	{
		return m.id + " from lobby day " + m.start + " for " + m.duration + " day(s)" + (m.known ? ", known to all" : "") + " (" + m.why + ")";
	}

	private static string NameOf(List<VsMarketNeg> negs)
	{
		VsMarketNeg vsMarketNeg = negs.FirstOrDefault((VsMarketNeg n) => n != null && n.value != 0) ?? negs.FirstOrDefault();
		if (vsMarketNeg == null)
		{
			return Lang.Tr("Market shift");
		}
		string typeDisplayName = TypeHelper.GetTypeDisplayName(vsMarketNeg.type);
		if (vsMarketNeg.value <= 0)
		{
			return Lang.Trf("{0} surplus", typeDisplayName);
		}
		return Lang.Trf("{0} shortage", typeDisplayName);
	}

	/// The newspaper's text for a custom shift: each kind of goods and how its price moves.
	private static string PricesOf(List<VsMarketNeg> negs)
	{
		List<string> list = (from n in negs
			where n != null && n.value != 0 && !string.IsNullOrEmpty(n.type)
			select TypeHelper.GetTypeDisplayName(n.type) + " " + ((n.value > 0) ? "+" : "") + n.value.ToString(CultureInfo.InvariantCulture) + "%").ToList();
		return Lang.Trf("Prices today: {0}.", string.Join(", ", list));
	}

	/// The game's own constructor for the id; a custom shift is built from its prices.
	private static StoreEvent Create(MsgVsMarket m)
	{
		StoreEvent storeEvent = null;
		if (m.id == "nutrifruitHarvest")
		{
			storeEvent = EventListNormal.CreateNutrifruitHarvest(m.duration);
		}
		else if (m.id.StartsWith(CustomPrefix, StringComparison.Ordinal))
		{
			if (m.negs == null || m.negs.Count == 0)
			{
				return null;
			}
			string text = string.IsNullOrEmpty(m.name) ? NameOf(m.negs) : m.name;
			storeEvent = new StoreEvent();
			storeEvent.identifier = m.id;
			storeEvent.newsName = text;
			storeEvent.displayName = text;
			storeEvent.newsDescription = PricesOf(m.negs);
			storeEvent.isHiddenFromNewsPaper = m.id.StartsWith(CustomPrefix + "mood", StringComparison.Ordinal);
			storeEvent.importance = 4;
			storeEvent.cooldown = 0;
			storeEvent.eventType = StoreEvent.EventType.NORMALE;
			storeEvent.eventArea = StoreEvent.EventArea.ALL;
			foreach (VsMarketNeg neg in m.negs)
			{
				if (neg != null && !string.IsNullOrEmpty(neg.type))
				{
					storeEvent.negociationDatas.Add(new NegociationData(neg.type, neg.value, text, text));
				}
			}
		}
		else
		{
			StoreEventBlueprint storeEventBlueprint = Blueprint(m.id);
			if (storeEventBlueprint?.storeEventFunc != null)
			{
				storeEvent = storeEventBlueprint.storeEventFunc();
			}
		}
		if (storeEvent != null)
		{
			storeEvent.duration = m.duration;
		}
		return storeEvent;
	}

	// ---- The public way in

	/// A market event for every shop, through the host. The caller's own copy knows it in advance; the others see it
	/// when it starts. 0 days: today.
	internal static void StartForAll(string eventId, int startInLobbyDays, int duration)
	{
		StartForAll(eventId, startInLobbyDays, duration, known: false);
	}

	/// known: on every copy's calendar from now.
	internal static void StartForAll(string eventId, int startInLobbyDays, int duration, bool known)
	{
		if (!Shared(eventId) || eventId.StartsWith(CustomPrefix, StringComparison.Ordinal))
		{
			Log.Warn("versus: " + eventId + " is not one of the city's market events");
			return;
		}
		Request(new MsgVsMarket
		{
			id = eventId,
			start = LobbyToday + Math.Max(0, startInLobbyDays),
			duration = duration,
			known = known,
			why = "request"
		});
	}

	/// A custom surge (percent above 0: dearer) or drop (below 0: cheaper) on one kind of goods, for every shop.
	internal static void PriceShiftForAll(string itemType, int percent, int startInLobbyDays, int duration, bool known = false)
	{
		if (string.IsNullOrEmpty(itemType) || percent == 0)
		{
			return;
		}
		PriceShiftForAll(new List<VsMarketNeg>
		{
			new VsMarketNeg
			{
				type = itemType,
				value = percent
			}
		}, startInLobbyDays, duration, known);
	}

	/// Several kinds of goods at once; the event's id is made from the source and the first.
	internal static void PriceShiftForAll(List<VsMarketNeg> shifts, int startInLobbyDays, int duration, bool known = false, string name = "", string source = "")
	{
		List<VsMarketNeg> list = (shifts ?? new List<VsMarketNeg>()).Where((VsMarketNeg n) => n != null && !string.IsNullOrEmpty(n.type) && n.value != 0).ToList();
		if (list.Count == 0)
		{
			return;
		}
		Request(new MsgVsMarket
		{
			id = CustomPrefix + (source ?? "") + list[0].type.ToLowerInvariant() + ((list[0].value > 0) ? "_up" : "_down"),
			start = LobbyToday + Math.Max(0, startInLobbyDays),
			duration = duration,
			known = known,
			why = "request",
			name = name ?? "",
			negs = list
		});
	}

	private static void Request(MsgVsMarket m)
	{
		if (!Net.Versus || Versus.Rules == null)
		{
			return;
		}
		if (!m.known)
		{
			m.knownBy = Net.LocalPlayer;
		}
		EventsShared++;
		Log.Info("versus: asking the host for a market event for everyone: " + Describe(m));
		Versus.ToHost(KStart, m);
	}

	// ---- This copy's own game

	/// The host's game rolled a market event and started it today.
	internal static void Rolled(StoreEvent e)
	{
		Report(e, LobbyToday, e.duration, "roll");
	}

	internal static void Slipped(StoreEvent e)
	{
		slipped = e;
	}

	/// The game queued an event: a dealer's forecast (or the perk's rumour) is the city's, the rest stays here.
	internal static void Queued(StoreEvent e, int timer)
	{
		bool flag = e != null && (e == slipped || e.identifier == "nutrifruitHarvest");
		slipped = null;
		if (flag)
		{
			Report(e, LobbyToday + timer, e.totalDuration, "forecast");
		}
	}

	private static void Report(StoreEvent e, int start, int duration, string why)
	{
		if (applying || e == null || !Shared(e.identifier) || e.identifier.StartsWith(CustomPrefix, StringComparison.Ordinal) || Versus.Rules == null)
		{
			return;
		}
		MsgVsMarket msgVsMarket = new MsgVsMarket
		{
			tok = Guid.NewGuid().ToString("N"),
			id = e.identifier,
			start = start,
			duration = Math.Max(1, duration),
			why = why
		};
		mine.Add(msgVsMarket.tok);
		EventsShared++;
		Log.Info("versus: our game made a market event, to the host: " + Describe(msgVsMarket));
		Versus.ToHost(KStart, msgVsMarket);
	}

	/// A player's own random roll of the city's events: the host's game rolls them.
	internal static bool Roll()
	{
		if (!Net.Versus || Net.LinkHost)
		{
			return true;
		}
		RollsSuppressed++;
		return false;
	}

	internal static void Rolling(bool on)
	{
		rolling = on && Net.Versus && Net.LinkHost;
	}

	internal static bool IsRolling => rolling;

	internal static bool Applying => applying;

	// ---- Host

	private static void ServerStart(int player, JToken d)
	{
		Load();
		MsgVsMarket msgVsMarket = Wire.To<MsgVsMarket>(d);
		if (msgVsMarket == null || Versus.Rules == null || !Shared(msgVsMarket.id))
		{
			Log.Warn("versus: a market event from " + Net.PlayerName(player) + " was not taken");
			return;
		}
		if (msgVsMarket.id.StartsWith(CustomPrefix, StringComparison.Ordinal))
		{
			msgVsMarket.negs = (msgVsMarket.negs ?? new List<VsMarketNeg>()).Where((VsMarketNeg n) => n != null && !string.IsNullOrEmpty(n.type)).Take(6).Select((VsMarketNeg n) => new VsMarketNeg
			{
				type = n.type,
				value = Math.Max(-90, Math.Min(200, n.value))
			}).ToList();
			if (msgVsMarket.negs.Count == 0)
			{
				return;
			}
		}
		else
		{
			msgVsMarket.negs = new List<VsMarketNeg>();
			msgVsMarket.name = "";
		}
		msgVsMarket.uid = Guid.NewGuid().ToString("N").Substring(0, 12);
		msgVsMarket.from = player;
		msgVsMarket.start = Math.Max(msgVsMarket.start, Versus.Rules.lobbyDay);
		msgVsMarket.duration = Math.Max(1, Math.Min(30, msgVsMarket.duration));
		records.Add(msgVsMarket);
		Prune();
		Save();
		HostBroadcasts++;
		Log.Info("versus: the city's market event #" + msgVsMarket.uid + " from " + Net.PlayerName(player) + ": " + Describe(msgVsMarket) + "; to every shop");
		Versus.Broadcast(KEvent, msgVsMarket);
	}

	private static void ServerAsk(int player, JToken d)
	{
		Load();
		Prune();
		MsgVsMarketList msgVsMarketList = new MsgVsMarketList
		{
			events = records.ToList()
		};
		Log.Info("versus: " + Net.PlayerName(player) + " asks for the city's market events: " + msgVsMarketList.events.Count);
		Versus.ToPlayer(player, KList, msgVsMarketList);
	}

	// ---- Every copy

	private static void ClientEvent(JToken d)
	{
		Take(Wire.To<MsgVsMarket>(d));
	}

	private static void ClientList(JToken d)
	{
		MsgVsMarketList msgVsMarketList = Wire.To<MsgVsMarketList>(d);
		if (msgVsMarketList?.events == null)
		{
			return;
		}
		foreach (MsgVsMarket item in msgVsMarketList.events.OrderBy((MsgVsMarket m) => m.start))
		{
			Take(item);
		}
	}

	private static void Take(MsgVsMarket m)
	{
		if (m == null || string.IsNullOrEmpty(m.uid) || string.IsNullOrEmpty(m.id))
		{
			return;
		}
		Load();
		if (!records.Any((MsgVsMarket r) => r.uid == m.uid))
		{
			records.Add(m);
			Prune();
			Save();
			if (m.from != Net.LocalPlayer)
			{
				EventsReceived++;
			}
			LastEvent = m.id + " lobby day " + m.start + " for " + m.duration;
		}
		Apply(m);
	}

	/// Puts the city's event in this shop's game, by this copy's own day, unless it is there already.
	private static void Apply(MsgVsMarket m)
	{
		if (!Net.Versus || !Game.ShopLoaded || StoreStation.Instance?.storeEventManager == null || applied.Contains(m.uid))
		{
			return;
		}
		applied.Add(m.uid);
		if (mine.Contains(m.tok ?? ""))
		{
			return;
		}
		StoreEventManager storeEventManager = StoreStation.Instance.storeEventManager;
		int dayCounter = StoreStation.Instance.dayCounter;
		int num = GameDayOf(m.start);
		int num2 = num + m.duration - 1;
		if (num2 < dayCounter)
		{
			return;
		}
		bool flag = m.known || (m.knownBy != 0 && m.knownBy == Net.LocalPlayer);
		if (num > dayCounter)
		{
			for (int i = 0; i < storeEventManager.futurEvents.Count; i++)
			{
				if (storeEventManager.futurEvents[i]?.identifier == m.id && storeEventManager.futurEvents[i].startDay == num)
				{
					return;
				}
			}
		}
		else if (storeEventManager.IsEventActive(m.id))
		{
			return;
		}
		StoreEvent storeEvent;
		try
		{
			storeEvent = Create(m);
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the market event " + m.id + " could not be made: " + ex.Message);
			return;
		}
		if (storeEvent == null)
		{
			Log.Warn("versus: the market event " + m.id + " is not one this game makes");
			return;
		}
		applying = true;
		try
		{
			if (num > dayCounter)
			{
				storeEventManager.QueueFuturEvent(storeEvent, num - dayCounter, flag);
				Log.Info("versus: the city's " + Describe(m) + " is on our calendar for our day " + num + (flag ? "" : " (not known to us)"));
			}
			else
			{
				// Started already: what is left of it, from today.
				storeEvent.duration = num2 - dayCounter + 1;
				storeEventManager.ActivateEvent(storeEvent);
				Log.Info("versus: the city's " + Describe(m) + " runs here from today (our day " + dayCounter + ", " + storeEvent.duration + " day(s) left)");
			}
			EventsApplied++;
		}
		catch (Exception ex2)
		{
			Log.Error("versus: putting the market event " + m.id + " in our game threw: " + ex2);
		}
		finally
		{
			applying = false;
		}
	}

	internal static void Ask()
	{
		if (!Net.Versus || Versus.Rules == null)
		{
			return;
		}
		Versus.ToHost(KAsk, new MsgVsMarketAsk
		{
			lobbyDay = LobbyToday
		});
	}

	internal static void NewDay()
	{
		Load();
		Prune();
		Ask();
	}

	/// A shop loaded (a start, a reload, a reset or a late join): what was kept, then the host's list.
	[SystemTick]
	private static void Tick()
	{
		if (!Net.Versus || Versus.Rules == null || !Game.ShopLoaded)
		{
			return;
		}
		PlayerStore store = Game.Store;
		if (store == null || store == seenStore)
		{
			return;
		}
		seenStore = store;
		applied.Clear();
		mine.Clear();
		slipped = null;
		Load();
		Prune();
		Log.Info("versus: our shop is up on day " + Game.Day + " (lobby day " + LobbyToday + ", offset " + Offset + "); " + records.Count + " market event(s) kept");
		foreach (MsgVsMarket item in records.OrderBy((MsgVsMarket m) => m.start).ToList())
		{
			Apply(item);
		}
		Ask();
	}

	private static void Prune()
	{
		int lobbyToday = LobbyToday;
		records.RemoveAll((MsgVsMarket m) => m.start + m.duration - 1 < lobbyToday - KeepDays);
	}

	private static string File0 => (Versus.RunFolder != null) ? (Versus.RunFolder + "/market.json") : null;

	private static void Load()
	{
		if (loadedFor == Versus.RunFolder)
		{
			return;
		}
		loadedFor = Versus.RunFolder;
		records.Clear();
		applied.Clear();
		mine.Clear();
		try
		{
			if (File0 != null && File.Exists(File0))
			{
				records.AddRange(JArray.Parse(File.ReadAllText(File0)).ToObject<List<MsgVsMarket>>() ?? new List<MsgVsMarket>());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the market record could not be read: " + ex.Message);
		}
	}

	private static void Save()
	{
		try
		{
			if (File0 != null)
			{
				File.WriteAllText(File0, JArray.FromObject(records).ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the market record could not be kept: " + ex.Message);
		}
	}
}

[HarmonyPatch(typeof(StoreEventManager), "HandleNewEventNormale")]
internal static class VersusMarketRollPatch
{
	private static bool Prefix()
	{
		if (!Net.Versus)
		{
			return true;
		}
		if (!VersusMarket.Roll())
		{
			return false;
		}
		VersusMarket.Rolling(on: true);
		return true;
	}

	private static Exception Finalizer(Exception __exception)
	{
		if (Net.Versus)
		{
			VersusMarket.Rolling(on: false);
		}
		return __exception;
	}
}

[HarmonyPatch(typeof(StoreEventManager), "ActivateEvent")]
internal static class VersusMarketActivatePatch
{
	private static void Postfix(StoreEventManager __instance, StoreEvent storeEvent)
	{
		if (Net.Versus && VersusMarket.IsRolling && !VersusMarket.Applying && storeEvent != null && __instance.IsEventActive(storeEvent.identifier))
		{
			VersusMarket.Rolled(storeEvent);
		}
	}
}

[HarmonyPatch(typeof(StoreEvent), "CreateAndAddSlip")]
internal static class VersusMarketSlipPatch
{
	private static void Prefix(StoreEvent __instance)
	{
		if (Net.Versus)
		{
			VersusMarket.Slipped(__instance);
		}
	}
}

[HarmonyPatch(typeof(StoreEventManager), "QueueFuturEvent")]
internal static class VersusMarketQueuePatch
{
	private static void Postfix(StoreEvent storeEvent, int day)
	{
		if (Net.Versus && !VersusMarket.Applying)
		{
			VersusMarket.Queued(storeEvent, day);
		}
	}
}

[HarmonyPatch(typeof(StoreStation), "StartDay")]
internal static class VersusMarketDayPatch
{
	private static void Prefix(StoreStation __instance)
	{
		if (Net.Versus)
		{
			VersusMarket.DayStarting(__instance);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "BeginDay")]
internal static class VersusMarketBeginDayPatch
{
	private static void Postfix()
	{
		if (Net.Versus)
		{
			VersusMarket.NewDay();
		}
	}
}
