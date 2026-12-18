using System.Collections.Generic;
using System.Linq;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Versus district mood and city news. On day 1 the player (the buyer) has three hired thefts and two raids land on
/// the host's record (test pushes through the same path as real outcomes) and the host posts a news item: the mood falls
/// to turmoil, a crackdown and the Revolution's unrest follow, all from lobby day 2. On day 2 both copies run the turmoil
/// market event, show the news (never the buyer's name) and see the crackdown's inspector; then a run of profitable
/// days lifts the mood to prosperity, whose market event runs on both copies from lobby day 3.
public abstract class VersusMoodBase : VersusBotBase
{
	protected const string TestHeadline = "City council meets";

	protected static StoreEventManager Events => StoreStation.Instance.storeEventManager;

	protected static string Buyer => Versus.Board.FirstOrDefault((VsRow r) => r.spec == "GUNSMITH")?.name ?? "";

	protected static string Mx
	{
		get
		{
			MsgVsMood view = VersusMood.View;
			string text = "-";
			try
			{
				text = "active [" + string.Join(", ", Events.GetActiveEvents().Select((StoreEvent e) => e.identifier + "@" + VersusMarket.LobbyDayOf(e.startDay) + "/" + e.totalDuration)) + "], queued [" + string.Join(", ", Events.futurEvents.Select((StoreEvent e) => e.identifier + "@" + VersusMarket.LobbyDayOf(e.startDay) + "/" + e.totalDuration)) + "]";
			}
			catch
			{
			}
			return "mood " + VersusMood.Mood + " (" + VersusMood.MoodState + "), turmoil " + view.turmoilFrom + "-" + view.turmoilUntil + " x" + VersusMood.TurmoilEvents + ", prosperity " + view.prosperityFrom + "-" + view.prosperityUntil + " x" + VersusMood.ProsperityEvents + ", crackdown " + view.crackdownFrom + "-" + view.crackdownUntil + " x" + VersusMood.Crackdowns + ", unrest " + view.unrestFrom + "-" + view.unrestUntil + " x" + VersusMood.Unrests + ", states " + VersusMood.StatesReceived + ", last '" + VersusMood.LastChange + "'; news posted " + VersusMood.NewsPosted + ", received " + VersusNews.NewsReceived + ", shown " + VersusMood.NewsShown + ", today [" + string.Join(" | ", VersusNews.Today.Select((MsgVsNews n) => n.headline)) + "]; inspectors " + VersusMood.CrackdownInspectors + "; " + text + "; " + Where;
		}
	}

	protected static bool Queued(string id, int lobbyDay, int duration)
	{
		return Events.futurEvents.Any((StoreEvent e) => e != null && e.identifier == id && VersusMarket.LobbyDayOf(e.startDay) == lobbyDay && e.totalDuration == duration && e.IsKnown);
	}

	protected static bool Runs(string id, int lobbyDay, int duration)
	{
		StoreEvent activeEvent = Events.GetActiveEvent(id);
		return activeEvent != null && Versus.Rules.lobbyDay == lobbyDay && VersusMarket.LobbyDayOf(activeEvent.startDay) == lobbyDay && activeEvent.totalDuration == duration;
	}

	protected static bool InToday(string headline)
	{
		return VersusNews.Today.Any((MsgVsNews n) => n.headline == headline);
	}

	protected static bool NoBuyerNamed()
	{
		string buyer = Buyer;
		return buyer.Length > 0 && VersusNews.Today.All((MsgVsNews n) => !n.headline.Contains(buyer) && !n.body.Contains(buyer)) && !VersusMood.LastNews.Contains(buyer);
	}

	protected void Opening()
	{
		Check("three-lobby-days", () => Versus.Rules.days == 3 && Versus.Rules.mode == "days", () => "days " + Versus.Rules.days + ", mode " + Versus.Rules.mode);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0 && r.day == 1 && r.name.Length > 0), () => Where);
		Check("a-neutral-district", () => VersusMood.Mood == 0 && VersusMood.TurmoilEvents == 0 && VersusMood.MoodState == "neutral" && Versus.Rules.lobbyDay == 1, () => Mx);
	}

	protected void Turmoil()
	{
		WaitFor("the-feuds-push-the-district-into-turmoil", 120f, () => VersusMood.MoodState == "turmoil" && VersusMood.TurmoilEvents == 1 && VersusMood.Mood == 3 * VersusMood.TheftWeight + 2 * VersusMood.RaidWeight, () => Mx);
		Check("a-crackdown-and-unrest-from-lobby-day-2", () => VersusMood.Crackdowns == 1 && VersusMood.Unrests == 1 && VersusMood.View.crackdownFrom == 2 && VersusMood.View.unrestFrom == 2 && VersusMood.View.turmoilFrom == 2, () => Mx);
		WaitFor("the-news-waits-for-our-morning", 60f, () => VersusNews.NewsReceived >= 4 && VersusMood.NewsShown == 0, () => Mx);
		Check("no-price-shift-until-the-day-starts", () => !Events.futurEvents.Any((StoreEvent e) => e != null && e.identifier == VersusMood.TurmoilEventId(2)) && Events.GetActiveEvent(VersusMood.TurmoilEventId(2)) == null, () => Mx);
		CloseAndGoToBed("night1");
		WaitFor("lobby-day-2", 150f, () => Versus.NightsRun == 1 && DayNightBotBase.Day == 2 && Versus.Rules.lobbyDay == 2, () => Mx);
		WaitFor("the-turmoil-shift-runs-from-lobby-day-2", 60f, () => Runs(VersusMood.TurmoilEventId(2), 2, VersusMood.EventDays) && VersusMood.TurmoilActive, () => Mx);
		Check("the-shift-stays-out-of-the-paper", () => Events.GetActiveEvent(VersusMood.TurmoilEventId(2))?.isHiddenFromNewsPaper ?? false, () => Mx);
		Check("the-calendar-shows-the-turmoil-to-its-projected-end", delegate
		{
			StoreEvent e = VersusMood.CalendarEntry;
			int mood = 3 * VersusMood.TheftWeight + 2 * VersusMood.RaidWeight + VersusMood.Decay;
			return e != null && e.startDay == VersusMarket.GameDayOf(2) && e.totalDuration == 1 + (System.Math.Abs(mood) - System.Math.Abs(VersusMood.TurmoilEndsAt)) / VersusMood.Decay && e.negociationDatas.Count == 5;
		}, () => "entry " + (VersusMood.CalendarEntry == null ? "none" : VersusMood.CalendarEntry.startDay + "+" + VersusMood.CalendarEntry.totalDuration) + "; " + Mx);
		Check("the-night-settles-the-mood", () => VersusMood.Mood == 3 * VersusMood.TheftWeight + 2 * VersusMood.RaidWeight + VersusMood.Decay && VersusMood.MoodState == "turmoil", () => Mx);
		WaitFor("the-morning-news", 30f, () => InToday("Shopkeepers' feud sets district on edge") && InToday("Security floods the shop rows") && InToday("Revolutionaries walk the district openly") && InToday(TestHeadline), () => Mx);
		Check("the-news-never-names-the-buyer", NoBuyerNamed, () => "buyer " + Buyer + "; " + string.Join(" | ", VersusNews.Today.Select((MsgVsNews n) => n.headline + ": " + n.body)));
		Check("crackdown-and-unrest-run", () => VersusMood.CrackdownActive && VersusMood.UnrestActive && VersusMood.Crime(100) == VersusMood.CrackdownCrimePercent, () => Mx);
		Check("the-revolution-comes-more-often", () => StoreReputation.IsPerkUnlocked("REV_BLACKLISTED") || StoreClientManager.GetRevolutionClientChance() >= 2 * 2, () => "chance " + StoreClientManager.GetRevolutionClientChance() + ", boosts " + VersusMood.RevolutionBoosts);
		Do("open-for-the-crackdown", delegate
		{
			if ((int)DayNightBotBase.Ps.storeState == 2)
			{
				StoreShutterButton.Instance.OpenShutter();
			}
			return "state " + DayNightBotBase.State;
		});
		WaitFor("the-crackdown's-inspector-is-in-line", 30f, () => VersusMood.CrackdownInspectors == 1, () => Mx);
	}

	protected void Prosperity()
	{
		WaitFor("the-district-booms-from-lobby-day-3", 120f, () => VersusMood.MoodState == "prosperity" && VersusMood.ProsperityEvents == 1 && VersusMood.View.prosperityFrom == 3 && VersusMood.View.turmoilUntil == 2, () => Mx);
		CloseAndGoToBed("night2");
		WaitFor("lobby-day-3", 150f, () => Versus.NightsRun == 2 && DayNightBotBase.Day == 3 && Versus.Rules.lobbyDay == 3, () => Mx);
		WaitFor("the-boom-shift-runs-from-lobby-day-3", 60f, () => Runs(VersusMood.ProsperityEventId(3), 3, VersusMood.EventDays) && VersusMood.ProsperityActive && !VersusMood.TurmoilActive, () => Mx);
		WaitFor("the-boom-is-in-the-news", 30f, () => InToday("Money flows in the Lower Levels") && InToday("The district breathes again"), () => Mx);
		Check("the-news-still-never-names-the-buyer", NoBuyerNamed, () => "buyer " + Buyer + "; " + string.Join(" | ", VersusNews.Today.Select((MsgVsNews n) => n.headline + ": " + n.body)));
		Check("customers-have-more-to-spend", delegate
		{
			int budgetsRaised = VersusMood.BudgetsRaised;
			new StoreClient().SetBudget(1000);
			return VersusMood.BudgetsRaised == budgetsRaised + 1;
		}, () => "budgets raised " + VersusMood.BudgetsRaised);
	}
}

public sealed class VersusMoodHost : VersusMoodBase
{
	public override string Name => "vs-dh";

	public override float TimeoutSeconds => 900f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		Opening();
		Do("post-a-news-item", delegate
		{
			VersusNews.Post(TestHeadline, "Nothing much was decided.");
			return Mx;
		});
		Check("posted-once", () => VersusMood.NewsPosted == 1, () => Mx);
		Turmoil();
		Check("the-turmoil's-prices-are-graded-by-the-mood", () => VersusMood.LastPercent == VersusMood.Percent(3 * VersusMood.TheftWeight + 2 * VersusMood.RaidWeight + VersusMood.Decay) && VersusMood.LastPercent > VersusMood.WeakestPercent && VersusMood.LastPercent < VersusMood.StrongestPercent && VersusMood.Percent(VersusMood.TurmoilAt) == VersusMood.WeakestPercent && VersusMood.Percent(VersusMood.Min) == VersusMood.StrongestPercent, () => "percent " + VersusMood.LastPercent + "; " + Mx);
		Check("kept-in-the-run's-folder", () => System.IO.File.Exists(Versus.RunFolder + "/mood.json") && System.IO.File.ReadAllText(Versus.RunFolder + "/mood.json").Contains("\"state\": \"turmoil\""), () => Versus.RunFolder);
		Do("a-run-of-profitable-days", delegate
		{
			for (int i = 0; i < 20; i++)
			{
				VersusMood.Push("profit");
			}
			return Mx;
		});
		Check("the-mood-climbs", () => VersusMood.Mood == 3 * VersusMood.TheftWeight + 2 * VersusMood.RaidWeight + VersusMood.Decay + 20 * VersusMood.ProfitDayMax, () => Mx);
		Prosperity();
		Check("the-night-settles-the-boom", () => VersusMood.Mood >= 3 * VersusMood.TheftWeight + 2 * VersusMood.RaidWeight + 20 * VersusMood.ProfitDayMax && VersusMood.Mood <= VersusMood.Max, () => Mx);
	}
}

public sealed class VersusMoodB : VersusMoodBase
{
	public override string Name => "vs-db";

	public override float TimeoutSeconds => 900f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		Opening();
		Check("we-are-the-buyer", () => Buyer == Mine?.name, () => "buyer " + Buyer + ", us " + Mine?.name);
		// The host checks the neutral district before it posts; the feuds wait for its item.
		WaitFor("the-host's-news-item-arrives", 120f, () => VersusNews.NewsReceived >= 1, () => Mx);
		Do("three-hired-thefts-and-two-raids-land", delegate
		{
			List<string> list = new List<string> { "theft", "theft", "theft", "raid", "raid" };
			foreach (string item in list)
			{
				VersusMood.Push(item);
			}
			return Mx;
		});
		Turmoil();
		WaitFor("the-rival-is-off-to-bed-2", 180f, () => Versus.Board.Any((VsRow r) => r.player != Net.LocalPlayer && r.ready), () => Where);
		Prosperity();
	}
}
