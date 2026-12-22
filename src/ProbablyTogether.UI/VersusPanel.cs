using System.Collections.Generic;
using System.Linq;
using ProbablyTogether.Systems;

namespace ProbablyTogether.UI;

/// Rival Shops: what the player list shows of the board (each shop's status) and of the shared bedtime.
internal static class VersusPanel
{
	/// The player list and its bedtime part are up over the player's own shop.
	internal static bool Up => Net.Versus && Versus.Rules != null && Versus.ShopUp && Game.ShopLoaded && !VersusFixerWindow.IsOpen && !VersusRequestWindow.IsOpen;

	/// The rows of the list, in player order.
	internal static List<VsRow> Rows()
	{
		return Versus.Board.OrderBy((VsRow r) => r.player).ToList();
	}

	/// A short status: morning, open, out on a night trip, working in the shop at night, asleep, offline, run over.
	internal static string Status(VsRow r)
	{
		switch (r.state)
		{
		case "morning":
			return "Morning";
		case "open":
			return "Open";
		case "closed":
			return "Working late";
		case "out":
			return "Out";
		case "night":
			return "Asleep";
		case "offline":
			return "Offline";
		case "over":
			return "Run over";
		case "starting":
		case "loading":
			return "Loading";
		default:
			return r.state ?? "";
		}
	}

	/// The bedtime part of the list, in the ready bar's terms.
	internal static ReadyBar.View View()
	{
		ReadyBar.View view = new ReadyBar.View();
		if (!Up || Versus.Ended)
		{
			return view;
		}
		List<VsRow> list = Versus.Board.Where((VsRow r) => r.state != "offline" && r.state != "over" && r.state != "starting" && r.state != "loading").ToList();
		bool closed = IsClosed();
		view.Active = list.Any((VsRow r) => r.ready) || Versus.LocalReady || closed;
		view.Ready = list.Where((VsRow r) => r.ready).Select((VsRow r) => r.player).ToList();
		view.Needed = list.Count;
		view.SecondsLeft = Versus.SecondsLeft;
		view.Held = Versus.TimerHeld;
		view.LocalReady = Versus.LocalReady;
		view.CanPress = closed;
		return view;
	}

	private static bool IsClosed()
	{
		PlayerStore store = Game.Store;
		return store != null && (int)store.storeState == 0 && !Versus.Ended;
	}
}
