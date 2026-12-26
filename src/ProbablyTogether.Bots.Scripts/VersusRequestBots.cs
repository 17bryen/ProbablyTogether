using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProbablyTogether.Systems;
using UnityEngine;

namespace ProbablyTogether.Bots.Scripts;

/// Versus requests: both shops have Joe Wild's Marketplace Requests. The player posts two requests from the PC board's
/// card and the posting window, paying each tax and the held offer: 2 toilet paper at 150% for 3 days, 1 processed meat
/// at its value for 1 day. The first shows on the host's own PC board as a StoreRequest naming the player; the host fills
/// it with the game's own card button and is paid the offer; the toilet paper lands on the player's open counter. The
/// second expires at the first bedtime: its offer comes back, its tax does not. The host also checks that bottled water
/// may be asked for at a price, and that only a bottle full of clean, rightly labelled water fills such a request. The
/// player also orders energy drinks from the broker twice, 2 then 1, paying 250% and then 300% of their value; neither
/// order is on the host's board, and the goods are on the player's counter, owned and not stolen, at the next opening.
/// Until a game save they are placed but unsaved: a load of the shop then puts them back to wait and they arrive again;
/// after a save, a load brings nothing twice. The window's search finds an item in neither of its lists; a kind of a trade nobody in the run has shows refused,
/// naming the trade, and the host refuses it too when it is sent past the player's own checks. The host also checks
/// that a Pure water request is priced above a Basewater one and takes only Pure water, and that a printer chip is
/// refused while no shop of the run supplies the Gunsmith's trade.
public abstract class VersusRequestBase : VersusEffectsBase
{
	protected const string WantedA = "toilet_paper";

	protected const int CountA = 2;

	protected const int PercentA = 150;

	protected const int DaysA = 3;

	protected const string WantedB = "processed_meat";

	protected const int DaysB = 1;

	/// A water bottle: asked for full of clean water.
	protected const string Water = "bottled_water";

	/// From the broker: 2, then 1 more the same week.
	protected const string Brokered = "energy_drink";

	protected const int BrokerCountA = 2;

	protected const int BrokerCountB = 1;

	/// Kinds in neither of the window's lists: the first the shop does not hold is searched for.
	protected static readonly string[] Searched = new string[4] { "rubbing_alcohol", "smelling_salt", "surgery_tool", "salve" };

	/// A Gunsmith's printer chip.
	protected const string Chip = "printer_chip_pistol";

	/// A kind whose trade no shop of the run has, worth something and searched for by its own name, or null.
	protected static string Locked()
	{
		return VersusRequests.TradeKinds.OrderBy((string id) => id, StringComparer.Ordinal).FirstOrDefault(delegate(string id)
		{
			VsReqKind vsReqKind = VersusRequests.KindOf(id);
			return vsReqKind != null && vsReqKind.Allowed && !vsReqKind.Water && vsReqKind.Value > 0 && !VersusRequests.TradeHeld(VersusRequests.TradeOf(id));
		});
	}

	/// Why a bottle of water filled this way does not fill a request of the grade, or null; the bottle is destroyed.
	protected static string JudgeAtGrade(Action<GameItem> fill, int grade, out string what)
	{
		GameItem gameItem = DirectoryMaster.Item(Water);
		try
		{
			fill?.Invoke(gameItem);
			what = WaterHelper.GetTotalVolume(gameItem) / 1000 + " ml at purity " + WaterHelper.GetWaterPurity(gameItem);
			return VersusRequests.NotFullOfWater(gameItem, grade);
		}
		finally
		{
			gameItem.Destroy();
		}
	}

	protected static string TradeName(string kind)
	{
		return (kind == null) ? "" : Specs.Label(VersusRequests.TradeOf(kind));
	}

	/// The broker's price at a percent of the kind's value.
	protected static int BrokerAt(string kind, int count, int percent)
	{
		VsReqKind vsReqKind = VersusRequests.KindOf(kind);
		return (vsReqKind == null) ? (-1) : ((int)Math.Round((double)vsReqKind.Value * (double)count * (double)percent / 100.0, MidpointRounding.AwayFromZero));
	}

	protected static string Qx => VersusRequests.Describe() + "; window " + ProbablyTogether.UI.VersusRequestWindow.IsOpen + " (opened " + ProbablyTogether.UI.VersusRequestWindow.Opened + "), cash " + (BotProbes.InShop ? DayNightBotBase.Ps.playerCash : 0) + ", unlocked " + (BotProbes.InShop && VersusRequests.Unlocked()) + "; " + Where;

	/// The offer the window makes at a percent of the item's value, as the host's board must show it.
	protected static int OfferAt(string kind, int count, int percent)
	{
		VsReqKind vsReqKind = VersusRequests.KindOf(kind);
		if (vsReqKind == null)
		{
			return -1;
		}
		int value = (int)Math.Round((double)VersusRequests.Base(vsReqKind, count) * (double)percent / 100.0, MidpointRounding.AwayFromZero);
		return Mathf.Clamp(value, VersusRequests.MinOffer(vsReqKind, count), VersusRequests.MaxOffer(vsReqKind, count));
	}

	protected static int Owned(string kind)
	{
		EmporiumEntry instance = EmporiumEntry.Instance;
		if (instance == null)
		{
			return -1;
		}
		return instance.GetAllOwnedItems().Count((GameItem i) => i != null && i.identifier == kind);
	}

	protected static int OnCounter(string kind)
	{
		GameGridInventory gameGridInventory = (EmporiumEntry.Instance == null) ? null : EmporiumEntry.Instance.frontInvinvElement;
		if (gameGridInventory == null)
		{
			return -1;
		}
		return gameGridInventory.childItems.Count((GameItem i) => i != null && i.identifier == kind && GeneralHelper.IsItemOwned(i));
	}

	protected void UnlockRequests()
	{
		Do("joe-wild's-marketplace-requests", delegate
		{
			NetworkUpgrade networkUpgrade = DayNightBotBase.Ps.networkUpgrade[VersusRequests.Upgrade];
			if (!networkUpgrade.IsUnlocked())
			{
				networkUpgrade.Unlock();
			}
			DayNightBotBase.Ps.playerCash = 5000;
			return "unlocked " + networkUpgrade.IsUnlocked() + ", pc screen " + StoreUIManager.Instance.pcScreenObject.activeSelf + ", cash " + DayNightBotBase.Ps.playerCash;
		});
		Check("the-upgrade-is-ours", () => VersusRequests.Unlocked() && StoreUIManager.Instance.pcScreenObject.activeSelf, () => Qx);
	}

	/// Whether a rival's request for one bottle of water takes a bottle filled this way; the bottle is destroyed.
	protected static bool FillsWaterRequest(Action<GameItem> fill, out string why)
	{
		GameItem gameItem = DirectoryMaster.Item(Water);
		try
		{
			fill?.Invoke(gameItem);
			StoreRequest storeRequest = new StoreRequest
			{
				id = VersusRequests.IdPrefix + "bot-water",
				title = "bot",
				requiredItem = Water,
				requiredItemCount = 1
			};
			why = (VersusRequests.NotFullOfWater(gameItem) ?? "full of clean water") + ", " + WaterHelper.GetTotalVolume(gameItem) / 1000 + " ml at purity " + WaterHelper.GetWaterPurity(gameItem);
			return storeRequest.CanThisItemFillRequest(gameItem);
		}
		finally
		{
			gameItem.Destroy();
		}
	}

	protected static string Board()
	{
		return string.Join(", ", (DayNightBotBase.Ps?.storeRequests ?? new System.Collections.Generic.List<StoreRequest>()).Select((StoreRequest r) => r.id + " '" + r.requesterName + "' " + r.requiredItemCount + " " + r.requiredItem + " for " + r.creditReward + " (" + r.duration + "d)"));
	}

	protected static string HostFile => Versus.RunFolder + "/requests.json";

	protected static string HostRecord => File.Exists(HostFile) ? File.ReadAllText(HostFile) : "";
}

public sealed class VersusRequestHost : VersusRequestBase
{
	public override string Name => "vs-qh";

	public override float TimeoutSeconds => 900f;

	private int offerA;

	private int cashBefore;

	private int ownedBefore;

	private bool waterJudged;

	private bool pureJudged;

	private bool emptyJudged;

	private const int PureGrade = 2;

	private StoreRequest A => VersusRequests.OnBoard().FirstOrDefault((StoreRequest r) => r.requiredItem == WantedA);

	private StoreRequest B => VersusRequests.OnBoard().FirstOrDefault((StoreRequest r) => r.requiredItem == WantedB);

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		UnlockRequests();
		Check("bottled-water-can-be-asked-for-at-a-price", delegate
		{
			VsReqKind vsReqKind = VersusRequests.KindOf(Water);
			return vsReqKind != null && vsReqKind.Water && vsReqKind.Allowed && vsReqKind.Value > 0 && VersusRequests.LocalRefusal(Water, 1, VersusRequests.MinOffer(vsReqKind, 1), DaysB) == null;
		}, delegate
		{
			VsReqKind vsReqKind = VersusRequests.KindOf(Water);
			return (vsReqKind == null) ? "no kind" : ("'" + vsReqKind.Name + "' water " + vsReqKind.Water + ", allowed " + vsReqKind.Allowed + " (" + vsReqKind.Why + "), worth " + vsReqKind.Value + "; posting: " + (VersusRequests.LocalRefusal(Water, 1, VersusRequests.MinOffer(vsReqKind, 1), DaysB) ?? "ok"));
		});
		Do("only-a-full-clean-bottle-fills-a-water-request", delegate
		{
			bool flag = FillsWaterRequest(null, out var why);
			bool flag2 = FillsWaterRequest(WaterHelper.FillWithBaseWater, out var why2);
			bool flag3 = FillsWaterRequest(delegate(GameItem i)
			{
				WaterHelper.AddBaseWater(i, WaterHelper.GetTotalCapacity(i) / 2);
			}, out var why3);
			bool flag4 = FillsWaterRequest(WaterHelper.FillWithRustWater, out var why4);
			bool flag5 = FillsWaterRequest(delegate(GameItem i)
			{
				WaterHelper.FillWithBaseWater(i);
				WaterFeatureHelper.UpdateWaterFeatureFake(i, WaterFeatureHelper.HIGH_QUALITY_WATER_PURITY);
			}, out var why5);
			waterJudged = !flag && flag2 && !flag3 && !flag4 && !flag5;
			return "empty " + flag + " (" + why + "); full " + flag2 + " (" + why2 + "); half " + flag3 + " (" + why3 + "); rustwater " + flag4 + " (" + why4 + "); basewater labelled high quality " + flag5 + " (" + why5 + ")";
		});
		Check("the-water-request-judged-each-bottle", () => waterJudged, () => Qx);
		Check("pure-water-is-priced-above-basewater", delegate
		{
			VsReqKind vsReqKind = VersusRequests.KindOf(Water, 0);
			VsReqKind vsReqKind2 = VersusRequests.KindOf(Water, PureGrade);
			return vsReqKind != null && vsReqKind2 != null && vsReqKind2.Water && vsReqKind2.Allowed && vsReqKind2.Value > vsReqKind.Value && vsReqKind2.Name != vsReqKind.Name && VersusRequests.LocalRefusal(Water, 1, VersusRequests.MinOffer(vsReqKind2, 1), DaysB, PureGrade) == null;
		}, delegate
		{
			VsReqKind vsReqKind = VersusRequests.KindOf(Water, 0);
			VsReqKind vsReqKind2 = VersusRequests.KindOf(Water, PureGrade);
			return "basewater '" + vsReqKind?.Name + "' " + vsReqKind?.Value + "; pure '" + vsReqKind2?.Name + "' " + vsReqKind2?.Value + "; posting: " + ((vsReqKind2 == null) ? "no kind" : (VersusRequests.LocalRefusal(Water, 1, VersusRequests.MinOffer(vsReqKind2, 1), DaysB, PureGrade) ?? "ok"));
		});
		Do("a-pure-request-takes-only-pure-water", delegate
		{
			string text = JudgeAtGrade(WaterHelper.FillWithBaseWater, PureGrade, out var what);
			string text2 = JudgeAtGrade(delegate(GameItem i)
			{
				VersusRequests.FillAtGrade(i, PureGrade);
			}, PureGrade, out var what2);
			pureJudged = text != null && text2 == null;
			return "basewater (" + what + "): " + (text ?? "fills") + "; pure (" + what2 + "): " + (text2 ?? "fills");
		});
		Check("the-pure-request-judged-each-bottle", () => pureJudged, () => Qx);
		Check("empty-is-priced-below-basewater", delegate
		{
			VsReqKind vsReqKind = VersusRequests.KindOf(Water, 0);
			VsReqKind vsReqKind2 = VersusRequests.KindOf(Water, VersusRequests.EmptyGrade);
			return vsReqKind != null && vsReqKind2 != null && vsReqKind2.Allowed && vsReqKind2.Value > 0 && vsReqKind2.Value < vsReqKind.Value && VersusRequests.LocalRefusal(Water, 1, VersusRequests.MinOffer(vsReqKind2, 1), DaysB, VersusRequests.EmptyGrade) == null;
		}, () => "basewater " + VersusRequests.KindOf(Water, 0)?.Value + "; empty '" + VersusRequests.KindOf(Water, VersusRequests.EmptyGrade)?.Name + "' " + VersusRequests.KindOf(Water, VersusRequests.EmptyGrade)?.Value);
		Do("an-empty-request-takes-only-empty-bottles", delegate
		{
			string text = JudgeAtGrade(null, VersusRequests.EmptyGrade, out var what);
			string text2 = JudgeAtGrade(WaterHelper.FillWithBaseWater, VersusRequests.EmptyGrade, out var what2);
			GameItem gameItem = VersusRequests.BrokerItem(Water, VersusRequests.EmptyGrade);
			string text3;
			try
			{
				text3 = (gameItem == null) ? "no item" : VersusRequests.NotFullOfWater(gameItem, VersusRequests.EmptyGrade);
			}
			finally
			{
				gameItem?.Destroy();
			}
			emptyJudged = text == null && text2 != null && text3 == null;
			return "empty (" + what + "): " + (text ?? "fills") + "; full (" + what2 + "): " + (text2 ?? "fills") + "; the broker's empty: " + (text3 ?? "fills");
		});
		Check("the-empty-request-judged-each-bottle", () => emptyJudged, () => Qx);
		Check("a-printer-chip-is-refused-while-nobody-supplies-the-gunsmith's-trade", delegate
		{
			string text = VersusRequests.TradeRefusal(Chip);
			return VersusRequests.TradeOf(Chip) == "GUNSMITH" && (VersusRequests.TradeHeld("GUNSMITH") ? (text == null) : (text != null && text.Contains(TradeName(Chip)) && (VersusRequests.KindOf(Chip)?.Allowed != true || VersusRequests.LocalRefusal(Chip, 1, VersusRequests.MinOffer(VersusRequests.KindOf(Chip), 1), DaysB) == text)));
		}, () => Chip + ": trade " + VersusRequests.TradeOf(Chip) + ", held " + VersusRequests.TradeHeld("GUNSMITH") + ", refusal " + (VersusRequests.TradeRefusal(Chip) ?? "none") + "; " + Qx);
		Do("two-toilet-paper-in-our-shop", delegate
		{
			string text = "";
			for (int i = 0; i < CountA; i++)
			{
				GameItem gameItem = ItemSpawner.Spawn(WantedA);
				if (gameItem == null)
				{
					return "the game made no " + WantedA;
				}
				GeneralHelper.SetItemOwned(gameItem, true);
				GraphUtils.EmporiumTryAdd(gameItem);
				text += (gameItem.parentInventory != null) ? " in" : " did not fit";
			}
			offerA = OfferAt(WantedA, CountA, PercentA);
			return WantedA + ":" + text + "; owned " + Owned(WantedA) + "; the offer should be " + offerA;
		});
		Check("enough-to-fill-and-an-offer-to-expect", () => Owned(WantedA) >= CountA && offerA > 0, () => "owned " + Owned(WantedA) + ", offer " + offerA);
		WaitFor("the-player's-request-is-on-our-own-pc-board", 180f, () => A != null, () => Board() + "; " + Qx);
		Check("a-storerequest-naming-the-player", delegate
		{
			StoreRequest a = A;
			return a != null && DayNightBotBase.Ps.storeRequests.Contains(a) && Rival != null && a.requesterName == Rival.name && a.requiredItemCount == CountA && a.creditReward == offerA && a.duration == DaysA && a.reputationReward == 0;
		}, () => Board() + "; rival " + Rival?.name + ", offer expected " + offerA);
		WaitFor("the-second-request-is-there-too", 60f, () => B != null && B.duration == DaysB, () => Board());
		Check("we-can-fill-the-first", () => A.CanFillRequest(), () => "owned " + Owned(WantedA) + "; " + Board());
		Do("fill-it-with-the-game's-card-button", delegate
		{
			cashBefore = DayNightBotBase.Ps.playerCash;
			ownedBefore = Owned(WantedA);
			PCUIManager.Instance.OpenUI();
			StoreRequest a = A;
			StoreRequestElement storeRequestElement = PCUIManager.Instance.gridLayout.GetComponentsInChildren<StoreRequestElement>(true).FirstOrDefault((StoreRequestElement e) => e.storeRequest == a);
			if (storeRequestElement == null)
			{
				return "no card for " + a.id + " on the board; post card " + VersusRequests.PostCardShown;
			}
			if (!storeRequestElement.acceptButton.interactable)
			{
				return "the card's button is off";
			}
			storeRequestElement.acceptButton.onClick.Invoke();
			return "pressed; cash " + cashBefore + " -> " + DayNightBotBase.Ps.playerCash + ", owned " + ownedBefore + " -> " + Owned(WantedA);
		});
		Check("paid-the-offer-and-the-goods-are-gone", () => DayNightBotBase.Ps.playerCash == cashBefore + offerA && Owned(WantedA) == ownedBefore - CountA && A == null, () => "cash " + DayNightBotBase.Ps.playerCash + " (before " + cashBefore + ", offer " + offerA + "), owned " + Owned(WantedA) + " (before " + ownedBefore + "); " + Board());
		Check("the-board-had-our-post-card", () => VersusRequests.PostCardShown, () => Qx);
		WaitFor("the-host-took-our-fill", 30f, () => VersusRequests.Filled == 1 && VersusRequests.HostFilled == 1 && VersusRequests.FilledCash == offerA, () => Qx);
		Check("the-run-records-it-filled", () => HostRecord.Contains("\"state\": \"filled\""), () => HostFile);
		Do("close-the-pc", delegate
		{
			PCUIManager.Instance.HideUI();
			return "closed";
		});
		WaitFor("the-items-went-to-the-player", 60f, () => HostRecord.Contains("\"done\": true"), () => HostFile);
		WaitFor("the-player-ordered-twice-from-the-broker", 180f, () => VersusRequests.HostBrokered == 2, () => Qx);
		Check("the-broker's-orders-are-not-on-our-board", () => !VersusRequests.OnBoard().Any((StoreRequest r) => r.requiredItem == Brokered) && !VersusRequests.Open.Any((MsgVsReqEntry e) => e.item == Brokered) && HostRecord.Contains("\"broker\": true") && HostRecord.Contains("\"state\": \"ordered\""), () => Board() + "; " + Qx);
		Check("we-refuse-a-trade-nobody-has-too", delegate
		{
			string text = Locked();
			string text2 = VersusRequests.TradeRefusal(text);
			return text != null && text2 != null && text2.Contains(TradeName(text)) && VersusRequests.LocalBrokerRefusal(text, 1) == text2;
		}, () => "kind " + Locked() + " (" + TradeName(Locked()) + "): " + VersusRequests.TradeRefusal(Locked()) + "; " + Qx);
		WaitFor("we-refused-the-player's-request-for-it", 120f, () => VersusRequests.HostTradeRefused == 1 && VersusRequests.HostPosted == 2, () => Qx);
		CloseAndGoToBed("night1");
		WaitFor("the-second-expired-at-the-bedtime", 180f, () => VersusRequests.HostExpired == 1 && Versus.Rules.lobbyDay == 2, () => Qx);
		Check("the-run-records-it-expired", () => HostRecord.Contains("\"state\": \"expired\""), () => HostFile);
		WaitFor("gone-from-our-board-in-the-morning", 120f, () => DayNightBotBase.Day == 2 && B == null && VersusRequests.Open.Count == 0, () => Board() + "; " + Qx);
		Check("nothing-expired-twice", () => VersusRequests.HostExpired == 1 && VersusRequests.HostPosted == 2, () => Qx);
		WaitFor("the-broker's-goods-went-to-the-player", 120f, () => VersusRequests.HostBrokerSent == 2 && !HostRecord.Contains("\"state\": \"ordered\""), () => Qx);
		Check("the-broker-orders-were-never-on-our-board", () => !VersusRequests.OnBoard().Any((StoreRequest r) => r.requiredItem == Brokered) && VersusRequests.HostBrokered == 2, () => Board() + "; " + Qx);
	}
}

public sealed class VersusRequestB : VersusRequestBase
{
	public override string Name => "vs-qb";

	public override float TimeoutSeconds => 900f;

	private int cash0;

	private int offerA;

	private int taxA;

	private int offerB;

	private int taxB;

	private int counterBefore;

	private int brokerA;

	private int brokerB;

	private int brokerCounter;

	private int waitingAfterLoad;

	private int placedAfterLoad;

	private string searched;

	private string locked;

	private int refused0;

	private readonly HashSet<string> mineSeen = new HashSet<string>();

	private int MineSeen()
	{
		foreach (MsgVsReqEntry item in VersusRequests.Mine)
		{
			mineSeen.Add(item.id);
		}
		return mineSeen.Count;
	}

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		UnlockRequests();
		Do("open-the-pc", delegate
		{
			counterBefore = OnCounter(WantedA);
			PCUIManager.Instance.OpenUI();
			return "post card " + VersusRequests.PostCardShown + "; counter has " + counterBefore + " " + WantedA;
		});
		Check("the-board-has-the-post-card", () => VersusRequests.PostCardShown, () => Qx);
		Do("press-post", delegate
		{
			VersusRequests.PressPostCard();
			return Qx;
		});
		WaitFor("the-posting-window-is-up", 15f, () => ProbablyTogether.UI.VersusRequestWindow.IsOpen && !PCUIManager.Instance.panel.activeSelf, () => Qx);
		Do("two-toilet-paper-at-150-percent-for-3-days", delegate
		{
			ProbablyTogether.UI.VersusRequestWindow.Choose(WantedA);
			ProbablyTogether.UI.VersusRequestWindow.SetCount(CountA);
			ProbablyTogether.UI.VersusRequestWindow.SetPercent(PercentA);
			ProbablyTogether.UI.VersusRequestWindow.SetDays(DaysA);
			offerA = ProbablyTogether.UI.VersusRequestWindow.Offer;
			taxA = ProbablyTogether.UI.VersusRequestWindow.Tax;
			cash0 = DayNightBotBase.Ps.playerCash;
			return (ProbablyTogether.UI.VersusRequestWindow.Confirm() ?? "sent") + "; offer " + offerA + ", tax " + taxA;
		});
		Check("the-terms-are-the-rules'", delegate
		{
			VsReqKind vsReqKind = VersusRequests.KindOf(WantedA);
			return vsReqKind != null && offerA == OfferAt(WantedA, CountA, PercentA) && offerA <= vsReqKind.Value * CountA * 175 / 100 && offerA >= vsReqKind.Value * CountA * 25 / 100 && taxA == Math.Max(10, (int)Math.Round((double)offerA * 0.05 * (double)DaysA, MidpointRounding.AwayFromZero));
		}, () => "value " + VersusRequests.KindOf(WantedA)?.Value + ", offer " + offerA + ", tax " + taxA);
		Check("paid-the-tax-and-the-held-offer", () => DayNightBotBase.Ps.playerCash == cash0 - offerA - taxA, () => "cash " + DayNightBotBase.Ps.playerCash + " (was " + cash0 + ")");
		WaitFor("the-host-took-it", 30f, () => MineSeen() >= 1 && VersusRequests.Posted == 1 && VersusRequests.TaxPaid == taxA, () => Qx);
		Do("close-the-window-and-post-one-processed-meat-for-1-day", delegate
		{
			ProbablyTogether.UI.VersusRequestWindow.Close();
			offerB = OfferAt(WantedB, 1, 100);
			taxB = VersusRequests.Tax(offerB, DaysB);
			cash0 = DayNightBotBase.Ps.playerCash;
			return (VersusRequests.Post(WantedB, 1, offerB, DaysB) ?? "sent") + "; offer " + offerB + ", tax " + taxB;
		});
		Check("paid-again", () => offerB > 0 && taxB >= 10 && DayNightBotBase.Ps.playerCash == cash0 - offerB - taxB, () => "cash " + DayNightBotBase.Ps.playerCash + " (was " + cash0 + "), offer " + offerB + ", tax " + taxB);
		WaitFor("the-host-took-the-second", 30f, () => MineSeen() >= 0 && VersusRequests.Posted == 2 && VersusRequests.TaxPaid == taxA + taxB, () => Qx);
		// The host may fill the first as soon as the second is listed: count each of ours seen on the list.
		WaitFor("both-on-the-run's-list", 30f, () => MineSeen() == 2, () => Qx);
		Check("our-own-requests-are-not-on-our-board", () => VersusRequests.OnBoard().Count == 0, () => Board());
		Do("order-two-energy-drinks-from-the-broker", delegate
		{
			ProbablyTogether.UI.VersusRequestWindow.Open();
			ProbablyTogether.UI.VersusRequestWindow.Choose(Brokered);
			ProbablyTogether.UI.VersusRequestWindow.SetBroker(true);
			ProbablyTogether.UI.VersusRequestWindow.SetCount(BrokerCountA);
			brokerA = ProbablyTogether.UI.VersusRequestWindow.BrokerPrice;
			cash0 = DayNightBotBase.Ps.playerCash;
			return (ProbablyTogether.UI.VersusRequestWindow.Confirm() ?? "sent") + "; price " + brokerA + ", value " + VersusRequests.KindOf(Brokered)?.Value;
		});
		Check("the-broker-charged-250-percent", () => brokerA > 0 && brokerA == BrokerAt(Brokered, BrokerCountA, 250) && DayNightBotBase.Ps.playerCash == cash0 - brokerA, () => "price " + brokerA + " (expected " + BrokerAt(Brokered, BrokerCountA, 250) + "), cash " + DayNightBotBase.Ps.playerCash + " (was " + cash0 + ")");
		WaitFor("the-broker-took-it", 30f, () => VersusRequests.BrokerOrdered == 1, () => Qx);
		Do("order-one-more-the-same-week", delegate
		{
			ProbablyTogether.UI.VersusRequestWindow.SetCount(BrokerCountB);
			brokerB = ProbablyTogether.UI.VersusRequestWindow.BrokerPrice;
			cash0 = DayNightBotBase.Ps.playerCash;
			return (ProbablyTogether.UI.VersusRequestWindow.Confirm() ?? "sent") + "; price " + brokerB;
		});
		Check("the-broker-charged-300-percent-the-second-time", () => brokerB > 0 && brokerB == BrokerAt(Brokered, BrokerCountB, 300) && DayNightBotBase.Ps.playerCash == cash0 - brokerB, () => "price " + brokerB + " (expected " + BrokerAt(Brokered, BrokerCountB, 300) + "), cash " + DayNightBotBase.Ps.playerCash + " (was " + cash0 + ")");
		WaitFor("the-broker-took-the-second", 30f, () => VersusRequests.BrokerOrdered == 2 && VersusRequests.BrokerPaid == brokerA + brokerB && VersusRequests.BrokerUses == 2, () => Qx);
		Check("broker-orders-are-not-requests", () => MineSeen() == 2 && VersusRequests.Mine.All((MsgVsReqEntry e) => e.item != Brokered) && VersusRequests.Posted == 2 && VersusRequests.OnBoard().Count == 0 && !VersusRequests.Open.Any((MsgVsReqEntry e) => e.item == Brokered), () => Board() + "; " + Qx);
		Do("list-every-item-kind", delegate
		{
			VersusRequests.BuildCatalog();
			return VersusRequests.CatalogCount + " kind(s), done " + VersusRequests.CatalogDone + ", " + VersusRequests.CatalogSkipped + " could not be made";
		});
		Check("every-kind-is-listed", () => VersusRequests.CatalogDone && VersusRequests.CatalogCount > 100, () => Qx);
		Do("search-for-an-item-in-neither-list", delegate
		{
			HashSet<string> hashSet = new HashSet<string>(VersusRequests.ShopKinds(12).Select((VsReqKind k) => k.Id).Concat(VersusRequests.StationKinds));
			searched = Searched.FirstOrDefault((string id) => !hashSet.Contains(id) && VersusRequests.KindOf(id) != null && VersusRequests.KindOf(id).Allowed);
			string text = (searched == null) ? "" : VersusRequests.KindOf(searched).Name;
			ProbablyTogether.UI.VersusRequestWindow.SetSearch(text);
			return searched + " as '" + text + "': shown " + string.Join(", ", ProbablyTogether.UI.VersusRequestWindow.Shown);
		});
		Check("the-search-shows-it", () => searched != null && ProbablyTogether.UI.VersusRequestWindow.Shown.Contains(searched) && ProbablyTogether.UI.VersusRequestWindow.Shown.Count <= ProbablyTogether.UI.VersusRequestWindow.MaxFound && !VersusRequests.ShopKinds(12).Any((VsReqKind k) => k.Id == searched) && Array.IndexOf(VersusRequests.StationKinds, searched) < 0, () => searched + ": shown " + string.Join(", ", ProbablyTogether.UI.VersusRequestWindow.Shown));
		Do("search-for-a-kind-of-a-trade-nobody-has", delegate
		{
			locked = Locked();
			string text = (locked == null) ? "" : VersusRequests.KindOf(locked).Name;
			ProbablyTogether.UI.VersusRequestWindow.SetSearch(text);
			ProbablyTogether.UI.VersusRequestWindow.Choose(locked);
			return locked + " (" + TradeName(locked) + ") as '" + text + "': shown " + string.Join(", ", ProbablyTogether.UI.VersusRequestWindow.Shown) + "; window says " + ProbablyTogether.UI.VersusRequestWindow.Refusal;
		});
		Check("the-window-refuses-it-naming-the-trade", delegate
		{
			string refusal = ProbablyTogether.UI.VersusRequestWindow.Refusal;
			string text = VersusRequests.TradeRefusal(locked);
			VsReqKind vsReqKind = VersusRequests.KindOf(locked);
			return locked != null && ProbablyTogether.UI.VersusRequestWindow.Shown.Contains(locked) && text != null && TradeName(locked).Length > 0 && text.Contains(TradeName(locked)) && refusal == text && VersusRequests.LocalBrokerRefusal(locked, 1) == text && VersusRequests.LocalRefusal(locked, 1, VersusRequests.MinOffer(vsReqKind, 1), DaysB) == text;
		}, () => locked + " (" + TradeName(locked) + "): window says " + ProbablyTogether.UI.VersusRequestWindow.Refusal + "; " + Qx);
		Do("send-it-to-the-host-past-our-checks", delegate
		{
			cash0 = DayNightBotBase.Ps.playerCash;
			refused0 = VersusRequests.Refused;
			VersusRequests.PostUnchecked(locked, 1, VersusRequests.MinOffer(VersusRequests.KindOf(locked), 1), DaysB);
			return "cash " + cash0 + " -> " + DayNightBotBase.Ps.playerCash;
		});
		WaitFor("the-host-refused-it-naming-the-trade", 30f, () => VersusRequests.Refused == refused0 + 1 && VersusRequests.LastAnswer.Contains(TradeName(locked)) && DayNightBotBase.Ps.playerCash == cash0, () => "cash " + DayNightBotBase.Ps.playerCash + " (was " + cash0 + "); " + Qx);
		Check("still-two-requests", () => MineSeen() == 2 && VersusRequests.Posted == 2 && VersusRequests.MyOpen == VersusRequests.Mine.Count(), () => Qx);
		Do("clear-the-search", delegate
		{
			ProbablyTogether.UI.VersusRequestWindow.SetSearch("");
			return "shown " + string.Join(", ", ProbablyTogether.UI.VersusRequestWindow.Shown);
		});
		Check("the-two-lists-are-back", delegate
		{
			List<VsReqKind> list = VersusRequests.ShopKinds(12);
			HashSet<string> hashSet = new HashSet<string>(list.Concat(VersusRequests.StationKindList(list, 12)).Select((VsReqKind k) => k.Id));
			return hashSet.SetEquals(ProbablyTogether.UI.VersusRequestWindow.Shown);
		}, () => "shown " + string.Join(", ", ProbablyTogether.UI.VersusRequestWindow.Shown));
		Do("close-the-window", delegate
		{
			ProbablyTogether.UI.VersusRequestWindow.Close();
			return "closed";
		});
		Do("open-the-shop", delegate
		{
			PCUIManager.Instance.HideUI();
			if ((int)DayNightBotBase.Ps.storeState == 2)
			{
				StoreShutterButton.Instance.OpenShutter();
			}
			DayNightBotBase.Ps.storeClientManager?.clientStack?.Clear();
			return "state " + DayNightBotBase.State;
		});
		WaitFor("open", 20f, () => DayNightBotBase.State == "OPEN", () => Where);
		WaitFor("the-rival-filled-the-first", 240f, () => VersusRequests.Delivered == CountA, () => Qx);
		Check("the-toilet-paper-is-on-our-counter", () => VersusRequests.Waiting == 0 && OnCounter(WantedA) >= counterBefore + CountA, () => "counter has " + OnCounter(WantedA) + " " + WantedA + " (before " + counterBefore + "); " + Qx);
		Check("only-the-second-is-still-open", () => VersusRequests.Mine.Count() == 1 && VersusRequests.Mine.First().item == WantedB, () => Qx);
		CloseAndGoToBed("night1");
		WaitFor("the-second-expired-with-its-offer-back", 180f, () => VersusRequests.Expired == 1, () => Qx);
		Check("the-offer-back-not-the-tax", () => VersusRequests.Refunded == offerB && VersusRequests.TaxPaid == taxA + taxB && VersusRequests.Posted == 2, () => "refunded " + VersusRequests.Refunded + " (offer " + offerB + ", tax " + taxB + "); " + Qx);
		WaitFor("none-of-ours-open", 60f, () => !VersusRequests.Mine.Any(), () => Qx);
		WaitFor("the-night-ran", 120f, () => Versus.NightsRun == 1 && DayNightBotBase.Day == 2, () => Where);
		WaitFor("the-broker's-goods-wait-for-the-opening", 120f, () => VersusRequests.Waiting == BrokerCountA + BrokerCountB && VersusRequests.BrokerDelivered == 0, () => Qx);
		Do("open-the-shop-on-day-2", delegate
		{
			brokerCounter = OnCounter(Brokered);
			PCUIManager.Instance.HideUI();
			if ((int)DayNightBotBase.Ps.storeState == 2)
			{
				StoreShutterButton.Instance.OpenShutter();
			}
			DayNightBotBase.Ps.storeClientManager?.clientStack?.Clear();
			return "state " + DayNightBotBase.State + "; counter has " + brokerCounter + " " + Brokered;
		});
		WaitFor("open-on-day-2", 20f, () => DayNightBotBase.State == "OPEN", () => Where);
		WaitFor("the-broker's-goods-arrived", 60f, () => VersusRequests.BrokerDelivered == BrokerCountA + BrokerCountB && VersusRequests.Waiting == 0, () => Qx);
		Check("on-our-counter-owned-not-stolen", delegate
		{
			GameGridInventory frontInvinvElement = EmporiumEntry.Instance.frontInvinvElement;
			return OnCounter(Brokered) >= brokerCounter + BrokerCountA + BrokerCountB && !frontInvinvElement.childItems.Any((GameItem i) => i != null && i.identifier == Brokered && StolenHelper.IsStolenItem(i));
		}, () => "counter has " + OnCounter(Brokered) + " owned " + Brokered + " (before " + brokerCounter + "); " + Qx);
		// The game has not saved since the opening: a load of the shop now finds a save without the goods.
		Check("the-broker's-goods-are-placed-but-unsaved", () => VersusRequests.Placed == BrokerCountA + BrokerCountB && VersusRequests.Waiting == 0, () => Qx);
		// The shop stays open here, so the next tick places them again: what the load left is read in the same step.
		Do("the-game-loads-the-shop-from-before-the-opening", delegate
		{
			VersusRequests.ReloadForBots();
			waitingAfterLoad = VersusRequests.Waiting;
			placedAfterLoad = VersusRequests.Placed;
			return Qx;
		});
		Check("the-broker's-goods-wait-again", () => waitingAfterLoad == BrokerCountA + BrokerCountB && placedAfterLoad == 0, () => "after the load: waiting " + waitingAfterLoad + ", placed " + placedAfterLoad);
		WaitFor("the-broker's-goods-arrived-again", 30f, () => VersusRequests.BrokerDelivered == 2 * (BrokerCountA + BrokerCountB) && VersusRequests.Waiting == 0 && VersusRequests.Placed == BrokerCountA + BrokerCountB, () => Qx);
		Do("the-game-saves-with-the-goods", delegate
		{
			VersusUnsaved.SaveStarting();
			VersusUnsaved.SaveDone();
			return Qx;
		});
		Check("the-save-holds-them", () => VersusRequests.Placed == 0 && VersusRequests.Waiting == 0, () => Qx);
		Do("the-game-loads-that-save", delegate
		{
			VersusRequests.ReloadForBots();
			return Qx;
		});
		Check("nothing-comes-twice", () => VersusRequests.Placed == 0 && VersusRequests.Waiting == 0 && VersusRequests.BrokerDelivered == 2 * (BrokerCountA + BrokerCountB), () => Qx);
	}
}
