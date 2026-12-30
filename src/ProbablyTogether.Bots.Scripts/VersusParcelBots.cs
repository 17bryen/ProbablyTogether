using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Versus parcel service: the player first calls the courier with nothing on the counter, says the goods are out, and the
/// courier leaves calling it off, with no fee. The player hires again the same day and sends the host a parcel of three
/// goods on day 1 (a toilet paper at 120% of its value, a stolen processed meat and a sealed medical crate at their value): the courier waits on his
/// question, the window opens on the answer, closing it brings the question back, and the courier takes all three and the fee. After the night the
/// host's courier is first in line and offers them at those prices; the host buys the toilet paper with the game's own
/// purchase and sends the courier off, and the player is paid its asking price. The meat is back on the player's counter,
/// still hot, at the opening of day 3, with the crate, still sealed and holding what it held.
public abstract class VersusParcelBase : VersusEffectsBase
{
	protected const string ItemA = "toilet_paper";

	protected const int PercentA = 120;

	protected const string ItemB = "processed_meat";

	protected const int HeatB = 40;

	protected const string ItemC = "med_box";

	/// What a crate holds, by kind.
	protected static string Contents(GameItem crate)
	{
		return (crate == null) ? "no crate" : string.Join(",", GraphUtils.FindAllChildrenType<GameItem>(crate).Select((GameItem i) => i.identifier).OrderBy((string i) => i, StringComparer.Ordinal));
	}

	protected static string Px => VersusParcels.Describe() + "; window " + ProbablyTogether.UI.VersusParcelWindow.IsOpen + " (opened " + ProbablyTogether.UI.VersusParcelWindow.Opened + ", picks " + ProbablyTogether.UI.VersusParcelWindow.Picks.Count + "), courier " + (VersusParcels.LastCourier?.identifier ?? "-") + " in queue " + InQueue(VersusParcels.LastCourier) + " at " + QueueIndex(VersusParcels.LastCourier) + ", at the counter " + AtCounter() + ", cash " + (BotProbes.InShop ? DayNightBotBase.Ps.playerCash : 0) + ", fixer '" + VersusFixer.LastAnswer + "'; " + Where;

	protected static bool InQueue(StoreClient c)
	{
		return c != null && (DayNightBotBase.Ps?.storeClientManager?.clientStack?.Contains(c) ?? false);
	}

	protected static int QueueIndex(StoreClient c)
	{
		return (c == null || !BotProbes.InShop) ? (-1) : (DayNightBotBase.Ps.storeClientManager?.clientStack?.IndexOf(c) ?? (-1));
	}

	protected static string AtCounter()
	{
		StoreClientInstance currentClientInstance = BotProbes.InShop ? DayNightBotBase.Ps.currentClientInstance : null;
		return ((currentClientInstance == null) ? null : currentClientInstance.GetClientBlueprint()?.identifier) ?? "nobody";
	}

	protected static Dialogue LastLine(StoreClient c)
	{
		Dialogue dialogue = c?.mainDialogue;
		while (dialogue != null && dialogue.nextDialogue != null)
		{
			dialogue = dialogue.nextDialogue;
		}
		return dialogue;
	}

	/// Calls the courier (alone in line) to the counter and lets it finish its talk.
	protected void ServeCourier(string what, Func<bool> after)
	{
		CallCourier(what);
		Do("the-courier's-talk-ends-" + what, delegate
		{
			Dialogue dialogue = LastLine(VersusParcels.LastCourier);
			if (dialogue == null)
			{
				return "no last line";
			}
			dialogue.ExecuteEndAction();
			return Px;
		});
		WaitFor("after-the-talk-" + what, 15f, after, () => Px);
	}

	/// Calls the courier (alone in line) to the counter, where it starts its talk.
	protected void CallCourier(string what)
	{
		Do("only-the-courier-in-line-" + what, delegate
		{
			StoreClient c = VersusParcels.LastCourier;
			DayNightBotBase.Ps.storeClientManager.clientStack.RemoveAll((StoreClient x) => x != c);
			if (DayNightBotBase.Ps.currentClientInstance != null && DayNightBotBase.Ps.currentClientInstance.GetClientBlueprint() != c)
			{
				DayNightBotBase.Ps.DismissCurrentClient(callNextWhenPossible: false);
			}
			return Px;
		});
		WaitFor("nobody-at-the-counter-" + what, 20f, () => DayNightBotBase.Ps.currentClientInstance == null, () => Px);
		Do("ring-the-bell-" + what, delegate
		{
			DayNightBotBase.Ps.TryCallNextClient();
			return Px;
		});
		WaitFor("the-courier-is-at-the-counter-" + what, 30f, () => DayNightBotBase.Ps.currentClientInstance?.GetClientBlueprint() == VersusParcels.LastCourier && VersusParcels.LastCourier.isMainDialogueStarted, () => Px);
	}

	protected static GameItem OnCounter(string kind, bool owned)
	{
		GameGridInventory gameGridInventory = (EmporiumEntry.Instance == null) ? null : EmporiumEntry.Instance.frontInvinvElement;
		return gameGridInventory?.childItems?.FirstOrDefault((GameItem i) => i != null && i.identifier == kind && GeneralHelper.IsItemOwned(i) == owned);
	}

	protected static string HostFile => Versus.RunFolder + "/parcels.json";

	protected static string HostRecord => File.Exists(HostFile) ? File.ReadAllText(HostFile) : "";
}

public sealed class VersusParcelHost : VersusParcelBase
{
	public override string Name => "vs-ph";

	public override float TimeoutSeconds => 900f;

	private int priceA;

	private int priceB;

	private int priceC;

	private int cashBefore;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		Check("four-days", () => Versus.Rules.days == 4 && Versus.Rules.mode == "days", () => "days " + Versus.Rules.days + ", mode " + Versus.Rules.mode);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		Do("past-our-first-days-and-open", delegate
		{
			StoreStation.Instance.dayCounter = 4;
			if ((int)DayNightBotBase.Ps.storeState == 2)
			{
				StoreShutterButton.Instance.OpenShutter();
			}
			return "day " + StoreStation.Instance.dayCounter + ", state " + DayNightBotBase.State;
		});
		WaitFor("open-day-1", 20f, () => DayNightBotBase.State == "OPEN", () => Where);
		WaitFor("the-courier-took-the-player's-parcel", 240f, () => VersusParcels.HostPicked == 1 && HostRecord.Contains("\"state\": \"picked\""), () => Px + "; " + HostFile);
		WaitFor("the-parcel-is-held-for-our-next-opening", 30f, () => VersusParcels.Incoming.Count == 1 && VersusParcels.Incoming[0].items.Count == 3 && VersusParcels.Incoming[0].queuedDay == 0, () => Px);
		Do("the-asking-prices", delegate
		{
			MsgVsParcelDeliver msgVsParcelDeliver = VersusParcels.Incoming[0];
			priceA = msgVsParcelDeliver.items.First((VsParcelItem i) => i.id == ItemA).price;
			priceB = msgVsParcelDeliver.items.First((VsParcelItem i) => i.id == ItemB).price;
			priceC = msgVsParcelDeliver.items.First((VsParcelItem i) => i.id == ItemC).price;
			return "from " + msgVsParcelDeliver.from + ": " + ItemA + " at " + priceA + ", " + ItemB + " at " + priceB + ", " + ItemC + " at " + priceC;
		});
		Check("named-for-the-sender-and-not-queued-today", () => VersusParcels.Incoming[0].from == Rival.name && QueueIndex(VersusParcels.LastCourier) < 0 && VersusParcels.ParcelsDelivered == 0, () => Px + "; rival " + Rival?.name);
		CloseAndGoToBed("day1");
		WaitFor("day-2", 180f, () => Versus.NightsRun == 1 && DayNightBotBase.State == "MORNING", () => Px);
		Do("open-day-2", delegate
		{
			StoreShutterButton.Instance.OpenShutter();
			return "state " + DayNightBotBase.State;
		});
		WaitFor("open-day-2", 20f, () => DayNightBotBase.State == "OPEN", () => Px);
		WaitFor("the-courier-is-first-in-line", 30f, () => VersusParcels.LastCourier?.identifier == VersusParcels.CourierId && QueueIndex(VersusParcels.LastCourier) == 0, () => Px);
		Check("a-seller-who-does-not-haggle", () => VersusParcels.LastCourier.clientIntent == StoreClient.ClientIntent.SELL && !VersusParcels.LastCourier.isBargainAvailable && VersusParcels.LastCourier.mainDialogue.text != null, () => Px);
		ServeCourier("day2", () => VersusParcels.ParcelsDelivered == 1);
		Check("both-on-our-counter-at-the-asking-prices", delegate
		{
			GameItem gameItem = OnCounter(ItemA, owned: false);
			GameItem gameItem2 = OnCounter(ItemB, owned: false);
			return gameItem != null && gameItem2 != null && gameItem.GetNegociatedValue() == priceA && gameItem2.GetNegociatedValue() == priceB;
		}, () => "on the counter: " + ItemA + " at " + OnCounter(ItemA, owned: false)?.GetNegociatedValue() + " (asking " + priceA + "), " + ItemB + " at " + OnCounter(ItemB, owned: false)?.GetNegociatedValue() + " (asking " + priceB + "); " + Px);
		Check("the-meat-is-still-hot", () => StolenHelper.IsStolenItem(OnCounter(ItemB, owned: false)) && StolenHelper.GetFoundChance(OnCounter(ItemB, owned: false)) == HeatB, () => "stolen " + StolenHelper.IsStolenItem(OnCounter(ItemB, owned: false)) + ", heat " + StolenHelper.GetFoundChance(OnCounter(ItemB, owned: false)));
		Check("the-crate-is-sealed-at-its-asking-price", delegate
		{
			GameItem gameItem = OnCounter(ItemC, owned: false);
			return gameItem != null && gameItem.GetTagReadonly("LOCK_STATUS").GetBool() && gameItem.contentWindow.isLocked && Contents(gameItem).Length > 0 && gameItem.GetNegociatedValue() == priceC;
		}, () => ItemC + " at " + OnCounter(ItemC, owned: false)?.GetNegociatedValue() + " (asking " + priceC + "), holds " + Contents(OnCounter(ItemC, owned: false)) + "; " + Px);
		Do("buy-the-toilet-paper", delegate
		{
			cashBefore = DayNightBotBase.Ps.playerCash;
			GameItem gameItem = OnCounter(ItemA, owned: false);
			DayNightBotBase.Ps.BuyItem(gameItem);
			return "cash " + cashBefore + " -> " + DayNightBotBase.Ps.playerCash + "; " + Px;
		});
		Check("paid-its-asking-price", () => DayNightBotBase.Ps.playerCash == cashBefore - priceA && VersusParcels.ItemsBought == 1 && VersusParcels.SpentOnParcels == priceA, () => "cash " + DayNightBotBase.Ps.playerCash + " (before " + cashBefore + ", asking " + priceA + "); " + Px);
		Do("send-the-courier-off", delegate
		{
			DayNightBotBase.Ps.DismissCurrentClient(callNextWhenPossible: false);
			return Px;
		});
		WaitFor("the-host-settled-it", 30f, () => VersusParcels.HostSettled == 1 && HostRecord.Contains("\"state\": \"settled\"") && VersusParcels.Incoming.Count == 0, () => Px + "; " + HostFile);
		Check("the-rest-left-with-the-courier", () => OnCounter(ItemB, owned: false) == null && OnCounter(ItemC, owned: false) == null && VersusParcels.Priced == 0, () => Px);
		CloseAndGoToBed("day2");
		WaitFor("day-3", 180f, () => Versus.NightsRun == 2 && DayNightBotBase.State == "MORNING", () => Px);
		Check("no-courier-again", () => VersusParcels.Incoming.Count == 0 && VersusParcels.ParcelsDelivered == 1, () => Px);
		CloseAndGoToBed("day3");
		WaitFor("day-4", 180f, () => Versus.NightsRun == 3, () => Px);
	}
}

public sealed class VersusParcelB : VersusParcelBase
{
	public override string Name => "vs-pb";

	public override float TimeoutSeconds => 900f;

	private GameItem goodsA;

	private GameItem goodsB;

	private GameItem goodsC;

	private string contentsC;

	private int priceA;

	private int priceB;

	private int priceC;

	private int fee;

	private int cash0;

	private int paid0;

	private string firstId;

	private readonly List<string> heard = new List<string>();

	private float lastPush;

	/// Plays the courier's talk through the game's dialogue, as a player does, taking the given answer at his question,
	/// until after holds; the courier's lines are kept in heard.
	private void Answer(string what, int choice, Func<bool> after)
	{
		Do("answer-begin-" + what, delegate
		{
			heard.Clear();
			lastPush = -100f;
			return Px;
		});
		Step("answer-" + what, 60f, delegate(BotStep st)
		{
			st.Detail = "heard '" + string.Join(" | ", heard) + "'; " + Px;
			if (after())
			{
				return StepStatus.Pass;
			}
			if (st.Elapsed - lastPush < 1.2f)
			{
				return StepStatus.Running;
			}
			lastPush = st.Elapsed;
			DialogUIManager instance = DialogUIManager.Instance;
			CounterChannel counter = DialogueSystem.Counter;
			Dialogue current = counter.Current;
			if (current == null)
			{
				return StepStatus.Running;
			}
			if (current.title != "PLAYER" && !string.IsNullOrEmpty(current.plainText) && heard.LastOrDefault() != current.plainText)
			{
				heard.Add(current.plainText);
			}
			if (counter.LineUnfinished)
			{
				instance.OnCurrentTextDisplayed();
			}
			else if (counter.IsChoiceNow)
			{
				if (current.IsChoiceEnabledAt(choice))
				{
					instance.SelectChoice(choice);
				}
			}
			else
			{
				// The line's end action runs before moving on, as the game's own skip does.
				current.ExecuteEndAction();
				instance.ContinueConversation();
			}
			return StepStatus.Running;
		});
	}

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		Check("in-the-fixer's-catalogue-with-no-standing", () => VersusFixer.Find(VersusParcels.Service) != null && VersusFixer.Find(VersusParcels.Service).trade && VersusFixer.Find(VersusParcels.Service).price == 0, () => Px);
		Do("cash", delegate
		{
			DayNightBotBase.Ps.playerCash = 5000;
			return Px;
		});
		WaitFor("the-rival-is-past-its-first-days", 120f, () => (Rival?.day ?? 0) >= 4, () => Px);
		Do("open-day-1", delegate
		{
			if ((int)DayNightBotBase.Ps.storeState == 2)
			{
				StoreShutterButton.Instance.OpenShutter();
			}
			return "state " + DayNightBotBase.State;
		});
		WaitFor("open-day-1", 20f, () => DayNightBotBase.State == "OPEN", () => Px);
		Do("an-empty-counter", delegate
		{
			DayNightBotBase.Ps.storeClientManager?.clientStack?.Clear();
			if (DayNightBotBase.Ps.currentClientInstance != null)
			{
				DayNightBotBase.Ps.DismissCurrentClient(callNextWhenPossible: false);
			}
			List<GameItem> list = VersusParcels.CounterGoods();
			foreach (GameItem item in list)
			{
				item.Destroy();
			}
			return "took " + list.Count + " off the counter";
		});
		Check("nothing-on-the-counter-can-go", () => VersusParcels.CounterGoods().Count == 0, () => Px);
		Do("hire-with-nothing-to-send", delegate
		{
			cash0 = DayNightBotBase.Ps.playerCash;
			return VersusFixer.Hire(VersusParcels.Service, Rival.player) ?? "sent";
		});
		WaitFor("the-fixer-took-it", 30f, () => VersusParcels.ParcelsHired == 1 && VersusFixer.LastAnswer == "ok", () => Px);
		Check("nothing-paid-at-the-hire", () => DayNightBotBase.Ps.playerCash == cash0, () => Px);
		WaitFor("a-courier-comes-at-once", 30f, () => VersusParcels.Pickups.Count == 1 && VersusParcels.LastCourier?.identifier == VersusParcels.PickupId && QueueIndex(VersusParcels.LastCourier) == 0, () => Px);
		Check("named-courier", () => VersusParcels.LastCourier.displayName == ProbablyTogether.UI.Lang.Tr("Courier"), () => VersusParcels.LastCourier.displayName);
		Do("the-first-parcel", delegate
		{
			firstId = VersusParcels.Pickups[0].id;
			return firstId;
		});
		CallCourier("empty");
		Answer("empty", VersusParcels.ChoiceTheseItems, () => VersusParcels.Declined == 1 && VersusParcels.Pickups.Count == 0 && AtCounter() == "nobody");
		Check("the-courier-will-not-have-his-time-wasted", () => VersusParcels.EmptyLines.Contains(ProbablyTogether.UI.Lang.Tr("What? Why'd you call if you have nothing to deliver?")) && VersusParcels.EmptyLines.Contains(ProbablyTogether.UI.Lang.Tr("Don't waste my time again.")) && VersusParcels.EmptyCalls == 1, () => "said '" + VersusParcels.EmptyLines + "', heard '" + string.Join(" | ", heard) + "'; " + Px);
		Check("no-fee-and-no-window", () => DayNightBotBase.Ps.playerCash == cash0 && VersusParcels.FeesPaid == 0 && ProbablyTogether.UI.VersusParcelWindow.Opened == 0 && !ProbablyTogether.UI.VersusParcelWindow.IsOpen, () => "cash " + DayNightBotBase.Ps.playerCash + " (was " + cash0 + "); " + Px);
		Check("the-rival-is-free-again-today", () => VersusFixer.LocalRefusal(VersusFixer.Find(VersusParcels.Service), Rival) == null, () => VersusFixer.LocalRefusal(VersusFixer.Find(VersusParcels.Service), Rival) + "; " + Px);
		Do("three-goods-on-our-counter", delegate
		{
			DayNightBotBase.Ps.storeClientManager?.clientStack?.Clear();
			if (DayNightBotBase.Ps.currentClientInstance != null)
			{
				DayNightBotBase.Ps.DismissCurrentClient(callNextWhenPossible: false);
			}
			DayNightBotBase.Ps.isStolenItemIntroduced = true;
			goodsA = ItemSpawner.Spawn(ItemA);
			goodsB = ItemSpawner.Spawn(ItemB);
			if (goodsA == null || goodsB == null)
			{
				return "the game made no " + ItemA + " or " + ItemB;
			}
			bool flag = DayNightBotBase.Ps.TryAddDirectSellingItemToTable(goodsA, isOwend: true, isStolen: false, ignorePerk: true);
			bool flag2 = DayNightBotBase.Ps.TryAddDirectSellingItemToTable(goodsB, isOwend: true, isStolen: true, ignorePerk: true, forcedHeat: HeatB);
			StolenHelper.SetHeat(goodsB, HeatB);
			// A crate's contents are rolled, and may be none.
			goodsC = PreBuiltItemHelper.LootCrateMedical();
			for (int i = 0; i < 50 && Contents(goodsC).Length == 0; i++)
			{
				goodsC.Destroy();
				goodsC = PreBuiltItemHelper.LootCrateMedical();
			}
			contentsC = Contents(goodsC);
			bool flag3 = DayNightBotBase.Ps.TryAddDirectSellingItemToTable(goodsC, isOwend: true, isStolen: false, ignorePerk: true);
			priceC = VersusParcels.ValueOf(goodsC);
			int value = VersusParcels.ValueOf(goodsA);
			priceA = Math.Max(VersusParcels.MinPrice(value), Math.Min(VersusParcels.MaxPrice(value), (int)Math.Round((double)value * (double)PercentA / 100.0, MidpointRounding.AwayFromZero)));
			priceB = VersusParcels.ValueOf(goodsB);
			return ItemA + " " + flag + " (worth " + value + ", asking " + priceA + "), " + ItemB + " " + flag2 + " (worth " + priceB + ", hot " + StolenHelper.GetFoundChance(goodsB) + "), " + ItemC + " " + flag3 + " (worth " + priceC + ", holds " + contentsC + ")";
		});
		Check("all-three-can-go", () => VersusParcels.CounterGoods().Contains(goodsC) && priceC > 0 && contentsC.Length > 0 && VersusParcels.CounterGoods().Contains(goodsA) && VersusParcels.CounterGoods().Contains(goodsB) && priceA > 0 && priceB > 0 && StolenHelper.IsStolenItem(goodsB), () => Px);
		Do("hire-the-parcel-service", delegate
		{
			cash0 = DayNightBotBase.Ps.playerCash;
			return VersusFixer.Hire(VersusParcels.Service, Rival.player) ?? "sent";
		});
		WaitFor("the-fixer-took-it-again", 30f, () => VersusParcels.ParcelsHired == 2 && VersusFixer.LastAnswer == "ok", () => Px);
		Check("nothing-paid-at-the-second-hire", () => DayNightBotBase.Ps.playerCash == cash0, () => Px);
		Check("one-parcel-a-day-to-a-rival", () => VersusFixer.LocalRefusal(VersusFixer.Find(VersusParcels.Service), Rival) != null, () => Px);
		WaitFor("a-second-courier-comes-at-once", 30f, () => VersusParcels.Pickups.Count == 1 && VersusParcels.Pickups[0].id != firstId && VersusParcels.LastCourier?.identifier == VersusParcels.PickupId && QueueIndex(VersusParcels.LastCourier) == 0, () => Px);
		CallCourier("pickup");
		Answer("pickup", VersusParcels.ChoiceTheseItems, () => ProbablyTogether.UI.VersusParcelWindow.IsOpen && ProbablyTogether.UI.VersusParcelWindow.Parcel == VersusParcels.Pickups[0].id);
		Do("close-the-window-unsent", delegate
		{
			ProbablyTogether.UI.VersusParcelWindow.Close();
			return Px;
		});
		WaitFor("the-courier-asks-again", 15f, () => !ProbablyTogether.UI.VersusParcelWindow.IsOpen && AtCounter() == VersusParcels.PickupId && VersusParcels.Pickups.Count == 1 && VersusParcels.Declined == 1 && DialogueSystem.Counter.Current != null && DialogueSystem.Counter.Current.choices.Count == 2, () => Px);
		Answer("again", VersusParcels.ChoiceTheseItems, () => ProbablyTogether.UI.VersusParcelWindow.IsOpen && ProbablyTogether.UI.VersusParcelWindow.Parcel == VersusParcels.Pickups[0].id);
		Do("hand-over-all-with-prices", delegate
		{
			ProbablyTogether.UI.VersusParcelWindow.Toggle(goodsA);
			ProbablyTogether.UI.VersusParcelWindow.SetPercent(goodsA, PercentA);
			ProbablyTogether.UI.VersusParcelWindow.Toggle(goodsB);
			ProbablyTogether.UI.VersusParcelWindow.Toggle(goodsC);
			fee = ProbablyTogether.UI.VersusParcelWindow.Fee;
			cash0 = DayNightBotBase.Ps.playerCash;
			int num = ProbablyTogether.UI.VersusParcelWindow.PriceOf(goodsA);
			int num2 = ProbablyTogether.UI.VersusParcelWindow.PriceOf(goodsB);
			return (ProbablyTogether.UI.VersusParcelWindow.Confirm() ?? "sent") + "; prices " + num + " and " + num2 + ", fee " + fee;
		});
		Check("the-fee-is-15-percent-at-least-50", () => fee == Math.Max(50, (int)Math.Round((double)(priceA + priceB + priceC) * 0.15, MidpointRounding.AwayFromZero)) && DayNightBotBase.Ps.playerCash == cash0 - fee, () => "fee " + fee + " on " + (priceA + priceB + priceC) + ", cash " + DayNightBotBase.Ps.playerCash + " (was " + cash0 + ")");
		Check("the-goods-and-the-courier-are-gone", () => OnCounter(ItemA, owned: true) == null && OnCounter(ItemB, owned: true) == null && OnCounter(ItemC, owned: true) == null && AtCounter() == "nobody" && !ProbablyTogether.UI.VersusParcelWindow.IsOpen && VersusParcels.Pickups.Count == 0, () => Px);
		WaitFor("the-host-has-it", 30f, () => VersusParcels.ParcelsPickedUp == 1 && VersusParcels.FeesPaid == fee, () => Px);
		CloseAndGoToBed("day1");
		WaitFor("day-2", 180f, () => Versus.NightsRun == 1 && DayNightBotBase.State == "MORNING", () => Px);
		Do("before-the-sale", delegate
		{
			cash0 = DayNightBotBase.Ps.playerCash;
			paid0 = VersusParcels.PaidIn;
			return Px;
		});
		WaitFor("the-rival-bought-the-toilet-paper", 240f, () => VersusParcels.ItemsSold == 1 && VersusParcels.PaidIn == priceA, () => Px);
		Check("paid-its-asking-price", () => DayNightBotBase.Ps.playerCash - cash0 == VersusParcels.PaidIn - paid0 && VersusParcels.Returning == 2, () => "cash " + DayNightBotBase.Ps.playerCash + " (was " + cash0 + "), paid in " + VersusParcels.PaidIn + " (was " + paid0 + "); " + Px);
		CloseAndGoToBed("day2");
		Check("nothing-back-the-same-day", () => VersusParcels.ItemsReturned == 0 && VersusParcels.Returning == 2, () => Px);
		WaitFor("day-3", 180f, () => Versus.NightsRun == 2 && DayNightBotBase.State == "MORNING", () => Px);
		Do("open-day-3", delegate
		{
			StoreShutterButton.Instance.OpenShutter();
			return "state " + DayNightBotBase.State;
		});
		WaitFor("the-meat-and-the-crate-are-back", 30f, () => VersusParcels.ItemsReturned == 2 && OnCounter(ItemC, owned: true) != null && OnCounter(ItemB, owned: true) != null && VersusParcels.Returning == 0, () => Px);
		Check("still-hot", () => StolenHelper.IsStolenItem(OnCounter(ItemB, owned: true)) && StolenHelper.GetFoundChance(OnCounter(ItemB, owned: true)) == HeatB, () => "heat " + StolenHelper.GetFoundChance(OnCounter(ItemB, owned: true)));
		Check("the-crate-is-still-sealed-with-its-contents", () => LockHelper.IsCurrentlyLocked(OnCounter(ItemC, owned: true)) && Contents(OnCounter(ItemC, owned: true)) == contentsC, () => "holds " + Contents(OnCounter(ItemC, owned: true)) + " (sent with " + contentsC + ")");
		Check("with-a-note", () => EmporiumEntry.Instance.GetAllOwnedItems().Any((GameItem i) => i != null && i.identifier == "slip" && (i.GetTagReadonly("SLIP_BODY")?.GetString() ?? "").Contains(Rival.name)), () => Px);
		CloseAndGoToBed("day3");
		WaitFor("day-4", 180f, () => Versus.NightsRun == 3, () => Px);
	}
}
