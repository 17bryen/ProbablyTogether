using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Versus walk-outs: the host (water merchant), B (gunsmith) and C (farmer). B stands higher than C with the Lower
/// Levels. A cheated Lower Level customer comes back to the host through the game's own feedback client; the host takes
/// the reputation loss and the customer walks out for B; for the following days one Lower Level customer leaves the
/// host's queue at each opening and joins B's. A second cheated customer is refunded and walks out for C, not B again.
public abstract class VersusWalkOutBase : VersusEffectsBase
{
	protected const string Faction = VersusFixer.LowerLevel;

	protected static string Wx => "walk-outs: patched " + VersusWalkOuts.Patched + ", walk-outs " + VersusWalkOuts.WalkOuts + " (last to " + VersusWalkOuts.LastRival + " #" + VersusWalkOuts.LastRivalPlayer + ": '" + VersusWalkOuts.LastLine + "'), active " + VersusWalkOuts.Active + ", removed " + VersusWalkOuts.Removed + " (last " + VersusWalkOuts.LastRemoved + " " + VersusWalkOuts.LastRemovedFaction + "), told " + VersusWalkOuts.Told + ", waiting " + VersusWalkOuts.Waiting + ", received " + VersusWalkOuts.Received + " (last " + VersusWalkOuts.LastReceived + " from " + VersusWalkOuts.LastFrom + "); host records " + VersusWalkOuts.HostRecords + ", passed " + VersusWalkOuts.HostPassed + ", delivered " + VersusWalkOuts.HostDelivered + "; standing " + Standings + "; queue [" + QueueLine + "]; " + Where;

	protected static VsRow HostRow => RowOf("WATER_MERCHANT");

	protected static VsRow B => RowOf("GUNSMITH");

	protected static VsRow C => RowOf("FARMER");

	protected static int Rep(VsRow r)
	{
		if (r?.rep != null && r.rep.TryGetValue(Faction, out var value))
		{
			return value;
		}
		return int.MinValue;
	}

	protected static int OwnRep
	{
		get
		{
			StoreReputation storeReputation = BotProbes.InShop ? DayNightBotBase.Ps.storeReputations?.FirstOrDefault((StoreReputation r) => r.factionId == Faction) : null;
			return storeReputation?.GetReputation() ?? int.MinValue;
		}
	}

	/// The reputation's own amount, which a loss lowers before the faction's level moves.
	protected static double OwnAmount
	{
		get
		{
			StoreReputation storeReputation = BotProbes.InShop ? DayNightBotBase.Ps.storeReputations?.FirstOrDefault((StoreReputation r) => r.factionId == Faction) : null;
			return storeReputation?.GetReputationExact() ?? double.MinValue;
		}
	}

	protected static string Standings => "B " + Rep(B) + ", C " + Rep(C) + ", ours " + OwnRep;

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

	protected static bool NoHeOrShe(string line)
	{
		return !string.IsNullOrEmpty(line) && !Regex.IsMatch(line, "\\b(he|she|him|her|his|hers|himself|herself)\\b", RegexOptions.IgnoreCase);
	}

	protected void SetStanding(int value)
	{
		Do("our-lower-level-standing-" + value, delegate
		{
			foreach (StoreReputation storeReputation in DayNightBotBase.Ps.storeReputations)
			{
				if (storeReputation.factionId == Faction)
				{
					storeReputation.SetReputation(value);
				}
			}
			return Wx;
		});
		WaitFor("the-board-shows-our-standing-" + value, 60f, () => Rep(Mine) == value, () => Wx);
	}

	protected void Morning(int nights)
	{
		WaitFor("morning-after-night-" + nights, 240f, () => Versus.NightsRun >= nights && DayNightBotBase.State == "MORNING", () => Wx);
	}

	protected void Open(string day)
	{
		Do("open-" + day, delegate
		{
			if ((int)DayNightBotBase.Ps.storeState == 2)
			{
				StoreShutterButton.Instance.OpenShutter();
			}
			return "state " + DayNightBotBase.State + "; queue [" + QueueLine + "]";
		});
		WaitFor("open-" + day + "-is-open", 15f, () => DayNightBotBase.State == "OPEN", () => Wx);
	}

	private int nightsAt;

	/// Clears the queue, closes and asks for bed.
	protected void Bed(string day)
	{
		Do("clear-queue-" + day, delegate
		{
			nightsAt = Versus.NightsRun;
			DayNightBotBase.Ps.storeClientManager?.clientStack?.Clear();
			return "queue cleared";
		});
		WaitFor("closable-" + day, 30f, () => DayNightBotBase.Ps.CanEndDay(), () => Wx);
		Do("close-" + day, delegate
		{
			StoreShutterButton.Instance.EndAndClose();
			return "closing";
		});
		WaitFor("closed-" + day, 20f, () => DayNightBotBase.State == "CLOSED", () => Wx);
		ClosedOnTheBoard(day);
		Do("end-day-button-" + day, delegate
		{
			return ProbablyTogether.UI.BedMenu.BotEndNight();
		});
		WaitFor("asked-for-bed-" + day, 15f, () => (Versus.LocalReady && (Mine?.ready ?? false)) || Versus.Ended || Versus.NightsRun > nightsAt, () => Wx);
	}
}

public sealed class VersusWalkOutHost : VersusWalkOutBase
{
	public override string Name => "vs-wh";

	public override float TimeoutSeconds => 1200f;

	private int removedBefore;

	private double repBefore;

	private int cashBefore;

	private int walkBefore;

	private float lastPush;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		SoloChecks();
		Do("the-go-between-has-been", delegate
		{
			VersusFixerIntro.Finish();
			return "visited";
		});
		WaitFor("three-shops-on-the-board", 240f, () => Versus.Board.Count == 3 && B != null && C != null && HostRow?.player == Net.LocalPlayer, () => Wx);
		WaitFor("b-stands-higher-than-c-with-the-lower-levels", 120f, () => Rep(B) == 60 && Rep(C) == 30, () => Wx);
		Do("our-standing-and-cash", delegate
		{
			DayNightBotBase.Ps.playerCash = 5000;
			foreach (StoreReputation storeReputation in DayNightBotBase.Ps.storeReputations)
			{
				if (storeReputation.factionId == Faction)
				{
					storeReputation.SetReputation(20);
				}
			}
			return Wx;
		});
		Cheat("day1", 1);
		Open("day1");
		Check("the-cheated-customer-comes-back-day1", () => InShop(VersusWalkOuts.FeedbackId), () => Wx);
		Do("standing-before-the-choice", delegate
		{
			repBefore = OwnAmount;
			cashBefore = DayNightBotBase.Ps.playerCash;
			return Wx;
		});
		Settle("refuse-the-refund", refund: false);
		WaitFor("the-reputation-loss-as-the-game-has-it", 15f, () => OwnAmount < repBefore && DayNightBotBase.Ps.playerCash == cashBefore, () => "standing " + repBefore + " -> " + OwnAmount + ", cash " + cashBefore + " -> " + DayNightBotBase.Ps.playerCash + "; " + Wx);
		Check("the-walk-out-names-b-the-best-liked", () => VersusWalkOuts.WalkOuts == 1 && VersusWalkOuts.LastRivalPlayer == B.player && VersusWalkOuts.LastLine.Contains(B.name) && NoHeOrShe(VersusWalkOuts.LastLine), () => Wx);
		Check("kept-in-our-run-folder", () => File.Exists(Versus.RunFolder + "/walkouts.json") && File.ReadAllText(Versus.RunFolder + "/walkouts.json").Contains("\"lastRival\": " + B.player), () => Versus.RunFolder + "/walkouts.json");
		WaitFor("the-host-kept-the-record", 30f, () => VersusWalkOuts.HostRecords == 1 && File.Exists(Versus.RunFolder + "/walkouts-host.json"), () => Wx);
		Bed("day1");
		Morning(1);
		Seed("day2", 1);
		Cheat("day2", 2);
		Do("removed-so-far-day2", delegate
		{
			removedBefore = VersusWalkOuts.Removed;
			return Wx;
		});
		Open("day2");
		Check("a-lower-level-customer-left-our-queue-day2", () => VersusWalkOuts.Removed - removedBefore == 1 && VersusWalkOuts.LastRemovedFaction == Faction && !DayNightBotBase.Ps.storeClientManager.clientStack.Contains(VersusWalkOuts.LastRemovedClient), () => Wx);
		WaitFor("passed-to-b-day2", 30f, () => VersusWalkOuts.HostPassed == 1, () => Wx);
		Check("the-cheated-customer-comes-back-day2", () => InShop(VersusWalkOuts.FeedbackId), () => Wx);
		Check("b-still-stands-higher-than-c", () => Rep(B) > Rep(C), () => Wx);
		Do("cash-before-the-refund", delegate
		{
			cashBefore = DayNightBotBase.Ps.playerCash;
			return Wx;
		});
		Settle("take-the-refund", refund: true);
		WaitFor("the-refund-as-the-game-has-it", 15f, () => DayNightBotBase.Ps.playerCash == cashBefore - 100, () => "cash " + cashBefore + " -> " + DayNightBotBase.Ps.playerCash + "; " + Wx);
		Check("the-second-walk-out-goes-to-c-not-b-again", () => VersusWalkOuts.WalkOuts == 2 && VersusWalkOuts.LastRivalPlayer == C.player && VersusWalkOuts.LastLine.Contains(C.name) && NoHeOrShe(VersusWalkOuts.LastLine), () => Wx);
		WaitFor("the-host-kept-both", 30f, () => VersusWalkOuts.HostRecords == 2, () => Wx);
		Bed("day2");
		Morning(2);
		Seed("day3", 2);
		Do("removed-so-far-day3", delegate
		{
			removedBefore = VersusWalkOuts.Removed;
			return Wx;
		});
		Open("day3");
		Check("one-customer-left-for-each-walk-out-day3", () => VersusWalkOuts.Removed - removedBefore == 2 && VersusWalkOuts.Active == 2 && VersusWalkOuts.LastRemovedFaction == Faction, () => Wx);
		WaitFor("all-three-passed-on-and-taken", 120f, () => VersusWalkOuts.HostPassed == 3 && VersusWalkOuts.HostDelivered == 3, () => Wx);
	}

	/// Lower Level customers in tomorrow's queue; the game adds the day's own at the opening.
	private void Seed(string day, int n)
	{
		Do("seed-" + day, delegate
		{
			// Different customers: the game keeps one of a kind in the day's queue.
			string[] ids = { "spacerFoodVariety", "waterSeller" };
			for (int i = 0; i < n; i++)
			{
				StoreClient storeClient = StoreClientListDict.CreateStoreClient(ids[i % ids.Length]);
				OrdinaryCustomers.Drawn(storeClient);
				DayNightBotBase.Ps.storeClientManager.clientStack.Add(storeClient);
			}
			return "queue [" + QueueLine + "]";
		});
	}

	/// A Lower Level customer sold water labelled pure that was not: the game's feedback client, queued the way the
	/// game queues it after a bad sale; it comes back at the next opening.
	private void Cheat(string day, int patched)
	{
		Do("a-cheated-customer-will-come-back-" + day, delegate
		{
			StoreClient storeClient = StoreClientListDict.CreateStoreClient("spacerFoodVariety");
			SoldItem soldItem = new SoldItem
			{
				itemId = "water",
				itemName = "Pure water",
				itemUniqueId = -1,
				clientId = storeClient.identifier,
				clientName = storeClient.displayName,
				clientSprite = storeClient.spriteName,
				factionId = Faction,
				isPersonalUse = true,
				soldPrice = 100
			};
			List<string> lines = new List<string>
			{
				LocHelper.GetLocalizedMechanic("mech_chem_purity_scam", soldItem.itemName),
				LocHelper.GetLocalizedMechanic("mech_chem_purity_way_off")
			};
			ChemicalFeedbackHelper.QueueFeedbackClient(soldItem, new List<SoldItem> { soldItem }, lines, isAskingCompensation: false, reputationLoss: -4);
			return "waiting " + DayNightBotBase.Ps.storeClientManager.chemicalFeedbackStack.Count + "; " + Wx;
		});
		Check("the-walk-out-line-is-in-place-" + day, () => VersusWalkOuts.Patched == patched && DayNightBotBase.Ps.storeClientManager.chemicalFeedbackStack.Any((StoreClient c) => c?.identifier == VersusWalkOuts.FeedbackId), () => Wx);
	}

	/// Calls the cheated customer to the counter and plays the talk through the game's dialogue, taking the refund or
	/// the reputation loss, until the walk-out line is spoken and the customer has gone.
	private void Settle(string name, bool refund)
	{
		Do(name + "-begin", delegate
		{
			walkBefore = VersusWalkOuts.WalkOuts;
			lastPush = -100f;
			return Wx;
		});
		Step(name, 150f, delegate(BotStep st)
		{
			st.Detail = Wx;
			StoreClient storeClient = DayNightBotBase.Ps.currentClientInstance?.GetClientBlueprint();
			bool flag = storeClient != null && storeClient.identifier == VersusWalkOuts.FeedbackId;
			DialogUIManager instance = DialogUIManager.Instance;
			CounterChannel counter = DialogueSystem.Counter;
			if (VersusWalkOuts.WalkOuts > walkBefore && !flag && counter.Current == null)
			{
				return StepStatus.Pass;
			}
			if (st.Elapsed - lastPush < 1.2f)
			{
				return StepStatus.Running;
			}
			lastPush = st.Elapsed;
			if (storeClient == null)
			{
				List<StoreClient> clientStack = DayNightBotBase.Ps.storeClientManager.clientStack;
				StoreClient storeClient2 = clientStack.FirstOrDefault((StoreClient c) => c?.identifier == VersusWalkOuts.FeedbackId);
				if (storeClient2 != null)
				{
					clientStack.Remove(storeClient2);
					clientStack.Insert(0, storeClient2);
					DayNightBotBase.Ps.TryCallNextClient();
				}
				return StepStatus.Running;
			}
			if (counter.Current == null)
			{
				if (!flag && DayNightBotBase.Ps.IsClientDimissable())
				{
					DayNightBotBase.Ps.TryPlayerDismissCurrentClient(true);
				}
				return StepStatus.Running;
			}
			if (counter.LineUnfinished)
			{
				instance.OnCurrentTextDisplayed();
			}
			else if (counter.IsChoiceNow)
			{
				int num = flag ? VersusWalkOuts.ChoiceIndex(counter.Current, refund) : 0;
				if (num >= 0 && counter.Current.IsChoiceEnabledAt(num))
				{
					instance.SelectChoice(num);
				}
			}
			else
			{
				// The line's end action runs before moving on, as the game's own skip does.
				counter.Current.ExecuteEndAction();
				instance.ContinueConversation();
			}
			return StepStatus.Running;
		});
	}
}

public sealed class VersusWalkOutB : VersusWalkOutBase
{
	public override string Name => "vs-wb";

	public override float TimeoutSeconds => 1200f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("three-shops-on-the-board", 240f, () => Versus.Board.Count == 3 && HostRow != null && B?.player == Net.LocalPlayer, () => Wx);
		SetStanding(60);
		CloseAndGoToBed("day1");
		Morning(1);
		Arrivals("day2", 1);
		Bed("day2");
		Morning(2);
		Arrivals("day3", 2);
	}

	/// The host's opening sends one customer our way; it waits for our opening and joins our queue there.
	private void Arrivals(string day, int n)
	{
		WaitFor("a-customer-walked-out-of-the-host's-shop-" + day, 240f, () => VersusWalkOuts.Told == n && VersusWalkOuts.Waiting == 1, () => Wx);
		Check("kept-in-our-run-folder-" + day, () => File.Exists(Versus.RunFolder + "/walkouts.json") && File.ReadAllText(Versus.RunFolder + "/walkouts.json").Contains(VersusFixer.LowerLevel), () => Versus.RunFolder + "/walkouts.json");
		Open(day);
		Check("they-joined-our-queue-" + day, () => VersusWalkOuts.Received == n && VersusWalkOuts.Waiting == 0 && InShop(VersusWalkOuts.LastReceived) && VersusWalkOuts.LastFrom == HostRow.name, () => Wx);
	}
}

public sealed class VersusWalkOutC : VersusWalkOutBase
{
	public override string Name => "vs-wc";

	public override float TimeoutSeconds => 1200f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("three-shops-on-the-board", 240f, () => Versus.Board.Count == 3 && HostRow != null && C?.player == Net.LocalPlayer, () => Wx);
		SetStanding(30);
		CloseAndGoToBed("day1");
		Morning(1);
		Open("day2");
		Check("the-first-walk-out-was-not-ours", () => VersusWalkOuts.Told == 0 && VersusWalkOuts.Received == 0, () => Wx);
		Bed("day2");
		Morning(2);
		WaitFor("a-customer-walked-out-of-the-host's-shop-day3", 240f, () => VersusWalkOuts.Told == 1 && VersusWalkOuts.Waiting == 1, () => Wx);
		Open("day3");
		Check("they-joined-our-queue-day3", () => VersusWalkOuts.Received == 1 && VersusWalkOuts.Waiting == 0 && InShop(VersusWalkOuts.LastReceived) && VersusWalkOuts.LastFrom == HostRow.name, () => Wx);
	}
}
