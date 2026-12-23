using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Versus faction orders: both shops have Joe Wild's Marketplace Requests and report their trade groups, their
/// production machines and the upgrade; the player (the gunsmith) also puts a recycler in its shop. The host (the water
/// merchant) checks that the recycler makes the gunsmith a supplier of the tower pair's scrap without the junker's
/// group (both of that pair's sides then being the gunsmith's, it is not matched), that a made-up shop owning an ammo
/// press supplies the launch pair's rounds without the gunsmith's group, and that no pair is matched or picked while
/// only one shop has Marketplace Requests. It checks that its picker only chooses pairs that set the water merchant
/// against the gunsmith, then
/// forces the launch pair (the Upper Levels' party wanting water against the Revolution wanting rounds to crash it);
/// both sides show on both PC boards as the factions' own StoreRequests, exactly one card a side, each marked contested
/// and naming the other side; posting again adds none. The host holds its board, so the pair stays on
/// it. The player (the gunsmith) fills the Revolution's pistol rounds with the game's card and is paid the game's
/// reward; the host calls the party off, starts the mob-justice event for every shop from lobby day 2 and posts the
/// news. The host then fills the called-off party's premium water late from its held board: refused, the reward taken
/// back, the water back on its counter. Let go, the host's board is clear too. After night 1 the event runs on both
/// copies.
public abstract class VersusOrderBase : VersusRequestBase
{
	protected const int PairIndex = 0;

	protected const string PlayerItem = "small_pistol_ammo";

	protected const int PlayerCount = 12;

	protected const string LateItem = "bottled_water_premium";

	protected const int LateCount = 1;

	protected const string PlayerFaction = "FACTION_REVOLUTION";

	protected const string LateFaction = "FACTION_UPPER_LEVEL";

	protected const string Outcome = "lower_level_mob_justice";

	protected static StoreEventManager Events => StoreStation.Instance.storeEventManager;

	protected static string Ox
	{
		get
		{
			string text = "-";
			try
			{
				text = "active [" + string.Join(", ", Events.GetActiveEvents().Select((StoreEvent e) => e.identifier + "@" + VersusMarket.LobbyDayOf(e.startDay) + "/" + e.totalDuration + (e.IsKnown ? "" : "?"))) + "], queued [" + string.Join(", ", Events.futurEvents.Select((StoreEvent e) => e.identifier + "@" + VersusMarket.LobbyDayOf(e.startDay) + "/" + e.totalDuration + (e.IsKnown ? "" : "?"))) + "]";
			}
			catch
			{
			}
			return VersusOrders.Describe() + "; " + VersusRequests.Describe() + "; board " + Board() + "; " + text + "; " + Where;
		}
	}

	protected static List<StoreRequest> OrderCards => VersusRequests.OnBoard().Where((StoreRequest r) => !string.IsNullOrEmpty(r.factionId)).ToList();

	/// The pair's cards on the game's board: two, each marked contested and naming the other side's requester.
	protected static string Marked()
	{
		PCUIManager.Instance.OpenUI();
		List<StoreRequestElement> list = PCUIManager.Instance.gridLayout.GetComponentsInChildren<StoreRequestElement>(true).Where((StoreRequestElement e) => e.storeRequest != null && VersusRequests.IsRival(e.storeRequest) && !string.IsNullOrEmpty(e.storeRequest.factionId)).ToList();
		if (list.Count != 2)
		{
			return list.Count + " faction card(s) on the board";
		}
		foreach (StoreRequestElement item in list)
		{
			MsgVsReqEntry msgVsReqEntry = VersusRequests.Opposing(item.storeRequest.id.Substring(VersusRequests.IdPrefix.Length));
			if (msgVsReqEntry == null || !item.faction.text.StartsWith("Contested", StringComparison.Ordinal))
			{
				return "card " + item.storeRequest.id + " not marked: faction '" + item.faction.text + "', description '" + item.description.text + "', opposing " + (msgVsReqEntry?.name ?? "none");
			}
		}
		return null;
	}

	protected static StoreRequest Card(string item, string faction)
	{
		return OrderCards.FirstOrDefault((StoreRequest r) => r.requiredItem == item && r.factionId == faction);
	}

	protected static double Rep(string faction)
	{
		return StoreReputation.GetStoreReputation(faction)?.GetReputationExact() ?? double.NaN;
	}

	protected static StoreEvent Queued(string id)
	{
		return Events.futurEvents.FirstOrDefault((StoreEvent e) => e != null && e.identifier == id);
	}

	protected static bool QueuedFor(string id, int lobbyDay, int duration)
	{
		StoreEvent storeEvent = Queued(id);
		return storeEvent != null && VersusMarket.LobbyDayOf(storeEvent.startDay) == lobbyDay && storeEvent.totalDuration == duration && storeEvent.IsKnown;
	}

	protected static bool Runs(string id, int lobbyDay, int duration)
	{
		StoreEvent activeEvent = Events.GetActiveEvent(id);
		return activeEvent != null && Versus.Rules.lobbyDay == lobbyDay && VersusMarket.LobbyDayOf(activeEvent.startDay) == lobbyDay && activeEvent.totalDuration == duration && activeEvent.IsKnown;
	}

	/// A pair matched to two different shops, side a's having its trade group and side b's its own, the two groups
	/// being the water merchant's and the gunsmith's.
	protected static bool WaterAgainstGuns(int index)
	{
		if (index < 0 || index >= VersusOrders.Pairs.Count)
		{
			return false;
		}
		string[] array = VersusOrders.MatchNames(index);
		if (array == null || array[0] == array[1])
		{
			return false;
		}
		List<KeyValuePair<string, HashSet<string>>> list = VersusOrders.ShopGroups();
		VsOrderPair vsOrderPair = VersusOrders.Pairs[index];
		HashSet<string> hashSet = list.FirstOrDefault((KeyValuePair<string, HashSet<string>> g) => g.Key == array[0]).Value;
		HashSet<string> hashSet2 = list.FirstOrDefault((KeyValuePair<string, HashSet<string>> g) => g.Key == array[1]).Value;
		return hashSet != null && hashSet2 != null && hashSet.Contains(vsOrderPair.a.group) && hashSet2.Contains(vsOrderPair.b.group) && new HashSet<string> { vsOrderPair.a.group, vsOrderPair.b.group }.SetEquals(new string[2] { "water", "gunsmith" });
	}

	/// A machine of nobody's trade that makes scrap metal, the junker's side of the tower pair.
	protected const string Recycler = "recycler";

	protected static string Sx => string.Join("; ", VersusOrders.ShopSupplies().Select((VsOrderSupply s) => s.ToString())) + "; " + Ox;

	protected static VsOrderSupply RivalSupply()
	{
		return (Rival == null) ? null : VersusOrders.ShopSupplies().FirstOrDefault((VsOrderSupply s) => s.name == Rival.name);
	}

	/// A made-up shop for the matching checks.
	protected static VsOrderSupply Supply(string name, string group, string machine, bool requests)
	{
		VsOrderSupply vsOrderSupply = new VsOrderSupply
		{
			name = name,
			requests = requests
		};
		if (group != null)
		{
			vsOrderSupply.groups.Add(group);
		}
		if (machine != null)
		{
			vsOrderSupply.machines.Add(machine);
		}
		return vsOrderSupply;
	}

	/// Puts one machine in our shop, owned: on the floor, or in the back room when it does not fit.
	protected void SpawnMachine(string kind)
	{
		Do(kind + "-in-our-shop", delegate
		{
			GameItem gameItem = ItemSpawner.Spawn(kind);
			if (gameItem == null)
			{
				return "the game made no " + kind;
			}
			GeneralHelper.SetItemOwned(gameItem, true);
			GraphUtils.EmporiumTryAdd(gameItem);
			if (gameItem.parentInventory == null)
			{
				GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.backInvinvElement, gameItem);
			}
			return kind + ((gameItem.parentInventory != null) ? " in" : " did not fit") + "; owned " + Owned(kind);
		});
		Check("we-own-a-" + kind, () => Owned(kind) >= 1, () => "owned " + Owned(kind));
	}

	protected static string OrdersFile => Versus.RunFolder + "/orders.json";

	protected static string OrdersRecord => File.Exists(OrdersFile) ? File.ReadAllText(OrdersFile) : "";

	protected void Spawn(string kind, int count)
	{
		Do(count + "-" + kind + "-in-our-shop", delegate
		{
			string text = "";
			for (int i = 0; i < count; i++)
			{
				GameItem gameItem = ItemSpawner.Spawn(kind);
				if (gameItem == null)
				{
					return "the game made no " + kind;
				}
				GeneralHelper.SetItemOwned(gameItem, true);
				GraphUtils.EmporiumTryAdd(gameItem);
				text += (gameItem.parentInventory != null) ? " in" : " did not fit";
			}
			return kind + ":" + text + "; owned " + Owned(kind);
		});
		Check("enough-" + kind, () => Owned(kind) >= count, () => "owned " + Owned(kind));
	}

	/// Presses the game's own card button for a request on the PC board.
	protected static string Press(StoreRequest r)
	{
		if (r == null)
		{
			return "no such card";
		}
		PCUIManager.Instance.OpenUI();
		StoreRequestElement storeRequestElement = PCUIManager.Instance.gridLayout.GetComponentsInChildren<StoreRequestElement>(true).FirstOrDefault((StoreRequestElement e) => e.storeRequest == r);
		if (storeRequestElement == null)
		{
			return "no card for " + r.id + " on the board";
		}
		if (!storeRequestElement.acceptButton.interactable)
		{
			return "the card's button is off";
		}
		storeRequestElement.acceptButton.onClick.Invoke();
		return "pressed " + r.id;
	}

	protected void Opening()
	{
		Check("two-lobby-days", () => Versus.Rules.days == 2 && Versus.Rules.mode == "days", () => "days " + Versus.Rules.days + ", mode " + Versus.Rules.mode);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		UnlockRequests();
		WaitFor("we-told-the-host-our-trades", 60f, () => VersusOrders.TradesReported >= 1 && VersusOrders.LastGroups.Length > 0, () => Ox);
	}
}

public sealed class VersusOrderHost : VersusOrderBase
{
	public override string Name => "vs-oh";

	public override float TimeoutSeconds => 900f;

	private int cashBefore;

	private int ownedBefore;

	private double repBefore;

	private int reward;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		Opening();
		WaitFor("both-shops-told-us-their-trades", 120f, () => VersusOrders.TradesHeard >= 2 && VersusOrders.ShopGroups().Count == 2 && VersusOrders.ShopGroups().All((KeyValuePair<string, HashSet<string>> g) => g.Value.Count > 0), () => string.Join("; ", VersusOrders.ShopGroups().Select((KeyValuePair<string, HashSet<string>> g) => g.Key + ": " + string.Join(",", g.Value))) + "; " + Ox);
		Check("water-merchant-and-gunsmith", () => VersusOrders.ShopGroups().Any((KeyValuePair<string, HashSet<string>> g) => g.Value.Contains("water")) && VersusOrders.ShopGroups().Any((KeyValuePair<string, HashSet<string>> g) => g.Value.Contains("gunsmith")), () => Ox);
		WaitFor("both-shops-have-marketplace-requests-and-the-gunsmith-its-recycler", 90f, delegate
		{
			List<VsOrderSupply> list = VersusOrders.ShopSupplies();
			VsOrderSupply vsOrderSupply = RivalSupply();
			return list.Count == 2 && list.All((VsOrderSupply s) => s.requests) && vsOrderSupply != null && vsOrderSupply.machines.Contains(Recycler);
		}, () => Sx);
		Check("the-recycler-makes-the-gunsmith-a-scrap-supplier", delegate
		{
			List<VsOrderSupply> list = VersusOrders.ShopSupplies();
			int num = list.FindIndex((VsOrderSupply s) => Rival != null && s.name == Rival.name);
			VsOrderPair vsOrderPair = VersusOrders.PairOf("tower");
			int num2 = VersusOrders.Pairs.IndexOf(vsOrderPair);
			// The tower's two sides are then both the gunsmith's: no second shop, no match.
			return num >= 0 && !list[num].groups.Contains(vsOrderPair.b.group) && VersusOrders.Suppliers(vsOrderPair.b, list).Contains(num) && VersusOrders.Suppliers(vsOrderPair.a, list).SequenceEqual(new int[1] { num }) && VersusOrders.Match(num2, list) == null;
		}, () => Sx);
		Check("a-machine-owner-supplies-a-side-without-its-trade", delegate
		{
			VsOrderSide b = VersusOrders.Pairs[PairIndex].b;
			VsOrderSupply vsOrderSupply = Supply("bot-water", "water", null, requests: true);
			VsOrderSupply vsOrderSupply2 = Supply("bot-press", null, "ammo_press", requests: true);
			VsOrderSupply vsOrderSupply3 = Supply("bot-plain", null, null, requests: true);
			int[] array = VersusOrders.Match(PairIndex, new List<VsOrderSupply> { vsOrderSupply, vsOrderSupply2 });
			return b.machines.Contains("ammo_press") && VersusOrders.Supplies(b, vsOrderSupply2) && !VersusOrders.Supplies(b, vsOrderSupply3) && array != null && array[0] == 0 && array[1] == 1 && VersusOrders.Match(PairIndex, new List<VsOrderSupply> { vsOrderSupply, vsOrderSupply3 }) == null;
		}, () => Sx);
		Check("no-pair-while-only-one-shop-has-marketplace-requests", delegate
		{
			List<VsOrderSupply> list = new List<VsOrderSupply>
			{
				Supply("bot-water", "water", "bottle_printer", requests: true),
				Supply("bot-guns", "gunsmith", "ammo_press", requests: false)
			};
			List<VsOrderSupply> list2 = VersusOrders.ShopSupplies();
			foreach (VsOrderSupply item in list2)
			{
				if (Rival != null && item.name == Rival.name)
				{
					item.requests = false;
				}
			}
			return Enumerable.Range(0, VersusOrders.Pairs.Count).All((int i) => VersusOrders.Match(i, list) == null && VersusOrders.Match(i, list2) == null) && VersusOrders.Pick(list) == -1 && VersusOrders.Pick(list2) == -1 && VersusOrders.PairsPosted == 0;
		}, () => Sx);
		Check("the-launch-pair-sets-the-water-merchant-against-the-gunsmith", () => WaterAgainstGuns(PairIndex) && VersusOrders.Pairs[PairIndex].key == "launch", () => Ox);
		Check("the-host-picks-a-pair-that-sets-the-two-shops-against-each-other", () => Enumerable.Range(0, 6).All((int i) => WaterAgainstGuns(VersusOrders.Pick())), () => Ox);
		Check("no-pair-on-day-1", () => VersusOrders.PairsPosted == 0 && OrderCards.Count == 0, () => Ox);
		Spawn(LateItem, LateCount);
		Do("force-the-launch-pair-and-hold-our-board", delegate
		{
			string text = VersusOrders.ForcePair(PairIndex);
			VersusRequests.HoldBoard = true;
			return (text ?? "posted") + "; " + Ox;
		});
		Check("one-pair-posted", () => VersusOrders.PairsPosted == 1 && VersusOrders.LastPair == "launch" && VersusOrders.Records.Count == 1, () => Ox);
		Check("matched-to-us-and-the-gunsmith", () => Mine != null && Rival != null && VersusOrders.Records[0].shopA == Mine.name && VersusOrders.Records[0].shopB == Rival.name, () => Ox);
		Check("both-sides-on-our-own-board", delegate
		{
			StoreRequest storeRequest = Card(LateItem, LateFaction);
			StoreRequest storeRequest2 = Card(PlayerItem, PlayerFaction);
			return OrderCards.Count == 2 && storeRequest != null && storeRequest2 != null && storeRequest.reputationReward > 0 && storeRequest.creditReward >= VersusOrders.MinReward && storeRequest.requiredItemCount == LateCount && storeRequest2.requiredItemCount == PlayerCount && DayNightBotBase.Ps.storeRequests.Contains(storeRequest);
		}, () => Ox);
		Do("post-again-and-publish-again", delegate
		{
			string text = VersusOrders.ForcePair(PairIndex);
			int num = VersusOrders.Tidy();
			VersusRequests.Publish();
			return (text ?? "posted") + "; tidied " + num + "; " + Ox;
		});
		Check("still-one-pair-of-two-cards", () => VersusOrders.PairsPosted == 1 && VersusOrders.Records.Count == 1 && VersusRequests.OrdersOf(VersusOrders.Records[0].id).Count == 2 && VersusRequests.OpenOrders().Count == 2, () => Ox);
		Check("kept-in-the-run's-folder", () => OrdersRecord.Contains("\"launch\"") && HostRecord.Contains(LateFaction) && HostRecord.Contains(PlayerFaction), () => OrdersFile);
		WaitFor("the-player-filled-the-revolution's-order", 240f, () => VersusOrders.OrdersFilled == 1, () => Ox);
		Check("the-player-won-the-pair", () => Rival != null && VersusOrders.LastWinner == Rival.name && VersusOrders.Records[0].state == "won" && VersusOrders.Records[0].side == "b", () => Ox);
		Check("the-rest-is-called-off", delegate
		{
			List<VsRequest> list = VersusRequests.OrdersOf(VersusOrders.Records[0].id);
			return list.Count == 2 && list.Count((VsRequest q) => q.state == "filled") == 1 && list.Count((VsRequest q) => q.state == "off") == list.Count - 1 && VersusOrders.OrdersCalledOff == list.Count - 1;
		}, () => Ox);
		Check("the-market-event-and-the-news", () => VersusOrders.MarketEvents == 1 && VersusOrders.LastEvent == Outcome && VersusOrders.NewsPosted == 1, () => Ox);
		Check("our-held-board-still-has-the-party", () => Card(LateItem, LateFaction) != null && Owned(LateItem) >= LateCount, () => Ox);
		Do("fill-the-party-late-with-the-game's-card", delegate
		{
			StoreRequest storeRequest = Card(LateItem, LateFaction);
			reward = storeRequest?.creditReward ?? 0;
			cashBefore = DayNightBotBase.Ps.playerCash;
			ownedBefore = Owned(LateItem);
			repBefore = Rep(LateFaction);
			return Press(storeRequest) + "; cash " + cashBefore + " -> " + DayNightBotBase.Ps.playerCash + ", owned " + ownedBefore + " -> " + Owned(LateItem) + ", reputation " + repBefore + " -> " + Rep(LateFaction);
		});
		WaitFor("refused-by-the-host", 30f, () => VersusOrders.OrdersRefused == 1, () => Ox);
		Check("the-reward-is-taken-back", () => DayNightBotBase.Ps.playerCash == cashBefore && Math.Abs(Rep(LateFaction) - repBefore) < 0.001, () => "cash " + DayNightBotBase.Ps.playerCash + " (before " + cashBefore + ", reward " + reward + "), reputation " + Rep(LateFaction) + " (before " + repBefore + "); " + Ox);
		Check("the-water-is-back", () => Owned(LateItem) == ownedBefore, () => "owned " + Owned(LateItem) + " (before " + ownedBefore + ")");
		Check("still-one-winner", () => VersusOrders.OrdersFilled == 1 && VersusOrders.MarketEvents == 1 && VersusOrders.NewsPosted == 1, () => Ox);
		Do("let-our-board-go", delegate
		{
			PCUIManager.Instance.HideUI();
			VersusRequests.ReleaseBoard();
			return Ox;
		});
		WaitFor("the-party-is-gone-from-our-board", 30f, () => OrderCards.Count == 0 && VersusRequests.Orders.Count == 0, () => Ox);
		Check("the-event-is-on-our-calendar-for-lobby-day-2", () => QueuedFor(Outcome, 2, 2), () => Ox);
		Check("the-run-records-the-winner", () => OrdersRecord.Contains("\"won\"") && HostRecord.Contains("\"off\""), () => OrdersFile);
		CloseAndGoToBed("night1");
		WaitFor("lobby-day-2", 180f, () => Versus.NightsRun == 1 && DayNightBotBase.Day == 2 && Versus.Rules.lobbyDay == 2, () => Ox);
		Check("the-event-runs-here", () => Runs(Outcome, 2, 2), () => Ox);
		Check("no-new-pair-on-the-last-day", () => VersusOrders.PairsPosted == 1 && OrderCards.Count == 0, () => Ox);
	}
}

public sealed class VersusOrderB : VersusOrderBase
{
	public override string Name => "vs-ob";

	public override float TimeoutSeconds => 900f;

	private int cashBefore;

	private double repBefore;

	private int reward;

	private int ownedBefore;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		Opening();
		Check("we-are-the-gunsmith", () => VersusOrders.LastGroups.Contains("gunsmith"), () => Ox);
		SpawnMachine(Recycler);
		WaitFor("we-told-the-host-our-recycler-and-marketplace-requests", 45f, () => VersusOrders.LastRequests && VersusOrders.LastMachines.Split(',').Contains(Recycler), () => Ox);
		Spawn(PlayerItem, PlayerCount);
		WaitFor("the-pair-is-on-our-board", 240f, () => Card(PlayerItem, PlayerFaction) != null && Card(LateItem, LateFaction) != null, () => Ox);
		Check("seen-once-as-a-pair", () => VersusOrders.PairsSeen == 1 && VersusRequests.Orders.Count == 2 && OrderCards.Count == 2 && VersusRequests.Open.Count == 0, () => Ox);
		Check("the-cards-read-as-a-contest", () => Marked() == null, () => Marked() + "; " + Ox);
		Check("the-faction's-own-card", delegate
		{
			StoreRequest storeRequest = Card(PlayerItem, PlayerFaction);
			return storeRequest.reputationReward > 0 && storeRequest.creditReward >= VersusOrders.MinReward && storeRequest.requiredItemCount == PlayerCount && storeRequest.CanFillRequest();
		}, () => Ox);
		Do("fill-the-revolution's-order-with-the-game's-card", delegate
		{
			StoreRequest storeRequest = Card(PlayerItem, PlayerFaction);
			reward = storeRequest.creditReward;
			cashBefore = DayNightBotBase.Ps.playerCash;
			repBefore = Rep(PlayerFaction);
			ownedBefore = Owned(PlayerItem);
			return Press(storeRequest) + "; cash " + cashBefore + " -> " + DayNightBotBase.Ps.playerCash + ", reputation " + repBefore + " -> " + Rep(PlayerFaction) + ", owned " + Owned(PlayerItem);
		});
		Check("the-game's-reward", () => DayNightBotBase.Ps.playerCash == cashBefore + reward && Rep(PlayerFaction) > repBefore && Owned(PlayerItem) == ownedBefore - PlayerCount, () => "cash " + DayNightBotBase.Ps.playerCash + " (before " + cashBefore + ", reward " + reward + "), reputation " + Rep(PlayerFaction) + " (before " + repBefore + "), owned " + Owned(PlayerItem) + " (before " + ownedBefore + ")");
		WaitFor("the-host-confirmed-we-won", 30f, () => VersusOrders.OurFills == 1 && VersusOrders.ResultsSeen == 1 && Mine != null && VersusOrders.LastWinner == Mine.name, () => Ox);
		WaitFor("the-party-is-called-off-on-our-board", 30f, () => OrderCards.Count == 0 && VersusRequests.Orders.Count == 0, () => Ox);
		Check("the-reward-is-ours-to-keep", () => DayNightBotBase.Ps.playerCash == cashBefore + reward && VersusOrders.OrdersRefused == 0, () => Ox);
		WaitFor("the-event-is-on-our-calendar-for-lobby-day-2", 60f, () => QueuedFor(Outcome, 2, 2), () => Ox);
		Do("close-the-pc", delegate
		{
			PCUIManager.Instance.HideUI();
			return "closed";
		});
		CloseAndGoToBed("night1");
		WaitFor("lobby-day-2", 180f, () => Versus.NightsRun == 1 && DayNightBotBase.Day == 2 && Versus.Rules.lobbyDay == 2, () => Ox);
		Check("the-event-runs-here-too", () => Runs(Outcome, 2, 2), () => Ox);
	}
}
