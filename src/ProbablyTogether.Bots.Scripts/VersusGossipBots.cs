using System;
using System.Linq;
using System.Text.RegularExpressions;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Versus gossip: both shops buy themselves out and each hears of the other's; a customer of the host opens with a
/// line about the player, by name and with no he or she; the player hires vandals against the host, and after that
/// night a customer of the host hints who hired them.
public abstract class VersusGossipBase : VersusEffectsBase
{
	protected static string Gx => "gossip: sent " + VersusGossip.EventsSent + ", heard " + VersusGossip.EventsHeard + " (last '" + VersusGossip.LastHeard + "'), lines " + VersusGossip.LinesSpoken + " (last '" + VersusGossip.LastLine + "'), hits known " + VersusGossip.HitsKnown + ", hit lines " + VersusGossip.HitLinesSpoken + " (last '" + VersusGossip.LastHitLine + "'); counter " + (BotProbes.InShop ? (DayNightBotBase.Ps.currentClientInstance?.GetClientBlueprint()?.identifier ?? "-") : "-") + "; " + Fx;

	protected static bool NoHeOrShe(string line)
	{
		return !string.IsNullOrEmpty(line) && !Regex.IsMatch(line, "\\b(he|she|him|her|his|hers|himself|herself)\\b", RegexOptions.IgnoreCase);
	}

	protected void BuyOut()
	{
		Do("buy-out-our-shop", delegate
		{
			DayNightBotBase.Ps.playerCash = DayNightBotBase.Ps.GetStoreBuyPrice() + 1000;
			DayNightBotBase.Ps.BuyOutStore();
			// Joe Wild's deed visit cannot be sent away; it would hold the counter at closing.
			DayNightBotBase.Ps.storeClientManager.clientStack.RemoveAll((StoreClient c) => c?.identifier == "wild_deed_visit");
			return "owned " + DayNightBotBase.Ps.IsPropertyPaid + "; " + Gx;
		});
		Check("our-buyout-went-to-the-host", () => VersusGossip.EventsSent >= 1, () => Gx);
	}

	private int linesBefore;

	private float lastPush;

	/// Forces the next customer to gossip and calls customers to the counter until one has spoken.
	protected void Speak(string name)
	{
		Do(name + "-open", delegate
		{
			if ((int)DayNightBotBase.Ps.storeState == 2)
			{
				StoreShutterButton.Instance.OpenShutter();
			}
			return "state " + DayNightBotBase.State;
		});
		WaitFor(name + "-open-is-open", 20f, () => DayNightBotBase.State == "OPEN", () => Gx);
		Do(name + "-force", delegate
		{
			linesBefore = VersusGossip.LinesSpoken;
			lastPush = -100f;
			VersusGossip.HitWaitDays = 0;
			VersusGossip.HitMinStanding = int.MinValue;
			VersusGossip.ForceNext();
			Seed();
			return Gx;
		});
		Step(name, 90f, delegate(BotStep st)
		{
			st.Detail = Gx;
			if (VersusGossip.LinesSpoken > linesBefore)
			{
				return StepStatus.Pass;
			}
			if (st.Elapsed - lastPush < 6f)
			{
				return StepStatus.Running;
			}
			lastPush = st.Elapsed;
			if (DayNightBotBase.Ps.storeClientManager.clientStack.Count == 0)
			{
				Seed();
			}
			if (DayNightBotBase.Ps.currentClientInstance == null)
			{
				DayNightBotBase.Ps.TryCallNextClient();
			}
			else if (DayNightBotBase.Ps.IsClientDimissable())
			{
				DayNightBotBase.Ps.TryPlayerDismissCurrentClient(true);
			}
			return StepStatus.Running;
		});
	}

	private static void Seed()
	{
		foreach (string item in new string[2] { "spacerFoodVariety", "cluelessTouristBuyer" })
		{
			StoreClient storeClient = StoreClientListDict.CreateStoreClient(item);
			if (storeClient != null)
			{
				OrdinaryCustomers.Drawn(storeClient);
				DayNightBotBase.Ps.storeClientManager.clientStack.Insert(0, storeClient);
			}
		}
	}
}

public sealed class VersusGossipHost : VersusGossipBase
{
	public override string Name => "vs-gh";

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
		BuyOut();
		WaitFor("we-hear-of-the-rival's-buyout", 120f, () => Rival != null && VersusGossip.Heard(Rival.player, "owned"), () => Gx);
		Speak("a-customer-gossips");
		Check("the-line-names-the-rival-with-no-he-or-she", () => VersusGossip.LastLine.Contains(Rival.name) && NoHeOrShe(VersusGossip.LastLine), () => Gx);
		Check("no-hint-before-any-hit", () => VersusGossip.HitsKnown == 0 && VersusGossip.HitLinesSpoken == 0, () => Gx);
		Check("only-customers-from-the-game's-pools-gossip", () => !OrdinaryCustomers.Is(StoreClientListDict.CreateStoreClient("georgio1")) && OrdinaryCustomers.Is(StoreClientList.generalPool.Pick(0)), () => Gx);
		Do("the-rival-passed-a-milestone", delegate
		{
			VersusGossip.Milestones = new int[1] { int.MinValue };
			return Gx;
		});
		Speak("a-customer-talks-of-the-rival's-growth");
		Check("the-growth-line-names-the-rival", () => VersusGossip.GrowthLines == 1 && VersusGossip.LastLine.Contains(Rival.name) && NoHeOrShe(VersusGossip.LastLine), () => Gx);
		Do("milestones-back", delegate
		{
			VersusGossip.Milestones = new int[4] { 2500, 7500, 20000, 50000 };
			return Gx;
		});
		WaitFor("vandals-are-hired-against-us", 120f, () => VersusFixer.JobsReceived >= 1, () => Gx);
		CloseAndGoToBed("night1");
		WaitFor("our-shop-was-vandalised", 120f, () => VersusEffects.Vandalised == 1, () => Gx);
		WaitFor("our-customers-know-who-hired-it", 60f, () => VersusGossip.HitsKnown == 1 && DayNightBotBase.State == "MORNING", () => Gx);
		Speak("a-customer-hints");
		Check("the-hint-names-the-buyer-with-no-he-or-she", () => VersusGossip.HitLinesSpoken >= 1 && VersusGossip.LastHitLine.Contains(Rival.name) && NoHeOrShe(VersusGossip.LastHitLine), () => Gx);
	}
}

public sealed class VersusGossipB : VersusGossipBase
{
	public override string Name => "vs-gb";

	public override float TimeoutSeconds => 900f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		BuyOut();
		WaitFor("we-hear-of-the-host's-buyout", 120f, () => Rival != null && VersusGossip.Heard(Rival.player, "owned"), () => Gx);
		Do("cash", delegate
		{
			DayNightBotBase.Ps.playerCash = 5000;
			return Gx;
		});
		WaitFor("the-rival-is-past-its-first-days", 120f, () => (Rival?.day ?? 0) >= 4, () => Gx);
		Do("hire-vandals", () => VersusFixer.Hire("bm_vandal", Rival.player) ?? "sent");
		WaitFor("the-fixer-took-it", 30f, () => VersusFixer.HiresOk == 1, () => Gx);
		CloseAndGoToBed("night1");
		WaitFor("told-the-vandals-are-done", 120f, () => VersusEffects.LastOutcome == "buyer: done", () => Gx);
		Check("nothing-about-our-own-hire-reaches-us", () => VersusGossip.HitsKnown == 0, () => Gx);
	}
}
