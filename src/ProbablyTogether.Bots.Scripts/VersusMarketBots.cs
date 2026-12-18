using System.IO;
using System.Linq;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Versus shared market: one city for every shop. On day 1 the host's own dealer sells it a forecast (the ice-asteroid
/// water surplus, two days out) and the host asks for a power shortage for everyone tomorrow. The player gets both on
/// the same lobby days: the shortage known, the forecast not (it did not buy it). The player's own random roll is off.
/// After night 1 the shortage runs on both copies from lobby day 2; after night 2 the surplus from lobby day 3.
public abstract class VersusMarketBase : VersusBotBase
{
	protected const string Forecast = "miner_return_ice_asteroid";

	protected const string Shortage = "powerShortage";

	protected static StoreEventManager Events => StoreStation.Instance.storeEventManager;

	protected static string Mx
	{
		get
		{
			string text = "-";
			try
			{
				text = "active [" + string.Join(", ", Events.GetActiveEvents().Select((StoreEvent e) => e.identifier + "@" + VersusMarket.LobbyDayOf(e.startDay) + "/" + e.totalDuration + (e.IsKnown ? "" : "?"))) + "], queued [" + string.Join(", ", Events.futurEvents.Select((StoreEvent e) => e.identifier + "@" + VersusMarket.LobbyDayOf(e.startDay) + "/" + e.totalDuration + (e.IsKnown ? "" : "?"))) + "]";
			}
			catch
			{
			}
			return "market: shared " + VersusMarket.EventsShared + ", received " + VersusMarket.EventsReceived + ", applied " + VersusMarket.EventsApplied + ", rolls suppressed " + VersusMarket.RollsSuppressed + ", broadcasts " + VersusMarket.HostBroadcasts + ", last '" + VersusMarket.LastEvent + "', offset " + VersusMarket.Offset + ", records " + VersusMarket.Records.Count + "; " + text + "; " + Where;
		}
	}

	protected static StoreEvent Queued(string id)
	{
		return Events.futurEvents.FirstOrDefault((StoreEvent e) => e != null && e.identifier == id);
	}

	/// The calendar's own list for that lobby day (known events only, as the game shows it).
	protected static bool OnCalendar(string id, int lobbyDay, bool knownOnly = true)
	{
		return Events.GetActiveEventOnDay(VersusMarket.GameDayOf(lobbyDay), excludeCosmetic: true, knownOnly).Any((StoreEvent e) => e.identifier == id);
	}

	protected static bool Runs(string id, int lobbyDay, int duration)
	{
		StoreEvent activeEvent = Events.GetActiveEvent(id);
		return activeEvent != null && Versus.Rules.lobbyDay == lobbyDay && VersusMarket.LobbyDayOf(activeEvent.startDay) == lobbyDay && activeEvent.totalDuration == duration && activeEvent.IsKnown;
	}

	protected static bool SameAsTheGame(string id)
	{
		StoreEvent storeEvent = Events.GetActiveEvent(id) ?? Queued(id);
		StoreEvent storeEvent2 = StoreEventManager.normalEventBlueprints.First((StoreEventBlueprint b) => b.identifier == id).storeEventFunc();
		return storeEvent != null && storeEvent.GetDisplayName() == storeEvent2.GetDisplayName() && storeEvent.negociationDatas.Count == storeEvent2.negociationDatas.Count && storeEvent.negociationDatas.All((NegociationData n) => storeEvent2.negociationDatas.Any((NegociationData m) => m.itemType == n.itemType && m.value == n.value));
	}

	protected static bool Kept()
	{
		string path = Versus.RunFolder + "/market.json";
		if (!File.Exists(path))
		{
			return false;
		}
		string text = File.ReadAllText(path);
		return text.Contains(Forecast) && text.Contains(Shortage);
	}

	protected void Opening()
	{
		Check("three-lobby-days", () => Versus.Rules.days == 3 && Versus.Rules.mode == "days", () => "days " + Versus.Rules.days + ", mode " + Versus.Rules.mode);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0 && r.day == 1), () => Where);
		Check("lobby-and-game-days-agree", () => VersusMarket.Offset == 0 && Versus.Rules.lobbyDay == 1, () => Mx);
	}

	protected void Mornings()
	{
		CloseAndGoToBed("night1");
		WaitFor("lobby-day-2", 150f, () => Versus.NightsRun == 1 && DayNightBotBase.Day == 2 && Versus.Rules.lobbyDay == 2, () => Mx);
		Check("the-shortage-runs-from-lobby-day-2", () => Runs(Shortage, 2, 2) && SameAsTheGame(Shortage), () => Mx);
		Check("the-surplus-still-waits-for-lobby-day-3", () => Queued(Forecast) != null && VersusMarket.LobbyDayOf(Queued(Forecast).startDay) == 3 && Events.GetActiveEvent(Forecast) == null, () => Mx);
		WaitFor("the-rival-is-off-to-bed-2", 180f, () => Versus.Board.Any((VsRow r) => r.player != Net.LocalPlayer && r.ready) || Net.LinkHost, () => Where);
		CloseAndGoToBed("night2");
		WaitFor("lobby-day-3", 150f, () => Versus.NightsRun == 2 && DayNightBotBase.Day == 3 && Versus.Rules.lobbyDay == 3, () => Mx);
		Check("the-surplus-runs-from-lobby-day-3", () => Runs(Forecast, 3, 2) && SameAsTheGame(Forecast) && Queued(Forecast) == null, () => Mx);
		Check("one-of-each", () => Events.GetActiveEvents().Count((StoreEvent e) => e.identifier == Forecast) == 1 && Events.GetActiveEvents().Count((StoreEvent e) => e.identifier == Shortage) <= 1, () => Mx);
	}
}

public sealed class VersusMarketHost : VersusMarketBase
{
	public override string Name => "vs-mh";

	public override float TimeoutSeconds => 900f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		Opening();
		// The game's own dealer deal without the queue and the haggling: its end line queues the forecast.
		Do("our-dealer-sells-us-a-forecast", delegate
		{
			StoreClient storeClient = StoreClientListInformation.CreateShadyCustomer();
			storeClient.acceptDealDialogue = new Dialogue();
			storeClient.acceptDealDialogueLastLine = new Dialogue();
			StoreClientListInformationDialog.SetMinerReturnIceAsteroidDialog(storeClient);
			storeClient.acceptDealDialogueLastLine.ExecuteEndAction();
			return Mx;
		});
		Check("the-forecast-went-to-every-shop", () => VersusMarket.EventsShared == 1 && VersusMarket.HostBroadcasts == 1 && VersusMarket.Records.Any((MsgVsMarket m) => m.id == Forecast && m.start == 3 && m.duration == 2 && m.why == "forecast"), () => Mx);
		Check("once-on-our-calendar-known", () => OnCalendar(Forecast, 3) && Events.futurEvents.Count((StoreEvent e) => e.identifier == Forecast) == 1, () => Mx);
		Do("a-power-shortage-for-everyone-tomorrow", delegate
		{
			VersusMarket.StartForAll(Shortage, 1, 2, known: true);
			return Mx;
		});
		Check("the-shortage-is-on-our-calendar", () => VersusMarket.HostBroadcasts == 2 && OnCalendar(Shortage, 2) && OnCalendar(Shortage, 3) && !OnCalendar(Shortage, 4) && Queued(Shortage)?.IsKnown == true, () => Mx);
		Check("kept-in-the-run's-folder", Kept, () => Versus.RunFolder);
		Mornings();
		Check("no-roll-suppressed-on-the-host", () => VersusMarket.RollsSuppressed == 0, () => Mx);
	}
}

public sealed class VersusMarketB : VersusMarketBase
{
	public override string Name => "vs-mb";

	public override float TimeoutSeconds => 900f;

	private int rollsBefore;

	private int countBefore;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		Opening();
		WaitFor("the-host's-two-events-reach-us", 120f, () => VersusMarket.EventsReceived >= 2 && Queued(Forecast) != null && Queued(Shortage) != null, () => Mx);
		Check("the-forecast-is-ours-for-lobby-day-3-but-not-known", () => VersusMarket.LobbyDayOf(Queued(Forecast).startDay) == 3 && Queued(Forecast).totalDuration == 2 && !Queued(Forecast).IsKnown && !OnCalendar(Forecast, 3) && OnCalendar(Forecast, 3, knownOnly: false) && SameAsTheGame(Forecast), () => Mx);
		Check("the-shortage-is-on-our-calendar-for-lobby-day-2", () => OnCalendar(Shortage, 2) && OnCalendar(Shortage, 3) && !OnCalendar(Shortage, 4) && VersusMarket.LobbyDayOf(Queued(Shortage).startDay) == 2 && SameAsTheGame(Shortage), () => Mx);
		Check("nothing-sent-by-us", () => VersusMarket.EventsShared == 0, () => Mx);
		Do("our-game-rolls-a-market-event", delegate
		{
			rollsBefore = VersusMarket.RollsSuppressed;
			countBefore = Events.GetEventCounter() + Events.futurEvents.Count;
			Events.HandleNewEventNormale();
			return Mx;
		});
		Check("our-roll-is-suppressed", () => VersusMarket.RollsSuppressed == rollsBefore + 1 && Events.GetEventCounter() + Events.futurEvents.Count == countBefore, () => Mx);
		Check("kept-in-the-run's-folder", Kept, () => Versus.RunFolder);
		Mornings();
		Check("our-morning-rolls-were-suppressed", () => VersusMarket.RollsSuppressed >= rollsBefore + 3, () => Mx);
	}
}
