using System;
using System.IO;
using System.Linq;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Versus run end: a host and a player. After the first night B's run ends and B starts again with the same trade and
/// perks, on the lobby's day, in the old shop's save slot, and walks the next night with the lobby. On day 3 B's run
/// ends again and B stops, keeping its score; bedtime no longer waits for B.
public abstract class VersusRunEndBase : VersusBotBase
{
	protected static string Re => "run end: awaiting " + Versus.AwaitingChoice + ", resets " + Versus.Resets + ", retired " + Versus.Retired + "; " + Where;

	protected void EndOurRun()
	{
		Do("our-run-ends", delegate
		{
			DayNightBotBase.Ps.ExecuteGameOver("rent");
			return "game over (rent)";
		});
		WaitFor("asked-to-stop-or-start-again", 30f, () => Versus.AwaitingChoice, () => Re);
	}
}

public sealed class VersusRunEndHost : VersusRunEndBase
{
	public override string Name => "vs-reh";

	public override float TimeoutSeconds => 600f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		CloseAndGoToBed("day1");
		WaitFor("the-first-night", 120f, () => Versus.NightsRun == 1 && Versus.Rules.lobbyDay == 2, () => Re);
		WaitFor("b-started-again-on-the-lobby's-day", 180f, () => (RowOf("GUNSMITH")?.resets ?? 0) == 1 && RowOf("GUNSMITH").state != "starting" && RowOf("GUNSMITH").day == Versus.Rules.lobbyDay, () => "lobby day " + Versus.Rules.lobbyDay + "; " + Re);
		CloseAndGoToBed("day2");
		WaitFor("b-walks-the-next-night-with-us", 120f, () => Versus.NightsRun == 2 && Versus.Rules.lobbyDay == 3 && RowOf("GUNSMITH")?.day == 3, () => "lobby day " + Versus.Rules.lobbyDay + "; " + Re);
		WaitFor("b-is-out-and-kept", 120f, () => RowOf("GUNSMITH")?.retired ?? false, () => Re);
		CloseAndGoToBed("day3");
		WaitFor("the-night-runs-without-b", 120f, () => Versus.NightsRun == 3 && Versus.Rules.lobbyDay == 4, () => Re);
		Check("b's-row-did-not-move", () => RowOf("GUNSMITH").retired && RowOf("GUNSMITH").state == "over" && RowOf("GUNSMITH").day == 3 && RowOf("GUNSMITH").cash == 777, () => Re);
		Check("run-json-keeps-both", () => File.ReadAllText(Versus.RunFolder + "/run.json").Contains("\"retired\": true") && File.ReadAllText(Versus.RunFolder + "/run.json").Contains("\"resets\": 1"), () => Versus.RunFolder);
	}
}

public sealed class VersusRunEndB : VersusRunEndBase
{
	public override string Name => "vs-reb";

	public override float TimeoutSeconds => 600f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		CloseAndGoToBed("day1");
		WaitFor("the-first-night-came", 120f, () => Versus.NightsRun == 1 && DayNightBotBase.Day == 2 && Versus.Rules.lobbyDay == 2, () => Re);
		SetCash(3333);
		Do("note-our-slot", delegate
		{
			oldSlot = DayNightBotBase.Ps.saveSlotId;
			return "slot " + oldSlot;
		});
		EndOurRun();
		Do("start-again", delegate
		{
			Versus.ChooseReset();
			return Re;
		});
		WaitFor("a-new-shop-on-the-lobby's-day", 120f, () => Versus.ShopUp && Game.ShopLoaded && Versus.Resets == 1 && !Versus.AwaitingChoice && DayNightBotBase.Day == Versus.Rules.lobbyDay && DayNightBotBase.Day == 2, () => "day " + DayNightBotBase.Day + ", lobby day " + Versus.Rules.lobbyDay + "; " + Re);
		Check("counted-from-its-own-first-day", () => Versus.StartDayOf(DayNightBotBase.Ps) == 2 && Versus.ShopDay == 1 && DayNightBotBase.Ps.startingDay == 2, () => "start day " + Versus.StartDayOf(DayNightBotBase.Ps) + ", shop day " + Versus.ShopDay);
		Check("same-trade-and-fresh-cash", () => DayNightBotBase.Ps.startType.ToString() == "GUNSMITH" && DayNightBotBase.Ps.playerCash != 3333, () => Re);
		WaitFor("one-live-save-in-the-old-slot", 30f, () => DayNightBotBase.Ps.saveSlotId == oldSlot && LiveSaves() == 1, () => "slot " + DayNightBotBase.Ps.saveSlotId + " (was " + oldSlot + "), live saves " + LiveSaves());
		WaitFor("a-new-start-is-counted", 60f, () => File.Exists(Versus.RunFolder + "/start.json") && (Mine?.start ?? 0) > 0 && Mine.resets == 1, () => Re);
		CloseAndGoToBed("day2");
		WaitFor("the-next-night-with-the-lobby", 120f, () => Versus.NightsRun == 2 && DayNightBotBase.Day == 3 && DayNightBotBase.Day == Versus.Rules.lobbyDay && Versus.ShopDay == 2, () => "day " + DayNightBotBase.Day + ", lobby day " + Versus.Rules.lobbyDay + ", shop day " + Versus.ShopDay + "; " + Re);
		SetCash(777);
		EndOurRun();
		Do("stop-here", delegate
		{
			Versus.ChooseOut();
			return Re;
		});
		WaitFor("out-on-the-board-with-our-score", 60f, () => Versus.Retired && (Mine?.retired ?? false) && Mine.cash == 777, () => Re);
		WaitFor("the-host-sleeps-without-us", 180f, () => Versus.Board.Where((VsRow r) => r.player != Net.LocalPlayer).All((VsRow r) => r.day == 4), () => Re);
		Check("still-our-score", () => Mine.cash == 777 && Mine.retired && Mine.day == 3, () => Re);
	}

	private int oldSlot = -1;

	private static int LiveSaves()
	{
		return System.IO.Directory.GetFiles(Versus.RunFolder, "save_*.es3").Count((string f) => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), "^save_\\d+\\.es3$"));
	}
}

/// Versus rejoin: B leaves, loses its save, rejoins and gets the host's copy back; then leaves and rejoins with its save
/// and simply continues. B keeps its row on the board.
public abstract class VersusRejoinBase : VersusBotBase
{
	protected static string Rj => "rejoin: restores " + Versus.Restores + ", continues " + Versus.Continues + ", shop up " + Versus.ShopUp + ", client " + Net.ClientState.ToString() + "; " + Where;
}

public sealed class VersusRejoinHost : VersusRejoinBase
{
	public override string Name => "vs-rjh";

	public override float TimeoutSeconds => 720f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		CloseAndGoToBed("day1");
		WaitFor("b's-day-2-copy", 120f, () => (RowOf("GUNSMITH")?.copyDay ?? 0) == 2 && RowOf("GUNSMITH").InSync, () => Rj);
		WaitFor("we-hold-gossip-about-b", 60f, () => VersusGossip.HeldAbout(RowOf("GUNSMITH").player) == 1, () => Rj);
		WaitFor("b-is-back-on-day-2", 360f, () => Versus.Returns >= 1 && RowOf("GUNSMITH")?.state != "offline" && RowOf("GUNSMITH").day == 2 && Versus.Board.Count == 2, () => "returns " + Versus.Returns + "; " + Rj);
		WaitFor("b-is-back-again", 360f, () => Versus.Returns >= 2 && RowOf("GUNSMITH")?.state != "offline" && RowOf("GUNSMITH").day == 2 && Versus.Board.Count == 2, () => "returns " + Versus.Returns + "; " + Rj);
		Do("do-something-worth-gossip", delegate
		{
			VersusGossip.Report("owned");
			return "sent " + VersusGossip.EventsSent;
		});
		// The board shows a new id from its next refresh.
		WaitFor("the-gossip-about-b-moved-to-their-new-id", 10f, () => VersusGossip.HeldAbout(RowOf("GUNSMITH").player) == 1, () => "held about player " + RowOf("GUNSMITH").player + ": " + VersusGossip.HeldAbout(RowOf("GUNSMITH").player) + "; " + Rj);
	}
}

public sealed class VersusRejoinB : VersusRejoinBase
{
	public override string Name => "vs-rjb";

	public override float TimeoutSeconds => 720f;

	private int cashBefore;

	private string folder = "";

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		SetCash(4242);
		CloseAndGoToBed("day1");
		WaitFor("day-2-saved-and-copied", 120f, () => DayNightBotBase.Day == 2 && Versus.SavesConfirmed >= 1 && (Mine?.InSync ?? false) && Mine.copyDay == 2, () => Rj);
		Do("do-something-worth-gossip", delegate
		{
			VersusGossip.Report("owned");
			return "sent " + VersusGossip.EventsSent;
		});
		Do("leave-the-run", delegate
		{
			cashBefore = DayNightBotBase.Ps.playerCash;
			folder = Versus.RunFolder;
			UnityEngine.SceneManagement.SceneManager.LoadScene("EmporiumMenu");
			return "cash " + cashBefore + ", folder " + folder;
		});
		WaitFor("back-on-the-menu", 90f, () => Boot.Scene == "EmporiumMenu" && !Net.Versus && Net.ClientState == ProbablyTogether.ClientState.Idle, () => Rj);
		Do("lose-our-save", delegate
		{
			int num = 0;
			foreach (string item in System.IO.Directory.GetFiles(folder, "save_*.es3"))
			{
				File.Delete(item);
				num++;
			}
			return num + " save file(s) gone";
		});
		Do("rejoin", delegate
		{
			Net.Connect(Args.Join, Args.Password ?? "", Args.Name);
			return "connecting to " + Args.Join;
		});
		WaitFor("the-host's-copy-comes-back", 240f, () => Versus.Restores == 1 && Versus.ShopUp && Game.ShopLoaded && DayNightBotBase.Day == 2, () => Rj);
		Check("the-same-shop", () => DayNightBotBase.Ps.playerCash == cashBefore && DayNightBotBase.Ps.startType.ToString() == "GUNSMITH", () => "cash " + DayNightBotBase.Ps.playerCash + " (was " + cashBefore + "); " + Rj);
		Do("leave-again", delegate
		{
			UnityEngine.SceneManagement.SceneManager.LoadScene("EmporiumMenu");
			return "quit to the menu";
		});
		WaitFor("on-the-menu-again", 90f, () => Boot.Scene == "EmporiumMenu" && !Net.Versus && Net.ClientState == ProbablyTogether.ClientState.Idle, () => Rj);
		Do("rejoin-with-our-save", delegate
		{
			Net.Connect(Args.Join, Args.Password ?? "", Args.Name);
			return "connecting";
		});
		WaitFor("continued-from-our-own-save", 240f, () => Versus.Continues == 2 && Versus.Restores == 1 && Versus.ShopUp && Game.ShopLoaded && DayNightBotBase.Day == 2, () => Rj);
		Check("still-the-same-shop", () => DayNightBotBase.Ps.playerCash == cashBefore, () => Rj);
		Do("ask-for-gossip-as-every-morning", delegate
		{
			VersusGossip.Ask();
			return "asked";
		});
		WaitFor("we-hear-of-the-host's-buyout", 20f, () => VersusGossip.EventsHeard >= 1, () => "heard " + VersusGossip.EventsHeard + " (last '" + VersusGossip.LastHeard + "')");
		// The host sends what it holds in order: gossip about us would have come before the host's.
		Check("and-nothing-about-ourselves", () => VersusGossip.EventsHeard == 1 && VersusGossip.LastHeard.StartsWith(Versus.Board.First((VsRow r) => r.player != Net.LocalPlayer).name + " owned", StringComparison.Ordinal), () => "heard " + VersusGossip.EventsHeard + " (last '" + VersusGossip.LastHeard + "')");
	}
}

/// Versus resume, two phases. Phase 1 plays one night and the rig stops every copy. Phase 2: the host continues the
/// newest unfinished run of its folder, with every shop on the board before anyone joins; B rejoins into its own shop.
public abstract class VersusResumeBase : VersusRejoinBase
{
}

public sealed class VersusResumeHost1 : VersusResumeBase
{
	public override string Name => "vs-ruh1";

	public override float TimeoutSeconds => 480f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		SetCash(6161);
		CloseAndGoToBed("day1");
		WaitFor("both-day-2-copies", 120f, () => Versus.Board.All((VsRow r) => r.copyDay == 2 && r.InSync), () => Rj);
	}
}

public sealed class VersusResumeB1 : VersusResumeBase
{
	public override string Name => "vs-rub1";

	public override float TimeoutSeconds => 480f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		SetCash(5151);
		CloseAndGoToBed("day1");
		WaitFor("our-day-2-copy", 120f, () => DayNightBotBase.Day == 2 && (Mine?.InSync ?? false) && Mine.copyDay == 2, () => Rj);
	}
}

public sealed class VersusResumeHost2 : VersusResumeBase
{
	public override string Name => "vs-ruh2";

	public override float TimeoutSeconds => 480f;

	protected override void Build()
	{
		WaitFor("the-run-continues", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null && Versus.Rules.lobbyDay == 2, () => "lobby day " + Versus.Rules?.lobbyDay + "; " + Rj);
		Check("both-shops-on-the-board-already", () => Versus.Board.Count >= 1 && (RowOf("GUNSMITH")?.state ?? "") == "offline", () => Rj);
		WaitFor("our-own-shop-continues", 120f, () => Versus.ShopUp && Game.ShopLoaded && DayNightBotBase.Day == 2 && Versus.Continues == 1, () => Rj);
		Check("our-cash-from-before", () => DayNightBotBase.Ps.playerCash < 6161 + 2000 && DayNightBotBase.Ps.playerCash > 6161 - 2000, () => "cash " + DayNightBotBase.Ps.playerCash);
		WaitFor("b-is-back", 180f, () => RowOf("GUNSMITH")?.state != "offline" && RowOf("GUNSMITH").day == 2 && Versus.Board.Count == 2, () => Rj);
	}
}

public sealed class VersusResumeB2 : VersusResumeBase
{
	public override string Name => "vs-rub2";

	public override float TimeoutSeconds => 480f;

	protected override void Build()
	{
		WaitFor("joined-the-continued-run", 120f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null && Versus.Rules.lobbyDay == 2, () => Rj);
		WaitFor("our-own-shop-continues", 120f, () => Versus.ShopUp && Game.ShopLoaded && DayNightBotBase.Day == 2 && Versus.Continues == 1 && Versus.Restores == 0, () => Rj);
		Check("our-cash-from-before", () => DayNightBotBase.Ps.playerCash < 5151 + 2000 && DayNightBotBase.Ps.playerCash > 5151 - 2000, () => "cash " + DayNightBotBase.Ps.playerCash);
	}
}

/// Versus end cases, two days. C's run ends on day 1 and C freezes their score: C plays on in a new shop that counts
/// for nothing and sleeps with the others; it fails again on day 2 and C keeps the score frozen in another new shop;
/// C gets the defeat screen at the end. The host and B end day 2 on the same score: B, who had the
/// cash for the buyout first, is ranked first although the host joined first.
public abstract class VersusEndCasesBase : VersusRunEndBase
{
	protected const int TieScore = 60000;

	protected static string Tie => "tie: host afford " + (RowOf("WATER_MERCHANT")?.affordSeq ?? -1) + ", b afford " + (RowOf("GUNSMITH")?.affordSeq ?? -1) + ", buy price " + Versus.BuyPrice() + "; " + Re;

	protected void ThreeShops()
	{
		SoloChecks();
		WaitFor("three-shops-on-the-board", 240f, () => Versus.Board.Count == 3 && Versus.Board.All((VsRow r) => r.spec.Length > 0 && r.start > 0), () => Where);
	}

	private string cCopy = "";

	/// C's shop fails again on day 2 and C opens a new one: the day waits for it (its first save reaches the host).
	protected void WaitForCsNewShop()
	{
		WaitFor("c's-day-2-copy-is-in", 120f, () => (RowOf("FARMER")?.copyDay ?? 0) >= 2 && RowOf("FARMER").copyHash.Length > 0, () => "c copy day " + (RowOf("FARMER")?.copyDay ?? 0) + "; " + Re);
		Do("note-c's-copy", delegate
		{
			cCopy = RowOf("FARMER").copyHash;
			return "c copy " + cCopy.Substring(0, Math.Min(12, cCopy.Length));
		});
		WaitFor("c's-new-shop-saved", 180f, () => RowOf("FARMER")?.copyHash != cCopy, () => "c copy " + (RowOf("FARMER")?.copyHash ?? "-") + "; " + Re);
	}

	/// Sets this shop's cash so its score on the board is exactly TieScore (stock, debt and the start stay as they are).
	protected void ScoreExactly()
	{
		WaitFor("our-score-is-the-tie-score", 60f, delegate
		{
			VsRow mine = Mine;
			if (mine == null)
			{
				return false;
			}
			if (mine.Worth == TieScore)
			{
				return true;
			}
			int num = TieScore - (mine.Worth - mine.cash);
			if (DayNightBotBase.Ps.playerCash != num)
			{
				DayNightBotBase.Ps.playerCash = num;
			}
			return false;
		}, () => "score " + (Mine?.Worth ?? 0) + " (cash " + (Mine?.cash ?? 0) + "); " + Tie);
	}
}

public sealed class VersusEndCasesHost : VersusEndCasesBase
{
	public override string Name => "vs-ech";

	public override float TimeoutSeconds => 600f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		Check("a-two-day-run", () => Versus.Rules.days == 2 && Versus.Rules.mode == "days", () => "days " + Versus.Rules.days + ", mode " + Versus.Rules.mode);
		ThreeShops();
		WaitFor("b-had-the-cash-first", 120f, () => (RowOf("GUNSMITH")?.affordSeq ?? 0) > 0, () => Tie);
		Check("we-could-not-afford-it-before-b", () => RowOf("WATER_MERCHANT").affordSeq == 0, () => Tie);
		WaitFor("c-is-out-and-frozen", 120f, () => RowOf("FARMER")?.retired ?? false, () => Re);
		CloseAndGoToBed("day1");
		WaitFor("the-night-runs-without-waiting-for-c", 120f, () => Versus.NightsRun == 1 && Versus.Rules.lobbyDay == 2, () => Re);
		WaitForCsNewShop();
		CloseAndGoToBed("day2", delegate
		{
			ScoreExactly();
			Check("we-had-the-cash-after-b", () => RowOf("WATER_MERCHANT").affordSeq > RowOf("GUNSMITH").affordSeq, () => Tie);
			WaitFor("b-has-the-same-score", 60f, () => RowOf("GUNSMITH")?.Worth == TieScore, () => Tie);
		});
		WaitFor("the-run-ends-after-day-2", 180f, () => Versus.Ended, () => Where);
		Check("the-tie-goes-to-who-had-the-cash-first", () => Versus.Board.Count == 3 && Versus.Board[0].spec == "GUNSMITH" && Versus.Board[1].spec == "WATER_MERCHANT" && Versus.Board[0].Worth == Versus.Board[1].Worth && Versus.Board[2].spec == "FARMER", () => Tie);
		Check("c's-score-stayed-frozen", () => RowOf("FARMER").retired && RowOf("FARMER").cash == 777, () => Re);
		EndScreenChecks(winner: false, place: 2);
	}
}

public sealed class VersusEndCasesB : VersusEndCasesBase
{
	public override string Name => "vs-ecb";

	public override float TimeoutSeconds => 600f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		ThreeShops();
		Do("have-the-cash-for-the-buyout-first", delegate
		{
			DayNightBotBase.Ps.playerCash = Versus.BuyPrice() + 5000;
			return "cash " + DayNightBotBase.Ps.playerCash + ", price " + Versus.BuyPrice();
		});
		WaitFor("the-board-says-we-had-it-first", 60f, () => (Mine?.affordSeq ?? 0) == 1, () => Tie);
		CloseAndGoToBed("day1");
		WaitFor("day-2", 120f, () => Versus.NightsRun == 1 && DayNightBotBase.Day == 2, () => Re);
		WaitForCsNewShop();
		CloseAndGoToBed("day2", delegate
		{
			ScoreExactly();
			WaitFor("the-host-has-the-same-score", 120f, () => RowOf("WATER_MERCHANT")?.Worth == TieScore, () => Tie);
		});
		WaitFor("the-run-ends-after-day-2", 180f, () => Versus.Ended, () => Where);
		Check("we-win-the-tie", () => Versus.Board.Count == 3 && Versus.Board[0].player == Net.LocalPlayer && Versus.Board[0].Worth == Versus.Board[1].Worth, () => Tie);
		EndScreenChecks(winner: true, place: 1);
	}
}

public sealed class VersusEndCasesC : VersusEndCasesBase
{
	public override string Name => "vs-ecc";

	public override float TimeoutSeconds => 600f;

	private int frozen;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		ThreeShops();
		SetCash(777);
		EndOurRun();
		WaitFor("the-first-choice-is-freeze-or-start-over", 10f, () => !Versus.Stopped && ProbablyTogether.UI.VersusRunEndPanel.Visible, () => Re);
		Do("freeze-our-score", delegate
		{
			frozen = Mine?.Worth ?? int.MinValue;
			Versus.ChooseOut();
			return "frozen at " + frozen + "; " + Re;
		});
		WaitFor("a-new-shop-out-of-the-race", 120f, () => Versus.FrozenRestarts == 1 && Versus.Stopped && (Mine?.retired ?? false) && Versus.ShopUp && Game.ShopLoaded && !Versus.AwaitingChoice && DayNightBotBase.Day == 1 && !GameOverUIManager.Instance.IsShowing && !ProbablyTogether.UI.VersusRunEndPanel.Visible, () => "frozen restarts " + Versus.FrozenRestarts + ", panel " + GameOverUIManager.Instance.IsShowing + "; " + Re);
		Do("earn-a-lot-in-the-new-shop", delegate
		{
			DayNightBotBase.Ps.playerCash = 99999;
			return "cash " + DayNightBotBase.Ps.playerCash;
		});
		BoardAfterOurStatus("statuses-go-out");
		Check("the-score-stays-frozen", () => Mine.Worth == frozen && Mine.cash == 777 && Mine.resets == 0, () => "frozen at " + frozen + "; " + Re);
		WaitFor("our-shop-sleeps-with-the-others", 240f, () => Versus.NightsRun == 1 && DayNightBotBase.Day == 2, () => Re);
		Check("still-frozen-on-day-2", () => Mine.Worth == frozen && Mine.retired, () => "frozen at " + frozen + "; " + Re);
		Do("our-shop-fails-again", delegate
		{
			DayNightBotBase.Ps.ExecuteGameOver("rent");
			return "game over (rent)";
		});
		WaitFor("asked-again", 30f, () => Versus.AwaitingChoice && Versus.Stopped && ProbablyTogether.UI.VersusRunEndPanel.Visible, () => Re);
		Do("keep-it-frozen", delegate
		{
			Versus.ChooseOut();
			return Re;
		});
		WaitFor("another-new-shop-on-the-lobby's-day", 120f, () => Versus.FrozenRestarts == 2 && Versus.ShopUp && Game.ShopLoaded && !Versus.AwaitingChoice && DayNightBotBase.Day == 2 && !GameOverUIManager.Instance.IsShowing, () => "frozen restarts " + Versus.FrozenRestarts + "; " + Re);
		BoardAfterOurStatus("the-new-shop's-statuses-go-out");
		Check("the-new-shop-keeps-the-frozen-score", () => Mine.Worth == frozen && Mine.retired && Mine.cash == 777 && Mine.resets == 0, () => "frozen at " + frozen + "; " + Re);
		WaitFor("the-run-ends-after-day-2", 240f, () => Versus.Ended, () => Where);
		EndScreenChecks(winner: false, place: 3);
	}
}
