using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Versus Security: a host is the target and a player the buyer, one job a night. A tip puts a lazy inspector who takes
/// bribes first in the target's line the next day; a complaint puts one who goes by the book and takes none; while the
/// target is on the watchlist, a stolen or contraband trade adds half as much crime again.
public abstract class VersusSecurityBase : VersusEffectsBase
{
	protected static string Sx => "security: tips " + VersusEffectsSecurity.TipsRun + ", complaints " + VersusEffectsSecurity.ComplaintsRun + ", watchlists " + VersusEffectsSecurity.WatchlistsRun + " (until day " + VersusEffectsSecurity.WatchUntil + ", watched " + VersusEffectsSecurity.Watched + "), boosts " + VersusEffectsSecurity.WatchlistBoosts + ", buyer reports " + VersusEffectsSecurity.BuyerReports + ", queue [" + Queue() + "]; " + Fx;

	private static string Queue()
	{
		List<StoreClient> list = (BotProbes.InShop ? DayNightBotBase.Ps.storeClientManager?.clientStack : null) ?? new List<StoreClient>();
		return string.Join(",", list.Select((StoreClient c) => (c == null) ? "null" : c.identifier));
	}
}

public sealed class VersusSecurityHost : VersusSecurityBase
{
	public override string Name => "vs-sh";

	public override float TimeoutSeconds => 900f;

	private string sample;

	private int baseDelivered;

	private int baseSold;

	private int baseValue;

	private int boostDelivered;

	private int boostSold;

	private int boostValue;

	private int choicesBefore;

	private int choicesAfter;

	/// The inspector's last line before the search: its start action adds the bribe choice for a shady inspector.
	private static Dialogue SearchLine(StoreClient c)
	{
		Dialogue dialogue = c?.mainDialogue;
		for (int i = 0; dialogue != null && i < 8; i++)
		{
			if (dialogue.startAction != null)
			{
				return dialogue;
			}
			dialogue = dialogue.nextDialogue;
		}
		return null;
	}

	private string ReadChoices()
	{
		Dialogue dialogue = SearchLine(VersusEffectsSecurity.LastInspector);
		if (dialogue == null)
		{
			choicesBefore = -1;
			choicesAfter = -1;
			return "no search line";
		}
		choicesBefore = dialogue.choices.Count;
		dialogue.startAction();
		choicesAfter = dialogue.choices.Count;
		return "choices " + choicesBefore + " -> " + choicesAfter + "; cash " + DayNightBotBase.Ps.playerCash;
	}

	private static bool FirstInLine()
	{
		StoreClient storeClient = DayNightBotBase.Ps.storeClientManager.clientStack.FirstOrDefault();
		if (storeClient != null && storeClient == VersusEffectsSecurity.LastInspector)
		{
			return storeClient.identifier == VersusEffectsSecurity.InspectorId;
		}
		return false;
	}

	/// The crime one trade of the sample item adds, through the game's own checks; the crime is put back after.
	private int Trade(bool sold, out int value)
	{
		SecData secData = DayNightBotBase.Ps.secData;
		List<string> collection = new List<string>(secData.crimeTypes);
		List<int> collection2 = new List<int>(secData.crimeAmount);
		List<int> collection3 = new List<int>(secData.crimeAmountTotal);
		int totalCrimeValue = secData.GetTotalCrimeValue();
		GameItem gameItem = DirectoryMaster.Item(sample, isOwned: false);
		StolenHelper.SetHeat(gameItem, 100);
		value = (int)gameItem.GetNegociatedValue();
		if (sold)
		{
			secData.CheckSoldContraband(gameItem, null);
		}
		else
		{
			secData.CheckDeliveredStolen(gameItem, 200, VersusFixer.UpperLevel);
		}
		int result = secData.GetTotalCrimeValue() - totalCrimeValue;
		secData.crimeTypes.Clear();
		secData.crimeTypes.AddRange(collection);
		secData.crimeAmount.Clear();
		secData.crimeAmount.AddRange(collection2);
		secData.crimeAmountTotal.Clear();
		secData.crimeAmountTotal.AddRange(collection3);
		GraphUtils.DestroyIfUnplaced(gameItem);
		return result;
	}

	private void OpenDay(string day, int nights)
	{
		WaitFor("morning-" + day, 120f, () => Versus.NightsRun >= nights && DayNightBotBase.State == "MORNING", () => Sx);
		Do("open-" + day + "-first", delegate
		{
			StoreShutterButton.Instance.OpenShutter();
			return "state " + DayNightBotBase.State;
		});
	}

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		Do("past-our-first-days-with-cash-for-a-bribe", delegate
		{
			StoreStation.Instance.dayCounter = 4;
			DayNightBotBase.Ps.playerCash = 5000;
			GameItem gameItem = (from i in DayNightBotBase.Ps.GetAllRepoEligibleItems()
				where i != null && !string.IsNullOrEmpty(i.identifier)
				orderby i.GetCurrentValue(useRetailMarkup: false, withChild: false, includeEvents: true, forceMarkup: false, 0L) descending
				select i).FirstOrDefault();
			sample = gameItem?.identifier ?? "newspaper";
			return "day " + StoreStation.Instance.dayCounter + ", sample " + sample;
		});
		Do("a-trade-before-the-watchlist", delegate
		{
			baseDelivered = Trade(sold: false, out var _);
			baseSold = Trade(sold: true, out baseValue);
			return "delivered " + baseDelivered + ", sold " + baseSold + " (value " + baseValue + "); " + Sx;
		});
		Check("the-trade-adds-crime-unboosted", () => baseDelivered > 0 && VersusEffectsSecurity.WatchlistBoosts == 0 && !VersusEffectsSecurity.Watched, () => "delivered " + baseDelivered + ", sold " + baseSold + "; " + Sx);
		WaitFor("a-tip-is-hired-against-us", 120f, () => VersusFixer.JobsReceived >= 1, () => Sx);
		CloseAndGoToBed("night1");
		OpenDay("day2", 1);
		WaitFor("the-tip-sent-an-inspector", 30f, () => VersusEffectsSecurity.TipsRun == 1 && VersusEffectsSecurity.LastInspector != null, () => Sx);
		Check("first-in-line-a-lazy-inspector", () => FirstInLine() && VersusEffectsSecurity.LastInspector.isLazyInspector && !VersusEffectsSecurity.LastInspector.dismissable, () => Sx);
		Do("reach-the-search-line", () => ReadChoices());
		Check("it-offers-the-bribe", () => choicesBefore == 1 && choicesAfter == 2, () => "choices " + choicesBefore + " -> " + choicesAfter);
		WaitFor("a-complaint-is-hired-against-us", 120f, () => VersusFixer.JobsReceived >= 2, () => Sx);
		CloseAndGoToBed("night2");
		OpenDay("day3", 2);
		WaitFor("the-complaint-sent-an-inspector", 30f, () => VersusEffectsSecurity.ComplaintsRun == 1, () => Sx);
		Check("first-in-line-one-by-the-book", () => FirstInLine() && !VersusEffectsSecurity.LastInspector.isLazyInspector && DayNightBotBase.Ps.storeClientManager.clientStack.Count((StoreClient c) => c != null && c.identifier == VersusEffectsSecurity.InspectorId) == 1, () => Sx);
		Do("reach-its-search-line", () => ReadChoices());
		Check("no-bribe-offered", () => choicesBefore == 1 && choicesAfter == 1, () => "choices " + choicesBefore + " -> " + choicesAfter);
		WaitFor("a-watchlist-is-hired-against-us", 120f, () => VersusFixer.JobsReceived >= 3, () => Sx);
		CloseAndGoToBed("night3");
		WaitFor("we-are-on-the-watchlist", 120f, () => VersusEffectsSecurity.WatchlistsRun == 1 && Versus.NightsRun >= 3 && DayNightBotBase.State == "MORNING" && VersusEffectsSecurity.Watched, () => Sx);
		Check("it-lasts-three-days", () => VersusEffectsSecurity.WatchUntil == StoreStation.Instance.dayCounter - 1 + VersusEffectsSecurity.WatchDays, () => "day " + StoreStation.Instance.dayCounter + "; " + Sx);
		Check("it-is-kept-in-our-run-folder", () => File.Exists(Versus.RunFolder + "/watchlist.json") && File.ReadAllText(Versus.RunFolder + "/watchlist.json").Contains(VersusEffectsSecurity.WatchUntil.ToString()), () => Versus.RunFolder + "/watchlist.json");
		Do("the-same-trade-on-the-watchlist", delegate
		{
			boostDelivered = Trade(sold: false, out var _);
			boostSold = Trade(sold: true, out boostValue);
			return "delivered " + boostDelivered + ", sold " + boostSold + " (value " + boostValue + "); " + Sx;
		});
		Check("a-delivery-adds-half-again-the-crime", () => Math.Abs(boostDelivered - (baseDelivered * 3 + 1) / 2) <= 1, () => "before " + baseDelivered + ", now " + boostDelivered + " (expected " + (baseDelivered * 3 + 1) / 2 + ")");
		Check("a-sale-adds-half-again-the-crime", () => (baseSold <= 0 || baseValue <= 0 || boostValue <= 0) ? (boostSold >= baseSold) : ((double)boostSold / (double)boostValue >= 1.35 * (double)baseSold / (double)baseValue), () => "before " + baseSold + " of " + baseValue + ", now " + boostSold + " of " + boostValue);
		Check("each-trade-was-boosted", () => VersusEffectsSecurity.WatchlistBoosts >= ((baseSold > 0) ? 2 : 1), () => Sx);
		Check("the-run-records-the-security-jobs", () => File.ReadAllText(Versus.RunFolder + "/run.json").Contains("sec_tip") && File.ReadAllText(Versus.RunFolder + "/run.json").Contains("sec_complaint") && File.ReadAllText(Versus.RunFolder + "/run.json").Contains("sec_watchlist"), () => Versus.RunFolder + "/run.json");
	}
}

public sealed class VersusSecurityB : VersusSecurityBase
{
	public override string Name => "vs-sb";

	public override float TimeoutSeconds => 900f;

	private void Standing()
	{
		Do("security-standing", delegate
		{
			foreach (StoreReputation storeReputation in DayNightBotBase.Ps.storeReputations)
			{
				if (storeReputation.factionId == VersusFixer.Security)
				{
					storeReputation.SetReputation(60);
				}
			}
			return "security " + VersusFixer.Standing(VersusFixer.Security);
		});
	}

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		Do("cash", delegate
		{
			DayNightBotBase.Ps.playerCash = 20000;
			return Sx;
		});
		WaitFor("the-rival-is-past-its-first-days", 120f, () => (Rival?.day ?? 0) >= 4, () => Sx);
		Standing();
		Do("hire-a-tip", () => VersusFixer.Hire("sec_tip", Rival.player) ?? "sent");
		WaitFor("the-fixer-took-the-tip", 30f, () => VersusFixer.HiresOk == 1, () => Sx);
		CloseAndGoToBed("night1");
		WaitFor("day-2", 120f, () => Versus.NightsRun >= 1 && DayNightBotBase.Day == 2, () => Sx);
		Standing();
		Do("hire-a-complaint", () => VersusFixer.Hire("sec_complaint", Rival.player) ?? "sent");
		WaitFor("the-fixer-took-the-complaint", 30f, () => VersusFixer.HiresOk == 2, () => Sx);
		WaitFor("told-the-tip-is-done", 120f, () => VersusEffectsSecurity.BuyerReports >= 1 && VersusEffects.LastOutcome == "buyer: done", () => Sx);
		CloseAndGoToBed("night2");
		WaitFor("day-3", 120f, () => Versus.NightsRun >= 2 && DayNightBotBase.Day == 3, () => Sx);
		Standing();
		Do("hire-a-watchlist", () => VersusFixer.Hire("sec_watchlist", Rival.player) ?? "sent");
		WaitFor("the-fixer-took-the-watchlist", 30f, () => VersusFixer.HiresOk == 3, () => Sx);
		WaitFor("told-the-complaint-is-done", 120f, () => VersusEffectsSecurity.BuyerReports >= 2 && VersusEffects.LastOutcome == "buyer: done", () => Sx);
		CloseAndGoToBed("night3");
		WaitFor("told-the-watchlist-is-done", 120f, () => VersusEffectsSecurity.BuyerReports >= 3 && VersusEffects.LastOutcome == "buyer: done", () => Sx);
	}
}
