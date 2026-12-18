using System.Linq;
using System.Text.RegularExpressions;
using ProbablyTogether.Systems;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Bots.Scripts;

/// Versus information dealers: the host is the victim and a player the buyer. A dealer's intel on the rival's figures
/// is true; after a hired vandal a dealer joins the host's next morning queue and, paid, names the buyer and the
/// service, while no customer hints at it that first morning; after a False informant the next intel the host buys is
/// false, and the morning after says so.
public abstract class VersusIntelBase : VersusEffectsBase
{
	protected static string Nx => "intel: dealers " + VersusIntel.DealersQueued + ", sold " + VersusIntel.IntelSold + ", buyers named " + VersusIntel.BuyersNamed + ", false " + VersusIntel.FalseIntel + ", exposed " + VersusIntel.Exposed + " ('" + VersusIntel.LastExposed + "'), last " + VersusIntel.LastKind + " for " + VersusIntel.LastPrice + (VersusIntel.LastFalse ? " (false)" : "") + " '" + VersusIntel.LastIntel + "' (cash " + VersusIntel.LastCash + ", pnl " + VersusIntel.LastPnl + "); queued " + (VersusIntel.QueuedDealer?.identifier ?? "-") + " at " + VersusIntel.QueuedDealer?.serviceCost + ", in queue " + InQueue(VersusIntel.QueuedDealer) + "; gossip: hits known " + VersusGossip.HitsKnown + ", hit lines " + VersusGossip.HitLinesSpoken + ", due " + VersusGossip.HintDue + "; informant: armed " + VersusEffectsInformant.Armed + ", lies " + VersusEffectsInformant.Lies + ", intel lies " + VersusEffectsInformant.IntelLies + ", reported " + VersusEffectsInformant.Reported + "; " + Fx;

	protected int realCash;

	protected int realPnl;

	protected static bool InQueue(StoreClient c)
	{
		return c != null && (DayNightBotBase.Ps?.storeClientManager?.clientStack?.Contains(c) ?? false);
	}

	protected static bool NoHeOrShe(string line)
	{
		return !string.IsNullOrEmpty(line) && !Regex.IsMatch(line, "\\b(he|she|him|her|his|hers|himself|herself)\\b", RegexOptions.IgnoreCase);
	}

	/// The game's dealer deal without the haggling: paid, the business done, its last line run.
	protected static void Pay(StoreClient c)
	{
		DayNightBotBase.Ps.playerCash -= c.serviceCost;
		c.CompleteBusiness();
		c.acceptDealDialogueLastLine.ExecuteEndAction();
		DayNightBotBase.Ps.storeClientManager.clientStack.Remove(c);
	}

	/// Buys the rival's figures from a dealer, keeping what the board says they are.
	protected void BuyFigures(string name)
	{
		Do(name, delegate
		{
			VsRow vsRow = Versus.Row(Rival.player);
			realCash = vsRow.cash;
			realPnl = vsRow.pnlYesterday;
			StoreClient storeClient = VersusIntel.MakeDealer("figures");
			if (storeClient == null)
			{
				return "no dealer; " + Nx;
			}
			Pay(storeClient);
			return "real cash " + realCash + ", pnl " + realPnl + "; " + Nx;
		});
	}

	protected static bool SlipSays(string text)
	{
		return EmporiumEntry.Instance.GetAllOwnedItems().Any((GameItem i) => i != null && i.identifier == "slip" && (i.GetTagReadonly("SLIP_BODY")?.GetString() ?? "").Contains(text));
	}
}

public sealed class VersusIntelHost : VersusIntelBase
{
	public override string Name => "vs-nh";

	public override float TimeoutSeconds => 900f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		Do("past-our-first-days", delegate
		{
			StoreStation.Instance.dayCounter = 4;
			return "day " + StoreStation.Instance.dayCounter;
		});
		BuyFigures("buy-the-rival's-figures");
		Check("the-figures-are-true", () => VersusIntel.IntelSold == 1 && VersusIntel.LastKind == "figures" && !VersusIntel.LastFalse && VersusIntel.LastCash == realCash && VersusIntel.LastPnl == realPnl && VersusIntel.LastIntel.Contains(Rival.name) && NoHeOrShe(VersusIntel.LastIntel), () => "real cash " + realCash + ", pnl " + realPnl + "; " + Nx);
		WaitFor("vandals-are-hired-against-us", 120f, () => VersusFixer.JobsReceived >= 1, () => Nx);
		CloseAndGoToBed("night1");
		WaitFor("our-shop-was-vandalised", 120f, () => VersusEffects.Vandalised == 1, () => Nx);
		WaitFor("we-hear-who-hired-it", 60f, () => VersusGossip.HitsKnown == 1 && DayNightBotBase.State == "MORNING", () => Nx);
		Check("no-gossip-hint-on-the-first-morning", () => !VersusGossip.HintDue && VersusGossip.HitLinesSpoken == 0, () => Nx);
		Do("open", delegate
		{
			if ((int)DayNightBotBase.Ps.storeState == 2)
			{
				StoreShutterButton.Instance.OpenShutter();
			}
			return "state " + DayNightBotBase.State;
		});
		WaitFor("a-dealer-joins-our-queue", 30f, () => VersusIntel.DealersQueued == 1 && InQueue(VersusIntel.QueuedDealer), () => Nx);
		Check("the-dealer-asks-50-for-a-petty-job", () => VersusIntel.QueuedDealer.serviceCost == 50 && VersusIntel.QueuedDealer.clientIntent == StoreClient.ClientIntent.INFORMATION_DEALER, () => Nx);
		Do("pay-the-dealer", delegate
		{
			Pay(VersusIntel.QueuedDealer);
			return Nx;
		});
		Check("the-dealer-names-the-buyer-and-the-service", () => VersusIntel.BuyersNamed == 1 && !VersusIntel.LastFalse && VersusIntel.LastService == "bm_vandal" && VersusIntel.LastIntel.Contains(Rival.name) && VersusIntel.LastIntel.Contains(Lang.Tr("Vandal")) && NoHeOrShe(VersusIntel.LastIntel), () => Nx);
		Check("the-name-is-on-a-note-on-the-counter", () => SlipSays(Rival.name), () => Nx);
		WaitFor("an-informant-is-hired-against-us", 120f, () => VersusFixer.JobsReceived >= 2, () => Nx);
		CloseAndGoToBed("night2");
		WaitFor("the-informant-waits", 120f, () => VersusEffectsInformant.Armed == 1, () => Nx);
		Check("a-hint-is-due-from-the-second-day", () => VersusGossip.HintDue, () => Nx);
		BuyFigures("buy-the-rival's-figures-again");
		Check("this-intel-is-false", () => VersusIntel.IntelSold == 3 && VersusIntel.FalseIntel == 1 && VersusIntel.LastFalse && VersusIntel.LastCash != realCash && VersusEffectsInformant.IntelLies == 1 && VersusEffectsInformant.Lies == 0, () => "real cash " + realCash + ", pnl " + realPnl + "; " + Nx);
		CloseAndGoToBed("night3");
		WaitFor("the-informant-is-done", 120f, () => VersusEffectsInformant.Reported == 1, () => Nx);
		WaitFor("the-morning-report-says-the-dealer-lied", 60f, () => VersusIntel.Exposed == 1 && VersusIntel.LastExposed.Contains(Rival.name), () => Nx);
	}
}

public sealed class VersusIntelB : VersusIntelBase
{
	public override string Name => "vs-nb";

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
				if (storeReputation.factionId == VersusFixer.BlackMarket || storeReputation.factionId == VersusFixer.UpperLevel)
				{
					storeReputation.influence = 60;
				}
			}
			return Fx;
		});
		WaitFor("the-rival-is-past-its-first-days", 120f, () => (Rival?.day ?? 0) >= 4, () => Fx);
		Do("hire-vandals", () => VersusFixer.Hire("bm_vandal", Rival.player) ?? "sent");
		WaitFor("the-fixer-took-the-vandals", 30f, () => VersusFixer.HiresOk == 1, () => Fx);
		CloseAndGoToBed("night1");
		WaitFor("told-the-vandals-are-done", 120f, () => VersusEffects.LastOutcome == "buyer: done", () => Fx);
		Do("hire-a-false-informant", delegate
		{
			VersusEffects.LastOutcome = "";
			return VersusFixer.Hire("ul_informant", Rival.player) ?? "sent";
		});
		WaitFor("the-fixer-took-the-informant", 30f, () => VersusFixer.HiresOk == 2, () => Fx);
		// The rival has steps to run each day: go to bed after it, so its day is not cut short.
		WaitFor("the-rival-is-off-to-bed-2", 180f, () => Rival?.ready ?? false, () => Fx);
		CloseAndGoToBed("night2");
		WaitFor("the-rival-is-off-to-bed-3", 180f, () => Rival?.ready ?? false, () => Fx);
		CloseAndGoToBed("night3");
		WaitFor("told-the-informant-landed", 120f, () => VersusEffects.LastOutcome == "buyer: done", () => Fx);
	}
}
