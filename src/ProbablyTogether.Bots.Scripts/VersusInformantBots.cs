using System;
using System.Linq;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Versus False informant: the host is the target and a player the buyer. After the hire the target's next bought
/// forecast (the game's own dealer deal, an ice-asteroid water surplus two days out) shows on its calendar as the
/// opposite; it stays false the day before, and on its morning it is put right with a line in the morning report.
public abstract class VersusInformantBase : VersusEffectsBase
{
	protected static string Ix => "informant: armed " + VersusEffectsInformant.Armed + ", lies " + VersusEffectsInformant.Lies + ", reported " + VersusEffectsInformant.Reported + ", exposed " + VersusEffectsInformant.Exposed + ", real " + VersusEffectsInformant.LastRealId + " '" + VersusEffectsInformant.LastRealName + "' (sign " + VersusEffectsInformant.LastRealSign + "), shown '" + VersusEffectsInformant.LastFakeName + "', day " + VersusEffectsInformant.LastStartDay + ", line '" + VersusEffectsInformant.LastLine + "'; calendar [" + Calendar() + "]; " + Fx;

	protected static int Sign(StoreEvent e)
	{
		return Math.Sign(e?.negociationDatas?.Sum((NegociationData n) => n.value) ?? 0);
	}

	protected static string Calendar()
	{
		try
		{
			return string.Join(", ", StoreStation.Instance.storeEventManager.GetActiveEventOnDay(VersusEffectsInformant.LastStartDay).Select((StoreEvent e) => e.identifier + " '" + e.GetDisplayName() + "' " + Sign(e)));
		}
		catch
		{
			return "-";
		}
	}

	/// The forecast's day on the calendar shows what the informant said.
	protected static bool ShowsTheLie()
	{
		return StoreStation.Instance.storeEventManager.GetActiveEventOnDay(VersusEffectsInformant.LastStartDay).Any((StoreEvent e) => e.identifier == VersusEffectsInformant.LastRealId && e.GetDisplayName() == VersusEffectsInformant.LastFakeName && Sign(e) == -VersusEffectsInformant.LastRealSign);
	}
}

public sealed class VersusInformantHost : VersusInformantBase
{
	public override string Name => "vs-ih";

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
		WaitFor("an-informant-is-hired-against-us", 120f, () => VersusFixer.JobsReceived >= 1, () => Ix);
		CloseAndGoToBed("night1");
		WaitFor("the-informant-waits-for-a-forecast", 120f, () => VersusEffectsInformant.Armed == 1, () => Ix);
		Check("nothing-bought-nothing-told", () => VersusEffectsInformant.Lies == 0 && VersusFixer.Jobs.Any((MsgVsJob j) => j.service == "ul_informant"), () => Ix + "; jobs " + string.Join(",", VersusFixer.Jobs.Select((MsgVsJob j) => j.service)));
		// The game's dealer deal without the queue and the haggling: the shady dealer's water tip, paid, its end line run.
		Do("buy-a-forecast-from-a-dealer", delegate
		{
			StoreClient storeClient = StoreClientListInformation.CreateShadyCustomer();
			storeClient.acceptDealDialogue = new Dialogue();
			storeClient.acceptDealDialogueLastLine = new Dialogue();
			StoreClientListInformationDialog.SetMinerReturnIceAsteroidDialog(storeClient);
			DayNightBotBase.Ps.playerCash -= storeClient.serviceCost;
			storeClient.CompleteBusiness();
			storeClient.acceptDealDialogueLastLine.ExecuteEndAction();
			return Ix;
		});
		Check("the-lie-landed", () => VersusEffectsInformant.Lies == 1 && VersusEffectsInformant.LastRealId == "miner_return_ice_asteroid" && VersusEffectsInformant.LastRealSign < 0 && VersusEffectsInformant.LastFakeName.Length > 0 && VersusEffectsInformant.LastFakeName != VersusEffectsInformant.LastRealName && VersusEffectsInformant.LastStartDay == StoreStation.Instance.dayCounter + 2, () => Ix);
		Check("our-calendar-shows-a-shortage", ShowsTheLie, () => Ix);
		Check("the-dealer's-slip-says-it-too", () => EmporiumEntry.Instance.GetAllOwnedItems().Any((GameItem i) => i != null && i.identifier == "slip" && (i.GetTagReadonly("SLIP_BODY")?.GetString() ?? "").Contains(VersusEffectsInformant.LastFakeName)), () => Ix);
		CloseAndGoToBed("night2");
		WaitFor("the-buyer-is-told-it-landed", 120f, () => VersusEffectsInformant.Reported == 1, () => Ix);
		Check("still-false-the-day-before", () => StoreStation.Instance.dayCounter == VersusEffectsInformant.LastStartDay - 1 && VersusEffectsInformant.Exposed == 0 && ShowsTheLie(), () => Ix);
		CloseAndGoToBed("night3");
		WaitFor("its-morning-puts-it-right", 120f, () => VersusEffectsInformant.Exposed == 1, () => Ix);
		Check("the-real-event-runs", delegate
		{
			StoreEventManager storeEventManager = StoreStation.Instance.storeEventManager;
			if (storeEventManager.GetActiveEventOnDay(VersusEffectsInformant.LastStartDay).Any((StoreEvent e) => e.GetDisplayName() == VersusEffectsInformant.LastFakeName))
			{
				return false;
			}
			StoreEvent activeEvent = storeEventManager.GetActiveEvent(VersusEffectsInformant.LastRealId);
			return StoreStation.Instance.dayCounter == VersusEffectsInformant.LastStartDay && activeEvent != null && activeEvent.GetDisplayName() == VersusEffectsInformant.LastRealName && Sign(activeEvent) == VersusEffectsInformant.LastRealSign;
		}, () => Ix);
		Check("the-morning-report-says-we-were-fooled", () => VersusEffectsInformant.LastLine.Contains(VersusEffectsInformant.LastRealName) && VersusEffectsInformant.LastLine.Contains(VersusEffectsInformant.LastFakeName), () => Ix);
		Check("the-run-records-it-done", () => System.IO.File.ReadAllText(Versus.RunFolder + "/run.json").Contains("ul_informant") && System.IO.File.ReadAllText(Versus.RunFolder + "/run.json").Contains("\"outcome\": \"done\""), () => Versus.RunFolder + "/run.json");
	}
}

public sealed class VersusInformantB : VersusInformantBase
{
	public override string Name => "vs-ib";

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
				// Below the informant's 60 with the Black Market first: the Upper Levels' standing does not count.
				if (storeReputation.factionId == VersusFixer.BlackMarket)
				{
					storeReputation.SetReputation(59);
				}
				else if (storeReputation.factionId == VersusFixer.UpperLevel)
				{
					storeReputation.SetReputation(100);
				}
			}
			return Fx + "; black market " + VersusFixer.Standing(VersusFixer.BlackMarket);
		});
		Check("the-informant-is-a-black-market-service", () => VersusFixer.Find("ul_informant")?.faction == VersusFixer.BlackMarket && VersusFixer.Find("ul_informant").standing == 60 && VersusFixer.Find("ul_informant").price == 600, () => Fx);
		WaitFor("the-rival-is-past-its-first-days", 120f, () => (Rival?.day ?? 0) >= 4, () => Fx);
		Check("needs-black-market-standing", () => VersusFixer.LocalRefusal(VersusFixer.Find("ul_informant"), Rival) != null && VersusFixer.LocalRefusal(VersusFixer.Find("ul_informant"), Rival).Contains(VersusFixer.FactionName(VersusFixer.BlackMarket)), () => Fx);
		Do("black-market-standing-60", delegate
		{
			DayNightBotBase.Ps.storeReputations.First((StoreReputation r) => r.factionId == VersusFixer.BlackMarket).SetReputation(60);
			return "black market " + VersusFixer.Standing(VersusFixer.BlackMarket);
		});
		Do("hire-a-false-informant", () => VersusFixer.Hire("ul_informant", Rival.player) ?? "sent");
		WaitFor("the-fixer-took-it", 30f, () => VersusFixer.HiresOk == 1, () => Fx);
		Check("paid-600", () => DayNightBotBase.Ps.playerCash == 19400, () => Fx);
		CloseAndGoToBed("night1");
		// The rival has steps to run each day: go to bed after it, so its day is not cut short.
		WaitFor("the-rival-is-off-to-bed-2", 180f, () => Rival?.ready ?? false, () => Fx);
		CloseAndGoToBed("night2");
		WaitFor("told-the-lie-landed", 120f, () => VersusEffects.LastOutcome == "buyer: done", () => Fx);
		WaitFor("the-rival-is-off-to-bed-3", 180f, () => Rival?.ready ?? false, () => Fx);
		CloseAndGoToBed("night3");
	}
}
