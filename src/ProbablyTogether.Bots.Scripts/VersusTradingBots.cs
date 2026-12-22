using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using ProbablyTogether.Systems;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Bots.Scripts;

/// Versus trading services: on lobby day 1 the player hires Insider trading on food and Outsider trading on medicine,
/// and a second Insider hire is refused for the week. On lobby day 2 the host gets two information dealers whose paid
/// tips name the goods and the direction; the buyer gets none. On lobby day 3 the food surge (+40%) and the medicine
/// drought (-40%) run on both copies.
public abstract class VersusTradingBase : VersusEffectsBase
{
	protected static string SurgeId => VersusEffectsTrading.EventId(VersusEffectsTrading.Insider, "food");

	protected static string DroughtId => VersusEffectsTrading.EventId(VersusEffectsTrading.Outsider, "medicine");

	protected static StoreEventManager Events => StoreStation.Instance.storeEventManager;

	protected static string Tx
	{
		get
		{
			string text = "-";
			try
			{
				text = "active [" + string.Join(", ", Events.GetActiveEvents().Select(Describe)) + "], queued [" + string.Join(", ", Events.futurEvents.Select(Describe)) + "]";
			}
			catch
			{
			}
			return "trading: host tips " + VersusEffectsTrading.HostTips + ", buyer shifts " + VersusEffectsTrading.BuyerShifts + ", last '" + VersusEffectsTrading.LastHire + "'; intel: tip dealers " + VersusIntel.TipDealersQueued + ", sold " + VersusIntel.IntelSold + ", false " + VersusIntel.FalseIntel + ", last '" + VersusIntel.LastIntel + "'; market: " + text + "; lobby day " + Versus.Rules?.lobbyDay + "; " + Fx;
		}
	}

	private static string Describe(StoreEvent e)
	{
		if (e == null)
		{
			return "null";
		}
		return e.identifier + "@" + VersusMarket.LobbyDayOf(e.startDay) + "/" + e.totalDuration + (e.IsKnown ? "" : "?") + " " + string.Join("/", e.negociationDatas.Select((NegociationData n) => n.itemType + n.value));
	}

	protected static StoreEvent Queued(string id)
	{
		return Events.futurEvents.FirstOrDefault((StoreEvent e) => e != null && e.identifier == id);
	}

	/// The running shift on one type tag, from lobby day 3 for 2 days; 0 when it does not run.
	protected static int Shift(string id, string type)
	{
		StoreEvent activeEvent = Events.GetActiveEvent(id);
		if (activeEvent == null || VersusMarket.LobbyDayOf(activeEvent.startDay) != 3 || activeEvent.totalDuration != 2)
		{
			return 0;
		}
		return activeEvent.negociationDatas.FirstOrDefault((NegociationData n) => n.itemType == type)?.value ?? 0;
	}

	protected static List<StoreClient> Dealers()
	{
		return (DayNightBotBase.Ps?.storeClientManager?.clientStack ?? new List<StoreClient>()).Where((StoreClient c) => c != null && c.identifier == VersusIntel.DealerId).ToList();
	}

	protected void WaitForMorning(int day)
	{
		WaitFor("morning-of-day-" + day, 180f, () => DayNightBotBase.Day == day && DayNightBotBase.State == "MORNING" && Versus.Rules.lobbyDay == day, () => Tx);
	}

	protected void Open(string day)
	{
		Do("open-the-shutter-" + day, delegate
		{
			if ((int)DayNightBotBase.Ps.storeState == 2)
			{
				StoreShutterButton.Instance.OpenShutter();
			}
			return "state " + DayNightBotBase.State;
		});
	}

	protected void ShiftsRun()
	{
		WaitFor("the-surge-and-the-drought-run-from-lobby-day-3", 120f, () => Versus.Rules.lobbyDay == 3 && Shift(SurgeId, "FOOD") == VersusEffectsTrading.SurgePercent && Shift(DroughtId, "MEDICAL") == VersusEffectsTrading.DroughtPercent, () => Tx);
	}
}

public sealed class VersusTradingHost : VersusTradingBase
{
	private readonly List<string> tips = new List<string>();

	public override string Name => "vs-th";

	public override float TimeoutSeconds => 900f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		WaitFor("the-player-hires-both-trades", 120f, () => VersusEffectsTrading.HostTips == 2, () => Tx);
		Check("on-the-whole-district-with-no-job", () => VersusFixer.HiresRecord().Count((JToken h) => ((int?)h["targetId"]) == -1 && (string)h["target"] == VersusFixer.DistrictTarget) == 2 && VersusFixer.JobsReceived == 0, () => VersusFixer.HiresRecord().ToString(Newtonsoft.Json.Formatting.None) + "; " + Tx);
		WaitFor("the-shifts-are-on-our-calendar-unknown", 30f, () => Queued(SurgeId) != null && !Queued(SurgeId).IsKnown && Queued(DroughtId) != null && !Queued(DroughtId).IsKnown, () => Tx);
		CloseAndGoToBed("day1");
		WaitForMorning(2);
		Check("nothing-shifts-on-lobby-day-2", () => Events.GetActiveEvent(SurgeId) == null && Events.GetActiveEvent(DroughtId) == null, () => Tx);
		Open("day2");
		WaitFor("two-tip-dealers-join-our-queue", 30f, () => VersusIntel.TipDealersQueued == 2 && Dealers().Count == 2, () => Tx);
		Check("each-asks-100", () => Dealers().All((StoreClient c) => c.serviceCost == VersusEffectsTrading.TipPrice && c.clientIntent == StoreClient.ClientIntent.INFORMATION_DEALER), () => string.Join(", ", Dealers().Select((StoreClient c) => c.serviceCost.ToString())) + "; " + Tx);
		Do("pay-both-dealers", delegate
		{
			foreach (StoreClient item in Dealers())
			{
				DayNightBotBase.Ps.playerCash -= item.serviceCost;
				item.CompleteBusiness();
				item.acceptDealDialogueLastLine.ExecuteEndAction();
				DayNightBotBase.Ps.storeClientManager.clientStack.Remove(item);
				tips.Add(VersusIntel.LastIntel);
			}
			return string.Join(" | ", tips);
		});
		Check("the-tips-name-the-goods-and-the-direction", () => VersusIntel.IntelSold == 2 && VersusIntel.FalseIntel == 0 && tips.Any((string t) => t.Contains(Lang.Tr("food")) && t.Contains("go up 40%")) && tips.Any((string t) => t.Contains(Lang.Tr("medicine")) && t.Contains("go down 40%")), () => string.Join(" | ", tips) + "; " + Tx);
		CloseAndGoToBed("day2");
		WaitForMorning(3);
		ShiftsRun();
	}
}

public sealed class VersusTradingB : VersusTradingBase
{
	private int cash;

	public override string Name => "vs-tb";

	public override float TimeoutSeconds => 900f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		Do("cash-and-standing", delegate
		{
			DayNightBotBase.Ps.playerCash = 20000;
			foreach (StoreReputation storeReputation in DayNightBotBase.Ps.storeReputations)
			{
				if (storeReputation.factionId == VersusFixer.UpperLevel || storeReputation.factionId == VersusFixer.LowerLevel)
				{
					storeReputation.SetReputation(60);
				}
			}
			return Fx;
		});
		Check("no-goods-no-hire", () => VersusFixer.Hire(VersusEffectsTrading.Insider, -1, "gold") == Lang.Tr("Pick a kind of goods.") && DayNightBotBase.Ps.playerCash == 20000, () => Tx);
		Do("hire-insider-trading-on-food", () => VersusFixer.Hire(VersusEffectsTrading.Insider, -1, "food") ?? "sent");
		WaitFor("the-fixer-took-the-insider", 30f, () => VersusFixer.HiresOk == 1 && VersusEffectsTrading.BuyerShifts == 1, () => Tx);
		Do("hire-outsider-trading-on-medicine", () => VersusFixer.Hire(VersusEffectsTrading.Outsider, -1, "medicine") ?? "sent");
		WaitFor("the-fixer-took-the-outsider", 30f, () => VersusFixer.HiresOk == 2 && VersusEffectsTrading.BuyerShifts == 2, () => Tx);
		Check("both-paid-for", () => DayNightBotBase.Ps.playerCash == 20000 - VersusEffectsTrading.InsiderPrice - VersusEffectsTrading.OutsiderPrice, () => "cash " + DayNightBotBase.Ps.playerCash + "; " + Tx);
		Do("hire-insider-trading-again", delegate
		{
			cash = DayNightBotBase.Ps.playerCash;
			return VersusFixer.Hire(VersusEffectsTrading.Insider, -1, "water") ?? "sent (wrong)";
		});
		Check("refused-for-the-week", () => VersusFixer.LastAnswer.StartsWith("Available again", System.StringComparison.Ordinal) && DayNightBotBase.Ps.playerCash == cash && VersusFixer.HiresOk == 2, () => Tx);
		WaitFor("the-shifts-are-on-our-calendar", 30f, () => Queued(SurgeId) != null && Queued(SurgeId).IsKnown && VersusMarket.LobbyDayOf(Queued(SurgeId).startDay) == 3 && Queued(DroughtId) != null && Queued(DroughtId).IsKnown, () => Tx);
		CloseAndGoToBed("day1");
		WaitForMorning(2);
		Open("day2");
		Delay("open-a-moment-day2-check", 5f);
		Check("no-tip-dealer-for-the-buyer", () => VersusIntel.TipDealersQueued == 0 && Dealers().Count == 0, () => Tx);
		// The host has steps to run each day: go to bed after it, so its day is not cut short.
		WaitFor("the-host-is-off-to-bed-2", 180f, () => Rival?.ready ?? false, () => Tx);
		CloseAndGoToBed("day2");
		WaitForMorning(3);
		ShiftsRun();
	}
}
