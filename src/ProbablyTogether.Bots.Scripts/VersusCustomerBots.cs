using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Versus customer jobs: a host is the target and a player the buyer, one job a night. The host puts a customer of
/// the right kind in its own queue each morning, so every job has someone to act on. A discount hunter takes a
/// customer's place; time-wasters join the queue; a regular, tourists and a patron leave the host's queue and join the
/// buyer's.
public abstract class VersusCustomersBase : VersusEffectsBase
{
	protected static string Cx => "customers: swapped " + VersusEffectsCustomers.Swapped + " (out " + VersusEffectsCustomers.LastSwapOut + "), time-wasters " + VersusEffectsCustomers.TimeWasters + " [" + string.Join(",", VersusEffectsCustomers.LastTimeWasters) + "], sent away " + VersusEffectsCustomers.SentAway + " [" + string.Join(",", VersusEffectsCustomers.LastSentAway) + "], told " + VersusEffectsCustomers.BuyerTold + ", received " + VersusEffectsCustomers.Received + ", incoming " + VersusEffectsCustomers.Incoming + ", added " + VersusEffectsCustomers.Added + " [" + string.Join(",", VersusEffectsCustomers.LastAdded) + "]; queue [" + QueueLine + "]; " + Fx;

	protected static string QueueLine
	{
		get
		{
			List<StoreClient> list = BotProbes.InShop ? DayNightBotBase.Ps.storeClientManager?.clientStack : null;
			string text = (list == null) ? "-" : string.Join(",", list.Select((StoreClient c) => c?.identifier ?? "null"));
			StoreClient storeClient = BotProbes.InShop ? DayNightBotBase.Ps.currentClientInstance?.GetClientBlueprint() : null;
			return text + ((storeClient != null) ? ("; at the counter " + storeClient.identifier) : "");
		}
	}

	/// In the queue, or already called to the counter.
	protected static bool InShop(string id)
	{
		if (!BotProbes.InShop || string.IsNullOrEmpty(id))
		{
			return false;
		}
		if (DayNightBotBase.Ps.storeClientManager.clientStack.Any((StoreClient c) => c?.identifier == id))
		{
			return true;
		}
		return DayNightBotBase.Ps.currentClientInstance?.GetClientBlueprint()?.identifier == id;
	}

	protected void Morning(int nights)
	{
		WaitFor("morning-after-night-" + nights, 120f, () => Versus.NightsRun >= nights && DayNightBotBase.State == "MORNING", () => Cx);
	}

	private int nightsAt;

	/// Opens the shutter, runs the day's checks on the queue the game and the jobs made, then closes and asks for bed
	/// (or stays open on the last day).
	protected void OpenCheckAndBed(string day, Action checks, bool bed = true)
	{
		Do("open-" + day, delegate
		{
			nightsAt = Versus.NightsRun;
			if ((int)DayNightBotBase.Ps.storeState == 2)
			{
				StoreShutterButton.Instance.OpenShutter();
			}
			return "state " + DayNightBotBase.State + "; queue [" + QueueLine + "]";
		});
		WaitFor("open-" + day + "-is-open", 15f, () => DayNightBotBase.State == "OPEN", () => Cx);
		checks();
		if (!bed)
		{
			return;
		}
		Delay("open-a-moment-" + day, 2f);
		Do("clear-queue-" + day, delegate
		{
			DayNightBotBase.Ps.storeClientManager?.clientStack?.Clear();
			return "queue cleared";
		});
		WaitFor("closable-" + day, 20f, () => DayNightBotBase.Ps.CanEndDay(), () => Cx);
		Do("close-" + day, delegate
		{
			StoreShutterButton.Instance.EndAndClose();
			return "closing";
		});
		WaitFor("closed-" + day, 20f, () => DayNightBotBase.State == "CLOSED", () => Cx);
		Delay("closed-a-moment-" + day, 3f);
		Do("end-day-button-" + day, delegate
		{
			return ProbablyTogether.UI.BedMenu.BotEndNight();
		});
		WaitFor("asked-for-bed-" + day, 15f, () => (Versus.LocalReady && (Mine?.ready ?? false)) || Versus.Ended || Versus.NightsRun > nightsAt, () => Where);
	}
}

public sealed class VersusCustomersHost : VersusCustomersBase
{
	public override string Name => "vs-ch";

	public override float TimeoutSeconds => 1500f;

	private int sentBefore;

	private int waitsBefore;

	private static MsgVsJob AdvertJob()
	{
		return VersusFixer.Jobs.FirstOrDefault((MsgVsJob j) => j.service == "ul_advert");
	}

	private static string Jobs => string.Join(",", VersusFixer.Jobs.Select((MsgVsJob j) => j.service + "(" + j.taken + ")"));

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
		WaitFor("a-discount-hunter-is-hired-against-us", 120f, () => VersusFixer.JobsReceived >= 1, () => Cx);
		CloseAndGoToBed("night1");
		Morning(1);
		Seed("day2", "spacerFoodVariety");
		OpenCheckAndBed("day2", delegate
		{
			Check("a-discount-hunter-took-a-customer's-place", () => VersusEffectsCustomers.Swapped == 1 && VersusEffects.LastOutcome == "ll_discount: done" && InShop(VersusEffectsCustomers.DiscountId) && !InShop(VersusEffectsCustomers.LastSwapOut), () => Cx);
			WaitFor("time-wasters-are-hired-against-us", 120f, () => VersusFixer.JobsReceived >= 2, () => Cx);
		});
		Morning(2);
		OpenCheckAndBed("day3", delegate
		{
			Check("two-or-three-time-wasters-joined-our-queue", () => VersusEffects.LastOutcome == "ll_timewasters: done" && VersusEffectsCustomers.TimeWasters >= 2 && VersusEffectsCustomers.TimeWasters <= 3 && VersusEffectsCustomers.LastTimeWasters.Count == VersusEffectsCustomers.TimeWasters && VersusEffectsCustomers.LastTimeWasters.All(InShop), () => Cx);
			WaitFor("a-regular-is-poached-from-us", 120f, () => VersusFixer.JobsReceived >= 3, () => Cx);
		});
		Morning(3);
		Seed("day4", "spacerFoodVariety");
		OpenCheckAndBed("day4", delegate
		{
			Check("our-regular-left-our-queue", () => VersusEffects.LastOutcome == "ll_poach: done" && VersusEffectsCustomers.SentAway == 1 && VersusEffectsCustomers.LastSentAway.Count == 1 && !InShop(VersusEffectsCustomers.LastSentAway[0]), () => Cx);
			WaitFor("an-advert-is-hired-against-us", 120f, () => VersusFixer.JobsReceived >= 4, () => Cx);
		});
		Morning(4);
		// The advert sees no tourists at the next two openings: it must stay on for the third.
		Do("no-tourists-for-the-advert-day5-day6", delegate
		{
			VersusEffectsCustomers.BotNoTouristOpenings = 2;
			sentBefore = VersusEffectsCustomers.SentAway;
			waitsBefore = VersusEffectsCustomers.AdvertWaits;
			return "sent away " + sentBefore + ", advert waits " + waitsBefore;
		});
		OpenCheckAndBed("day5", delegate
		{
			Check("the-advert-stays-on-with-no-tourists", () => VersusEffectsCustomers.AdvertWaits == waitsBefore + 1 && VersusEffectsCustomers.SentAway == sentBefore && !VersusEffects.LastOutcome.StartsWith("ul_advert", StringComparison.Ordinal) && AdvertJob() != null && AdvertJob().taken == 0 && System.IO.File.ReadAllText(Versus.RunFolder + "/jobs.json").Contains("ul_advert"), () => Cx + "; jobs " + Jobs);
			WaitFor("a-patron-is-poached-from-us", 120f, () => VersusFixer.JobsReceived >= 5, () => Cx);
		});
		Morning(5);
		Seed("day6", "upperLowerVisitor");
		Do("sent-away-so-far-day6", delegate
		{
			sentBefore = VersusEffectsCustomers.SentAway;
			return "sent away " + sentBefore;
		});
		OpenCheckAndBed("day6", delegate
		{
			Check("our-patron-left-our-queue", () => VersusEffects.LastOutcome == "ul_poach: done" && VersusEffectsCustomers.SentAway - sentBefore == 1 && VersusEffectsCustomers.LastSentAway.Count == 1 && !InShop(VersusEffectsCustomers.LastSentAway[0]), () => Cx);
			Check("the-advert-is-still-on", () => VersusEffectsCustomers.AdvertWaits == waitsBefore + 2 && VersusEffectsCustomers.BotNoTouristOpenings == 0 && AdvertJob() != null && AdvertJob().taken == 0, () => Cx + "; jobs " + Jobs);
		});
		Morning(6);
		Seed("day7", "cluelessTouristBuyer", "touristJunkSouvenirBuyer", "touristWeaponSouvenirBuyer");
		Do("sent-away-so-far-day7", delegate
		{
			sentBefore = VersusEffectsCustomers.SentAway;
			return "sent away " + sentBefore;
		});
		OpenCheckAndBed("day7", delegate
		{
			Check("three-tourists-left-our-queue-at-a-later-opening", () => VersusEffects.LastOutcome == "ul_advert: done" && VersusEffectsCustomers.SentAway - sentBefore == VersusEffectsCustomers.AdvertTourists && VersusEffectsCustomers.LastSentAway.Count == VersusEffectsCustomers.AdvertTourists && VersusEffectsCustomers.LastSentAway.All((string id) => id.IndexOf("tourist", StringComparison.OrdinalIgnoreCase) >= 0 && !InShop(id)), () => Cx);
			Check("the-advert-is-finished", () => AdvertJob() == null && VersusEffectsCustomers.AdvertWaits == waitsBefore + 2, () => Cx + "; jobs " + Jobs);
			Check("the-run-records-five-done-jobs", delegate
			{
				string text = System.IO.File.ReadAllText(Versus.RunFolder + "/run.json");
				int num = 0;
				for (int num2 = text.IndexOf("\"outcome\": \"done\"", StringComparison.Ordinal); num2 >= 0; num2 = text.IndexOf("\"outcome\": \"done\"", num2 + 1, StringComparison.Ordinal))
				{
					num++;
				}
				return num >= 5;
			}, () => Versus.RunFolder + "/run.json");
		}, bed: false);
	}

	/// Puts customers of the kind a job needs in tomorrow's queue; the game adds the day's own at the opening.
	private void Seed(string day, params string[] ids)
	{
		Do("seed-" + day + "-" + string.Join("-", ids), delegate
		{
			foreach (string id in ids)
			{
				StoreClient storeClient = StoreClientListDict.CreateStoreClient(id);
				DayNightBotBase.Ps.storeClientManager.clientStack.Add(storeClient);
			}
			return "queue [" + QueueLine + "]";
		});
	}
}

public sealed class VersusCustomersB : VersusCustomersBase
{
	public override string Name => "vs-cb";

	public override float TimeoutSeconds => 1500f;

	private int receivedBefore;

	private int addedBefore;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		Do("cash-and-standing", delegate
		{
			DayNightBotBase.Ps.playerCash = 20000;
			receivedBefore = VersusEffectsCustomers.Received;
			addedBefore = VersusEffectsCustomers.Added;
			foreach (StoreReputation storeReputation in DayNightBotBase.Ps.storeReputations)
			{
				if (storeReputation.factionId == VersusFixer.LowerLevel || storeReputation.factionId == VersusFixer.UpperLevel)
				{
					storeReputation.SetReputation(60);
				}
			}
			return Cx;
		});
		WaitFor("the-rival-is-past-its-first-days", 120f, () => (Rival?.day ?? 0) >= 4, () => Cx);
		Hire("ll_discount", 1);
		CloseAndGoToBed("night1");
		Morning(1);
		Hire("ll_timewasters", 2);
		WaitFor("told-the-discount-hunter-is-in", 120f, () => VersusEffectsCustomers.BuyerTold >= 1, () => Cx);
		CloseAndGoToBed("night2");
		Morning(2);
		Hire("ll_poach", 3);
		WaitFor("told-the-time-wasters-are-in", 120f, () => VersusEffectsCustomers.BuyerTold >= 2, () => Cx);
		CloseAndGoToBed("night3");
		Morning(3);
		Hire("ul_advert", 4);
		Arrivals("day4", 3, () => VersusEffectsCustomers.Received - receivedBefore == 1);
		Morning(4);
		Hire("ul_poach", 5);
		CloseAndGoToBed("night5");
		Morning(5);
		// The rival's day-5 opening had no tourists for the advert: nothing from it yet.
		Check("the-advert-sent-nothing-yet", () => VersusEffectsCustomers.BuyerTold == 3 && VersusEffectsCustomers.Received == receivedBefore && VersusEffectsCustomers.Incoming == 0, () => Cx);
		Arrivals("day6", 4, () => VersusEffectsCustomers.Received - receivedBefore == 1);
		Morning(6);
		Arrivals("day7", 5, () => VersusEffectsCustomers.Received - receivedBefore == VersusEffectsCustomers.AdvertTourists, bed: false);
		Check("nothing-left-waiting", () => VersusEffectsCustomers.Incoming == 0 && VersusEffectsCustomers.Added == VersusEffectsCustomers.Received && VersusEffectsCustomers.Received >= 2 + VersusEffectsCustomers.AdvertTourists, () => Cx);
	}

	private void Hire(string service, int ok)
	{
		Do("hire-" + service, () => VersusFixer.Hire(service, Rival.player) ?? "sent");
		WaitFor("the-fixer-took-" + service, 30f, () => VersusFixer.HiresOk == ok, () => Cx);
	}

	/// The customers the rival's job sent are told to us, wait for our opening and join our queue there. The counts
	/// before are taken at the end of the day before: the rival can open and send them before this day's steps begin.
	private void Arrivals(string day, int told, Func<bool> howMany, bool bed = true)
	{
		WaitFor("customers-sent-our-way-" + day, 60f, () => VersusEffectsCustomers.BuyerTold >= told && VersusEffectsCustomers.Received > receivedBefore, () => Cx);
		Check("they-wait-for-our-opening-" + day, () => howMany() && VersusEffectsCustomers.Incoming == VersusEffectsCustomers.Received - receivedBefore && System.IO.File.Exists(Versus.RunFolder + "/customers.json"), () => Cx);
		OpenCheckAndBed(day, delegate
		{
			Check("they-joined-our-queue-" + day, () => VersusEffectsCustomers.Incoming == 0 && VersusEffectsCustomers.Added - addedBefore == VersusEffectsCustomers.Received - receivedBefore && VersusEffectsCustomers.LastAdded.Skip(addedBefore).All(InShop), () => Cx);
			Do("counts-for-tomorrow-" + day, delegate
			{
				receivedBefore = VersusEffectsCustomers.Received;
				addedBefore = VersusEffectsCustomers.Added;
				return Cx;
			});
		}, bed);
	}
}
