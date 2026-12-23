using System.Linq;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Versus with Marketplace Additions off: both shops have Joe Wild's Marketplace Requests and report their trades (the
/// water merchant and the gunsmith, so a pair could be matched), yet no faction order is posted through lobby day 4,
/// past the latest first posting day. The request window has no Broker button and stays on the rivals' terms; a broker's
/// order is refused by this copy's own check, and by the host when sent past it, with the money back.
public abstract class VersusNoMarketBase : VersusRequestBase
{
	protected const int Nights = 3;

	protected static string Nx => VersusOrders.Describe() + "; " + VersusRequests.Describe() + "; broker shown " + ProbablyTogether.UI.VersusRequestWindow.BrokerShown + ", broker " + ProbablyTogether.UI.VersusRequestWindow.Broker + "; " + Where;

	protected static bool NoOrders()
	{
		return VersusOrders.PairsPosted == 0 && VersusOrders.PairsSeen == 0 && VersusRequests.Orders.Count == 0 && VersusRequests.OnBoard().All((StoreRequest r) => string.IsNullOrEmpty(r.factionId));
	}

	protected void Opening()
	{
		Check("five-lobby-days-without-marketplace-additions", () => Versus.Rules.days == 5 && Versus.Rules.mode == "days" && !Versus.Rules.marketAdditions && !Versus.MarketAdditions, () => "days " + Versus.Rules.days + ", mode " + Versus.Rules.mode + ", market additions " + Versus.Rules.marketAdditions);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		UnlockRequests();
		WaitFor("we-told-the-host-our-trades", 60f, () => VersusOrders.TradesReported >= 1 && VersusOrders.LastGroups.Length > 0, () => Nx);
		Check("no-broker-here", () => VersusRequests.LocalBrokerRefusal(Brokered, 1) == "There's no broker on this street.", () => VersusRequests.LocalBrokerRefusal(Brokered, 1) + "; " + Nx);
		Do("the-window-on-the-broker's-terms", delegate
		{
			ProbablyTogether.UI.VersusRequestWindow.Open();
			ProbablyTogether.UI.VersusRequestWindow.Choose(Brokered);
			ProbablyTogether.UI.VersusRequestWindow.SetBroker(true);
			return Nx;
		});
		Check("the-window-has-no-broker", () => ProbablyTogether.UI.VersusRequestWindow.IsOpen && !ProbablyTogether.UI.VersusRequestWindow.Broker && !ProbablyTogether.UI.VersusRequestWindow.BrokerShown, () => Nx);
		Do("close-the-window", delegate
		{
			ProbablyTogether.UI.VersusRequestWindow.Close();
			return "closed";
		});
		Check("no-order-on-day-1", NoOrders, () => Nx);
	}

	/// Nights to lobby day 4, with no order on any day.
	protected void Days()
	{
		for (int i = 1; i <= Nights; i++)
		{
			int night = i;
			CloseAndGoToBed("day" + night);
			WaitFor("lobby-day-" + (night + 1), 180f, () => Versus.NightsRun == night && DayNightBotBase.Day == night + 1 && Versus.Rules.lobbyDay == night + 1, () => Nx);
			Delay("a-moment-on-day-" + (night + 1), 5f);
			Check("no-order-on-day-" + (night + 1), NoOrders, () => Nx);
		}
		Check("past-the-posting-day", () => Versus.Rules.lobbyDay > VersusOrders.FirstDay + 1 && Versus.Rules.days - Versus.Rules.lobbyDay >= 1, () => Nx);
	}
}

public sealed class VersusNoMarketHost : VersusNoMarketBase
{
	public override string Name => "vs-nmh";

	public override float TimeoutSeconds => 1200f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		Opening();
		WaitFor("both-shops-told-us-their-trades", 120f, () => VersusOrders.TradesHeard >= 2 && VersusOrders.ShopGroups().Count == 2 && VersusOrders.ShopGroups().All((System.Collections.Generic.KeyValuePair<string, System.Collections.Generic.HashSet<string>> g) => g.Value.Count > 0), () => Nx);
		WaitFor("a-pair-could-be-matched", 60f, () => VersusOrders.ShopSupplies().All((VsOrderSupply s) => s.requests) && Enumerable.Range(0, VersusOrders.Pairs.Count).Any((int i) => VersusOrders.MatchNames(i) != null), () => string.Join("; ", VersusOrders.ShopSupplies().Select((VsOrderSupply s) => s.ToString())) + "; " + Nx);
		Days();
		Check("the-host-never-planned-a-pair", () => VersusOrders.NextPost == 0 && VersusOrders.Records.Count == 0 && VersusRequests.OpenOrders().Count == 0, () => Nx);
	}
}

public sealed class VersusNoMarketB : VersusNoMarketBase
{
	public override string Name => "vs-nmb";

	public override float TimeoutSeconds => 1200f;

	private int cashBefore;

	private int refusedBefore;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		Opening();
		Do("order-from-the-broker-past-our-own-check", delegate
		{
			cashBefore = DayNightBotBase.Ps.playerCash;
			refusedBefore = VersusRequests.Refused;
			VersusRequests.OrderFromBrokerUnchecked(Brokered, 1, BrokerAt(Brokered, 1, VersusRequests.BrokerPercent));
			return "cash " + cashBefore + " -> " + DayNightBotBase.Ps.playerCash + "; " + Nx;
		});
		WaitFor("the-host-refused-the-broker", 30f, () => VersusRequests.Refused == refusedBefore + 1 && VersusRequests.LastAnswer == "there's no broker on this street", () => Nx);
		Check("the-money-is-back", () => DayNightBotBase.Ps.playerCash == cashBefore && VersusRequests.BrokerOrdered == 0, () => "cash " + DayNightBotBase.Ps.playerCash + " (before " + cashBefore + "); " + Nx);
		Days();
	}
}
