using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProbablyTogether.Systems;
using Object = UnityEngine.Object;

namespace ProbablyTogether.Bots.Scripts;

/// Versus suite: a host and a player each run a shop of their own (water merchant, farmer). The game layer plays solo
/// on every copy; the bedtime waits for every shop or its timer, which closes a lagging shop; the host keeps a
/// hash-checked copy of every save; the board ranks by cash minus debt; the run ends after day 2.
public abstract class VersusBotBase : DayNightBotBase
{
	protected static string Where => "link " + Net.Link + ", game role " + Net.Role + ", versus " + Net.Versus + ", shop up " + Versus.ShopUp + ", day " + DayNightBotBase.Day + " " + DayNightBotBase.State + ", ready " + Versus.LocalReady + ", nights " + Versus.NightsRun + " (forced " + Versus.NightsForced + "), saves confirmed " + Versus.SavesConfirmed + "; board [" + Versus.BoardLine() + "]";

	protected static VsRow RowOf(string spec)
	{
		return Versus.Board.FirstOrDefault((VsRow r) => r.spec == spec);
	}

	protected static VsRow Mine => Versus.Board.FirstOrDefault((VsRow r) => r.player == Net.LocalPlayer);

	protected static bool AllOnDay(int day)
	{
		if (Versus.Board.Count == 2)
		{
			return Versus.Board.All((VsRow r) => r.day == day);
		}
		return false;
	}

	protected void SoloChecks()
	{
		WaitFor("own-shop-up", 240f, () => Versus.ShopUp && Game.ShopLoaded && DayNightBotBase.Day == 1, () => Where);
		Check("the-game-layer-plays-solo", () => !Net.IsOnline && !Net.IsServer && !Net.IsClient && !Net.IsLive && Net.LinkOnline, () => Where);
		Check("the-shop-saves-in-the-run's-folder", () => Paths.Root.Replace('\\', '/').EndsWith("/versus/" + Versus.Rules.run, StringComparison.Ordinal), () => "data folder " + Paths.Root + ", run " + Versus.Rules?.run);
	}

	protected void SetCash(int cash)
	{
		Do("set-own-cash-" + cash, delegate
		{
			DayNightBotBase.Ps.playerCash = cash;
			return "cash " + DayNightBotBase.Ps.playerCash;
		});
		WaitFor("the-board-shows-it", 30f, () => Mine?.cash == cash, () => Where);
	}

	private int nightsBefore;

	protected void CloseAndGoToBed(string day)
	{
		CloseAndGoToBed(day, null);
	}

	/// The same, with more steps once the shop is closed and before the end-day button.
	protected void CloseAndGoToBed(string day, Action whileClosed)
	{
		Do("open-" + day, delegate
		{
			nightsBefore = Versus.NightsRun;
			if ((int)DayNightBotBase.Ps.storeState == 2)
			{
				StoreShutterButton.Instance.OpenShutter();
			}
			return "state " + DayNightBotBase.State;
		});
		OpenOnTheBoard(day);
		Do("clear-queue-" + day, delegate
		{
			DayNightBotBase.Ps.storeClientManager?.clientStack?.Clear();
			return "queue cleared";
		});
		WaitFor("closable-" + day, 20f, () => DayNightBotBase.Ps.CanEndDay(), () => Where);
		Do("close-" + day, delegate
		{
			StoreShutterButton.Instance.EndAndClose();
			return "closing";
		});
		WaitFor("closed-" + day, 20f, () => DayNightBotBase.State == "CLOSED", () => Where);
		ClosedOnTheBoard(day);
		whileClosed?.Invoke();
		Do("end-day-button-" + day, delegate
		{
			return ProbablyTogether.UI.BedMenu.BotEndNight();
		});
		// The last shop to ask ends the wait at once: the night or the run's end follows.
		WaitFor("asked-for-bed-" + day, 15f, () => (Versus.LocalReady && (Mine?.ready ?? false)) || Versus.Ended || Versus.NightsRun > nightsBefore, () => Where);
	}

	/// The host has this shop's open status. The shutter is pressed again while the morning still holds it (a press
	/// right as the morning comes can be dropped).
	protected void OpenOnTheBoard(string day)
	{
		float pressed = 0f;
		BotStep botStep = Step("open-on-the-board-" + day, 20f, delegate(BotStep st)
		{
			st.Detail = Where + "; after " + st.Elapsed.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " s";
			if (DayNightBotBase.State == "OPEN" && Mine?.state == "open")
			{
				return StepStatus.Pass;
			}
			if ((int)DayNightBotBase.Ps.storeState == 2 && st.Elapsed - pressed >= 1f)
			{
				pressed = st.Elapsed;
				StoreShutterButton.Instance.OpenShutter();
			}
			return StepStatus.Running;
		});
		botStep.TimeoutDetail = () => "still not open after 20 s; " + Where;
	}

	/// The host has this shop's closed status, so it takes the ready that follows.
	protected void ClosedOnTheBoard(string day)
	{
		WaitFor("closed-on-the-board-" + day, 20f, () => DayNightBotBase.State == "CLOSED" && Mine?.state == "closed", () => Where);
	}

	private int boardsAtStatus;

	/// Sends this copy's status now and waits for the second board after it: a board the host built once it had the status.
	protected void BoardAfterOurStatus(string name)
	{
		Do(name, delegate
		{
			Versus.SendStatus(force: true);
			boardsAtStatus = Versus.BoardsSeen;
			return "boards so far " + boardsAtStatus;
		});
		WaitFor(name + "-answered", 30f, () => Versus.BoardsSeen >= boardsAtStatus + 2, () => "boards " + Versus.BoardsSeen + " (at our status " + boardsAtStatus + "); " + Where);
	}

	/// The day-1 timer ran out: a start chime, a click at 5 to 1 and one cue as the night starts.
	protected void TimerCueChecks()
	{
		Check("the-timer-cues-played-once-each", () => BedtimeCues.Started >= 1 && BedtimeCues.Ticks == 5 && BedtimeCues.Zero == 1, () => "started " + BedtimeCues.Started + ", one minute " + BedtimeCues.OneMinute + ", ticks " + BedtimeCues.Ticks + ", zero " + BedtimeCues.Zero);
	}

	protected void FinalChecks()
	{
		WaitFor("the-run-ends-after-day-2", 180f, () => Versus.Ended, () => Where);
		Check("ranked-by-cash-minus-debt", () => Versus.Board.Count == 2 && Versus.Board[0].spec == "WATER_MERCHANT" && Versus.Board[1].spec == "FARMER" && Versus.Board[0].Worth > Versus.Board[1].Worth, () => Where);
		Check("no-night-after-the-last-day", () => DayNightBotBase.Day == 2 && Versus.NightsRun == 1, () => Where);
		EndScreenChecks(() => Mine?.spec == "WATER_MERCHANT", () => (Mine?.spec == "WATER_MERCHANT") ? 1 : 2);
	}

	protected static string EndScreen => "end screen " + (ProbablyTogether.UI.VersusEndScreen.Shown.Length > 0 ? ProbablyTogether.UI.VersusEndScreen.Shown : "-") + " (place " + ProbablyTogether.UI.VersusEndScreen.Place + " of " + ProbablyTogether.UI.VersusEndScreen.Count + "), panel " + ((Object)(object)GameOverUIManager.Instance != (Object)null && GameOverUIManager.Instance.IsShowing) + ", summary " + RunSummaryUI.IsOpen + ", standings rows " + ProbablyTogether.UI.VersusEndScreen.StandingsRows + "; " + Where;

	private static string Shot(string dir, string name)
	{
		System.IO.Directory.CreateDirectory(dir);
		string text = dir + "/" + name + ".png";
		UnityEngine.ScreenCapture.CaptureScreenshot(text);
		return "shot " + text;
	}

	/// Test only: the run summary's tab at this place in its row (left to right), as a click on it would.
	private static string ShowTab(int place)
	{
		List<CustomUIElement> tabs = HarmonyLib.AccessTools.Field(typeof(RunSummaryUI), "tabs").GetValue(null) as List<CustomUIElement>;
		if (tabs == null || place >= tabs.Count)
		{
			return "no tab " + place;
		}
		List<CustomUIElement> list = tabs.OrderBy((CustomUIElement t) => t.root.transform.GetSiblingIndex()).ToList();
		int num = tabs.IndexOf(list[place]);
		HarmonyLib.AccessTools.Method(typeof(RunSummaryUI), "SelectPage", (Type[])null, (Type[])null).Invoke(null, new object[1] { num });
		return "tab " + place + " (" + (list[place].text?.text ?? "") + ")";
	}

	/// The run's end screen: the winner's victory or a defeat with this shop's place; its summary has the standings
	/// tab, and Keep playing closes it.
	protected void EndScreenChecks(bool winner, int place)
	{
		EndScreenChecks(() => winner, () => place);
	}

	/// The same, with the expected result read when the checks run (the board is not known while steps are built).
	protected void EndScreenChecks(Func<bool> winner, Func<int> place)
	{
		Func<string> id = () => winner() ? ProbablyTogether.UI.VersusEndScreen.WonId : ProbablyTogether.UI.VersusEndScreen.LostId;
		WaitFor("the-end-screen-is-up", 30f, () => ProbablyTogether.UI.VersusEndScreen.Shown == id() && (Object)(object)GameOverUIManager.Instance != (Object)null && GameOverUIManager.Instance.IsShowing, () => "expected " + id() + "; " + EndScreen);
		Check("our-place-on-the-end-screen", () => ProbablyTogether.UI.VersusEndScreen.Won == winner() && ProbablyTogether.UI.VersusEndScreen.Place == place() && ProbablyTogether.UI.VersusEndScreen.Count == Versus.Board.Count, () => "expected place " + place() + "; " + EndScreen);
		Check("the-panel-names-the-ending", () => GameOverUIManager.Instance.reason != null && ((TMPro.TMP_Text)GameOverUIManager.Instance.reason).text == GameEnding.Get(id())?.GetTitle(), () => "reason '" + ((GameOverUIManager.Instance.reason != null) ? ((TMPro.TMP_Text)GameOverUIManager.Instance.reason).text : "-") + "'; " + EndScreen);
		string shots = (Args.Get("--br-endshots") ?? "").Replace('\\', '/').TrimEnd('/');
		Func<string> who = () => winner() ? "victory" : "defeat";
		if (shots.Length > 0)
		{
			Delay("the-text-types-out", 10f);
			Do("shot-the-panel", () => Shot(shots, who() + "-0-panel"));
			Delay("shot-written", 2f);
		}
		Do("open-the-run-summary", delegate
		{
			GameOverUIManager.Instance.OnMenuButtonClick();
			return EndScreen;
		});
		WaitFor("the-summary-has-the-standings", 10f, () => RunSummaryUI.IsOpen && ProbablyTogether.UI.VersusEndScreen.StandingsRows == Versus.Board.Count, () => EndScreen);
		Check("the-summary-says-keep-playing", () => ProbablyTogether.UI.VersusEndScreen.KeepPlayingNamed, () => EndScreen);
		if (shots.Length > 0)
		{
			for (int i = 0; i < 7; i++)
			{
				int n = i;
				Do("show-tab-" + n, () => ShowTab(n));
				Delay("tab-drawn-" + n, 2f);
				Do("shot-tab-" + n, () => Shot(shots, who() + "-" + (n + 1) + "-tab"));
				Delay("tab-shot-written-" + n, 2f);
			}
		}
		Do("keep-playing", delegate
		{
			RunSummaryUI.Close();
			GameOverUIManager.Instance.ContinuePlayClick();
			return EndScreen;
		});
		Check("the-end-screen-is-gone", () => !GameOverUIManager.Instance.IsShowing, () => EndScreen);
	}
}

public sealed class VersusHost : VersusBotBase
{
	public override string Name => "vs-h";

	public override float TimeoutSeconds => 600f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		Check("rules", () => Versus.Rules.days == 2 && Versus.Rules.bedSeconds == 45 && Versus.Rules.lobbyDay == 1, () => "days " + Versus.Rules.days + ", bed " + Versus.Rules.bedSeconds + ", lobby day " + Versus.Rules.lobbyDay);
		Check("the-timer-counts-game-time-here", () => Versus.BedPace == (int)BotTimeScale.Factor, () => "pace " + Versus.BedPace + ", time scale " + BotTimeScale.Factor);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0 && r.day == 1), () => Where);
		WaitFor("every-start-counted", 60f, () => Versus.Board.All((VsRow r) => r.start > 0), () => Where);
		Check("the-score-counts-stock-at-half-and-from-the-start", () => Versus.Board.All((VsRow r) => r.Worth == r.cash + r.stock / 2 + r.contraband / 4 - r.debt - r.start) && Versus.Rules.mode == "days", () => string.Join("; ", Versus.Board.Select((VsRow r) => r.name + ": cash " + r.cash + ", stock " + r.stock + ", contraband " + r.contraband + ", debt " + r.debt + ", start " + r.start + " -> " + r.Worth)) + "; mode " + Versus.Rules.mode);
		Check("two-different-trades", () => Versus.Row(Net.LocalPlayer)?.spec == "WATER_MERCHANT" && RowOf("FARMER") != null, () => Where);
		SetCash(5000);
		WaitFor("b-cannot-cover-its-service", 60f, () => RowOf("FARMER")?.cash == 3, () => Where);
		CloseAndGoToBed("day1");
		// The host took our ready: it has weighed the bedtime and kept the night back for the farmer.
		Check("the-night-waits-for-b", () => DayNightBotBase.Day == 1 && Versus.NightsRun == 0 && !(RowOf("FARMER")?.ready ?? true) && Versus.SecondsLeft > 0, () => Where + "; " + Versus.SecondsLeft + " s left");
		WaitFor("the-timer-sends-every-shop-to-bed", 120f, () => Versus.NightsRun == 1 && DayNightBotBase.Day == 2, () => Where);
		Check("not-forced", () => Versus.NightsForced == 0, () => Where);
		TimerCueChecks();
		WaitFor("every-shop-on-day-2", 120f, () => AllOnDay(2), () => Where);
		WaitFor("every-day-2-save-copied", 120f, () => Versus.Board.All((VsRow r) => r.InSync && r.copyDay == 2), () => Where);
		Check("the-copies-on-disk-match", delegate
		{
			string text = Versus.RunFolder + "/players";
			if (!System.IO.Directory.Exists(text))
			{
				return false;
			}
			List<string> list = System.IO.Directory.GetFiles(text, "save.es3", SearchOption.AllDirectories).ToList();
			if (list.Count == 2)
			{
				return list.All((string f) => Versus.Board.Any((VsRow r) => r.copyHash == Versus.Hash(File.ReadAllBytes(f))));
			}
			return false;
		}, () => "copies " + string.Join(", ", System.IO.Directory.Exists(Versus.RunFolder + "/players") ? System.IO.Directory.GetFiles(Versus.RunFolder + "/players", "save.es3", SearchOption.AllDirectories) : new string[0]));
		Check("lobby-day-2", () => Versus.Rules.lobbyDay == 2 && !Versus.Ended, () => "lobby day " + Versus.Rules.lobbyDay);
		CloseAndGoToBed("day2");
		FinalChecks();
		Check("run-json-says-ended", () => File.Exists(Versus.RunFolder + "/run.json") && File.ReadAllText(Versus.RunFolder + "/run.json").Contains("\"ended\": true"), () => Versus.RunFolder + "/run.json");
	}
}

/// The farmer: never goes to bed on day 1, so the bedtime timer ends its day; a service its cash cannot cover is
/// skipped that night.
public sealed class VersusB : VersusBotBase
{
	public override string Name => "vs-b";

	public override float TimeoutSeconds => 600f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		Check("the-host's-rules", () => Versus.Rules.days == 2 && Versus.Rules.bedSeconds == 45, () => "days " + Versus.Rules.days + ", bed " + Versus.Rules.bedSeconds);
		SoloChecks();
		Check("own-trade-the-host's-difficulty", () => DayNightBotBase.Ps.startType.ToString() == "FARMER" && NewGameData.Instance != null && NewGameData.Instance.difficultyId == Versus.Rules.difficulty, () => "trade " + DayNightBotBase.Ps.startType.ToString() + ", difficulty " + NewGameData.Instance.difficultyId + " (host's " + Versus.Rules.difficulty + ")");
		SetCash(100);
		Do("tick-a-service-the-cash-cannot-cover", delegate
		{
			StoreService janitorialService = StoreService.GetJanitorialService();
			if (janitorialService == null)
			{
				return "no janitorial service";
			}
			janitorialService.unlocked = true;
			janitorialService.isUsing = true;
			DayNightBotBase.Ps.playerCash = 3;
			return "janitorial ticked at " + janitorialService.cost + ", cash " + DayNightBotBase.Ps.playerCash;
		});
		WaitFor("the-timer-ends-our-day", 240f, () => Versus.NightsRun == 1 && DayNightBotBase.Day == 2, () => Where);
		Check("our-day-was-ended-for-us", () => Versus.NightsForced == 1, () => Where);
		Check("the-night-skipped-what-the-cash-could-not-cover", () => Versus.ServicesSkipped >= 1 && DayNightBotBase.Ps.playerCash >= 0, () => "skipped " + Versus.ServicesSkipped + ", janitorial on " + StoreService.GetJanitorialService()?.isUsing + ", cash " + DayNightBotBase.Ps.playerCash);
		TimerCueChecks();
		WaitFor("the-host-kept-our-day-2-save", 120f, () => Versus.SavesConfirmed >= 1 && (RowOf("FARMER")?.InSync ?? false) && RowOf("FARMER").copyDay == 2, () => Where + "; last answer " + Versus.LastSavedWhy);
		WaitFor("everyone-on-day-2", 120f, () => AllOnDay(2), () => Where);
		CloseAndGoToBed("day2");
		FinalChecks();
	}
}

/// Versus with random trades and perks forced for every player: each copy deals its own, the shops start with what
/// was dealt, and the board shows each shop's own trade. One day.
public abstract class VersusRandomBase : VersusBotBase
{
	protected static string Dealt => "dealt " + (Versus.DealtTrade ?? "-") + " [" + string.Join(",", Versus.DealtPerks ?? new List<string>()) + "]; shop " + (BotProbes.InShop ? DayNightBotBase.Ps.startType.ToString() : "-") + " [" + string.Join(",", (NewGameData.Instance?.startingPerks ?? new List<StartingPerk>()).Select((StartingPerk p) => p.id)) + "]";

	protected void RandomSteps()
	{
		Check("the-rules-deal-both-at-random", () => Versus.Rules.randomTrade && Versus.Rules.randomPerks && Versus.Rules.days == 1, () => "random trade " + Versus.Rules.randomTrade + ", perks " + Versus.Rules.randomPerks + ", days " + Versus.Rules.days);
		SoloChecks();
		Check("this-copy-dealt-its-own", () => Versus.DealtTrade != null && Versus.DealtPerks != null && Versus.DealtPerks.Count > 0, () => Dealt);
		Check("the-shop-has-the-dealt-trade", () => DayNightBotBase.Ps.startType.ToString() == Versus.DealtTrade, () => Dealt);
		Check("the-new-game-had-the-dealt-perks", () => (NewGameData.Instance?.startingPerks ?? new List<StartingPerk>()).Select((StartingPerk p) => p.id).OrderBy((string x) => x).SequenceEqual(Versus.DealtPerks.OrderBy((string x) => x)), () => Dealt);
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		Check("the-board-shows-our-dealt-trade", () => Mine?.spec == Versus.DealtTrade, () => Where + "; " + Dealt);
		CloseAndGoToBed("day1");
		WaitFor("the-run-ends-after-day-1", 180f, () => Versus.Ended, () => Where);
	}
}

public sealed class VersusRandomHost : VersusRandomBase
{
	public override string Name => "vs-rh";

	public override float TimeoutSeconds => 480f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		RandomSteps();
	}
}

public sealed class VersusRandomB : VersusRandomBase
{
	public override string Name => "vs-rb";

	public override float TimeoutSeconds => 480f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		RandomSteps();
	}
}

/// Versus buyout race: the host is far richer, but the player who buys out their shop outright wins at that
/// day's bedtime. The buyout is priced by the lobby's day.
public abstract class VersusBuyoutBase : VersusBotBase
{
	protected void Common(bool buy)
	{
		Check("a-buyout-race", () => Versus.Rules.mode == "buyout" && Versus.Rules.days == 3, () => "mode " + Versus.Rules.mode + ", days " + Versus.Rules.days);
		SoloChecks();
		Check("priced-by-the-lobby's-day", () => DayNightBotBase.Ps.GetStoreBuyPrice() == Versus.BuyPrice() && Versus.BuyPrice() > 0, () => "game's price " + DayNightBotBase.Ps.GetStoreBuyPrice() + ", lobby day price " + Versus.BuyPrice() + " (lobby day " + Versus.Rules.lobbyDay + ")");
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0 && r.start > 0), () => Where);
		if (buy)
		{
			Do("buy-out-the-shop", delegate
			{
				DayNightBotBase.Ps.playerCash = DayNightBotBase.Ps.GetStoreBuyPrice() + 1000;
				DayNightBotBase.Ps.BuyOutStore();
				return "owned " + DayNightBotBase.Ps.IsPropertyPaid + ", cash " + DayNightBotBase.Ps.playerCash;
			});
			WaitFor("the-board-shows-it-owned", 30f, () => Mine?.owned ?? false, () => Where);
			Do("the-landlord's-buyout-ending", delegate
			{
				DayNightBotBase.Ps.ExecuteGameOver("buyout");
				return "skipped " + VersusBuyoutGoesOnPatch.Skipped;
			});
			Check("no-game-victory-screen-at-the-buyout", () => VersusBuyoutGoesOnPatch.Skipped >= 1 && !GameOverUIManager.Instance.IsShowing, () => "skipped " + VersusBuyoutGoesOnPatch.Skipped + "; " + EndScreen);
			Check("no-achievement-written-on-a-test-copy", () => Suppress.TestCopy && Suppress.BlockedAchievements >= 1, () => "test copy " + Suppress.TestCopy + ", blocked " + Suppress.BlockedAchievements);
		}
		else
		{
			SetCash(50000);
		}
		Check("no-end-before-bedtime", () => !Versus.Ended, () => Where);
		CloseAndGoToBed("day1");
		WaitFor("the-run-ends-at-that-bedtime", 180f, () => Versus.Ended, () => Where);
		Check("the-owner-wins-over-the-richer-shop", () => Versus.Board.Count == 2 && Versus.Board[0].owned && !Versus.Board[1].owned && Versus.Board[1].Worth > Versus.Board[0].Worth, () => Where);
		Check("no-night-ran", () => Versus.NightsRun == 0 && DayNightBotBase.Day == 1, () => Where);
		EndScreenChecks(buy, buy ? 1 : 2);
	}
}

public sealed class VersusBuyoutHost : VersusBuyoutBase
{
	public override string Name => "vs-bh";

	public override float TimeoutSeconds => 480f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		Common(buy: false);
	}
}

public sealed class VersusBuyoutB : VersusBuyoutBase
{
	public override string Name => "vs-bb";

	public override float TimeoutSeconds => 480f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		Common(buy: true);
	}
}

/// Versus fixer: the contact is in the phone book from day 1 and opens its window; a hire pays up front, is refused
/// (and paid back) for a shop in its first days, for a second job against the same rival on the same day, and for too
/// little standing; a hire the host takes reaches the target's copy as a job and raises the buyer's standing.
public abstract class VersusFixerBase : VersusBotBase
{
	protected static string Fx => "fixer: in book " + VersusFixerPhone.InBook + ", window " + ProbablyTogether.UI.VersusFixerWindow.IsOpen + " (opened " + ProbablyTogether.UI.VersusFixerWindow.Opened + ", target " + ProbablyTogether.UI.VersusFixerWindow.Target + "), ok " + VersusFixer.HiresOk + ", refused " + VersusFixer.HiresRefused + ", jobs " + VersusFixer.JobsReceived + ", last '" + VersusFixer.LastAnswer + "', cash " + (BotProbes.InShop ? DayNightBotBase.Ps.playerCash : 0) + ", black market " + VersusFixer.Standing(VersusFixer.BlackMarket) + "; " + Where;

	protected static VsRow Host => Versus.Board.FirstOrDefault((VsRow r) => r.player != Net.LocalPlayer);
}

public sealed class VersusFixerHost : VersusFixerBase
{
	public override string Name => "vs-fh";

	public override float TimeoutSeconds => 480f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		SoloChecks();
		Check("not-in-our-phone-book-before-the-go-between", () => !VersusFixerPhone.InBook, () => Fx);
		Do("the-go-between-comes", delegate
		{
			VersusFixerIntro.Finish();
			return "visited";
		});
		WaitFor("the-fixer-is-in-our-phone-book", 15f, () => VersusFixerPhone.InBook, () => Fx);
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		WaitFor("the-buyer-was-refused-in-our-grace-days", 120f, () => System.IO.File.Exists(Paths.Root + "/../../../b/flag-grace-tried"), () => Fx);
		Do("our-shop-is-past-its-first-days", delegate
		{
			StoreStation.Instance.dayCounter = 4;
			return "day " + StoreStation.Instance.dayCounter;
		});
		WaitFor("a-vandal-is-hired-against-us", 120f, () => VersusFixer.JobsReceived == 1 && VersusFixer.Jobs.Count == 1 && VersusFixer.Jobs[0].service == "bm_vandal", () => Fx);
		Check("the-job-is-kept-in-our-run-folder", () => System.IO.File.Exists(Versus.RunFolder + "/jobs.json") && System.IO.File.ReadAllText(Versus.RunFolder + "/jobs.json").Contains("bm_vandal"), () => Versus.RunFolder);
		WaitFor("a-second-job-today-is-refused", 120f, () => VersusFixer.HiresRefused >= 1, () => Fx);
		Check("the-run-records-the-hire", () => System.IO.File.ReadAllText(Versus.RunFolder + "/run.json").Contains("bm_vandal"), () => Versus.RunFolder + "/run.json");
		Check("only-one-job-reached-us", () => VersusFixer.JobsReceived == 1, () => Fx);
	}
}

public sealed class VersusFixerB : VersusFixerBase
{
	public override string Name => "vs-fb";

	public override float TimeoutSeconds => 480f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		Check("not-in-our-phone-book-before-the-go-between", () => !VersusFixerPhone.InBook, () => Fx);
		Do("the-go-between-comes", delegate
		{
			VersusFixerIntro.Finish();
			return "visited";
		});
		WaitFor("the-fixer-is-in-our-phone-book-on-day-1", 15f, () => VersusFixerPhone.InBook, () => Fx);
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		Do("open-the-fixer's-window", delegate
		{
			ProbablyTogether.UI.VersusFixerWindow.Open();
			return Fx;
		});
		WaitFor("the-window-is-up-on-the-rival", 15f, () => ProbablyTogether.UI.VersusFixerWindow.IsOpen && ProbablyTogether.UI.VersusFixerWindow.Target == Host?.player, () => Fx);
		Do("close-it", delegate
		{
			ProbablyTogether.UI.VersusFixerWindow.Close();
			return "closed";
		});
		Do("cash-and-standing", delegate
		{
			DayNightBotBase.Ps.playerCash = 5000;
			StoreReputation storeReputation = DayNightBotBase.Ps.storeReputations.FirstOrDefault((StoreReputation r) => r.factionId == VersusFixer.BlackMarket);
			if (storeReputation != null)
			{
				storeReputation.SetReputation(0);
			}
			return Fx;
		});
		Do("hire-in-the-rival's-first-days", () => VersusFixer.Hire("bm_vandal", Host.player) ?? "taken (wrong)");
		Check("refused-for-the-grace-days-and-nothing-paid", () => (VersusFixer.LastAnswer ?? "").Contains("first") && DayNightBotBase.Ps.playerCash == 5000, () => Fx);
		Do("tell-the-host", delegate
		{
			System.IO.File.WriteAllText(Paths.Root + "/../../flag-grace-tried", "1");
			return Paths.Root + "/../../flag-grace-tried";
		});
		WaitFor("the-rival-is-past-its-first-days", 120f, () => (Host?.day ?? 0) == 4, () => Fx);
		Do("hire-a-vandal", () => VersusFixer.Hire("bm_vandal", Host.player) ?? "sent");
		Check("paid-up-front", () => DayNightBotBase.Ps.playerCash == 4800, () => Fx);
		WaitFor("the-fixer-took-it", 30f, () => VersusFixer.HiresOk == 1 && VersusFixer.LastAnswer == "ok", () => Fx);
		Check("our-black-market-standing-rose", () => VersusFixer.Standing(VersusFixer.BlackMarket) == VersusFixer.StandingGain, () => Fx);
		Do("a-tip-against-the-same-rival-today", () => VersusFixer.Hire("sec_tip", Host.player) ?? "sent (wrong)");
		Check("refused-here-and-nothing-paid", () => (VersusFixer.LastAnswer ?? "").Contains("today") && DayNightBotBase.Ps.playerCash == 4800, () => Fx);
		Do("send-it-to-the-host-anyway", delegate
		{
			DayNightBotBase.Ps.playerCash -= 250;
			Versus.ToHost(VersusFixer.KHire, new MsgVsHire
			{
				service = "sec_tip",
				target = Host.player,
				price = 250
			});
			return "sent past the local check; cash " + DayNightBotBase.Ps.playerCash;
		});
		WaitFor("the-host-refuses-and-pays-back", 30f, () => VersusFixer.HiresRefused >= 1 && DayNightBotBase.Ps.playerCash == 4800, () => Fx);
		Do("a-burglar-without-the-standing", () => VersusFixer.Hire("bm_burglar", Host.player) ?? "sent (wrong)");
		Check("refused-for-standing", () => (VersusFixer.LastAnswer ?? "").Contains("standing") && DayNightBotBase.Ps.playerCash == 4800, () => Fx);
	}
}

/// Versus effects: a host is the target and a player the buyer, one job a night. A burglar's item reaches the buyer's
/// counter at the next opening, marked stolen; vandals leave the target's shop vandalised; a power cut takes its grid
/// power for the night.
public abstract class VersusEffectsBase : VersusBotBase
{
	protected static string Fx => "effects: thefts " + VersusEffects.Thefts + ", stopped " + VersusEffects.Stopped + ", vandalised " + VersusEffects.Vandalised + ", power cuts " + VersusEffects.PowerCuts + ", waiting " + VersusEffects.Waiting + ", delivered " + VersusEffects.Delivered + ", last '" + VersusEffects.LastOutcome + "'; jobs " + VersusFixer.JobsReceived + ", hires ok " + VersusFixer.HiresOk + " ('" + VersusFixer.LastAnswer + "'); " + Where;

	protected static VsRow Rival => Versus.Board.FirstOrDefault((VsRow r) => r.player != Net.LocalPlayer);

	protected static int StolenOnCounter()
	{
		try
		{
			return EmporiumEntry.Instance.GetAllOwnedItems().Count((GameItem i) => i != null && StolenHelper.IsStolenItem(i) && StolenHelper.GetFoundChance(i) >= 50);
		}
		catch
		{
			return -1;
		}
	}
}

public sealed class VersusEffectsHost : VersusEffectsBase
{
	public override string Name => "vs-eh";

	public override float TimeoutSeconds => 900f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		Do("past-our-first-days-no-defences", delegate
		{
			StoreStation.Instance.dayCounter = 4;
			DayNightBotBase.Ps.isSecurityAlarmActive = false;
			StoreService insuranceService = StoreService.GetInsuranceService();
			if (insuranceService != null)
			{
				insuranceService.isUsing = false;
			}
			StoreService cartelProtectionService = StoreService.GetCartelProtectionService();
			if (cartelProtectionService != null)
			{
				cartelProtectionService.isUsing = false;
			}
			return "day " + StoreStation.Instance.dayCounter + ", items " + DayNightBotBase.Ps.GetAllRepoEligibleItems().Count;
		});
		WaitFor("a-burglar-is-hired-against-us", 120f, () => VersusFixer.JobsReceived >= 1, () => Fx);
		CloseAndGoToBed("night1");
		WaitFor("the-burglar-took-something", 120f, () => VersusEffects.Thefts == 1, () => Fx);
		WaitFor("vandals-are-hired-against-us", 120f, () => VersusFixer.JobsReceived >= 2, () => Fx);
		CloseAndGoToBed("night2");
		WaitFor("our-shop-was-vandalised", 120f, () => VersusEffects.Vandalised == 1 && DayNightBotBase.Ps.isVandalized, () => Fx);
		WaitFor("a-power-cut-is-hired-against-us", 120f, () => VersusFixer.JobsReceived >= 3, () => Fx);
		CloseAndGoToBed("night3");
		WaitFor("our-grid-power-was-cut", 120f, () => VersusEffects.PowerCuts == 1, () => Fx);
		WaitFor("still-no-power-the-next-day", 60f, () => DayNightBotBase.Ps.storeState.ToString() == "MORNING" && !DayNightBotBase.Ps.isPowerOn, () => Fx + "; power " + DayNightBotBase.Ps.isPowerOn);
		WaitFor("a-crew-is-hired-against-us", 120f, () => VersusFixer.JobsReceived >= 4, () => Fx);
		CloseAndGoToBed("night4");
		WaitFor("the-crew-took-two-or-three-within-1000", 120f, () => VersusEffects.Thefts == 2, () => Fx);
		Check("no-machine-or-container-taken", () => VersusEffects.TakenMachinesOrContainers == 0, () => "taken " + VersusEffects.TakenMachinesOrContainers);
		Check("crew-haul", () => VersusEffects.LastTakenCount >= 1 && VersusEffects.LastTakenCount <= 3 && VersusEffects.LastTakenValue <= 1000, () => "took " + VersusEffects.LastTakenCount + " item(s) worth " + VersusEffects.LastTakenValue);
		WaitFor("power-back-after-the-next-night", 120f, () => DayNightBotBase.Ps.storeState.ToString() == "MORNING" && (DayNightBotBase.Ps.isPowerOn || !(StoreService.GetPowerService()?.isUsing ?? false)), () => "state " + DayNightBotBase.Ps.storeState.ToString() + ", power " + DayNightBotBase.Ps.isPowerOn);
		Check("the-run-records-each-outcome", () => System.IO.File.ReadAllText(Versus.RunFolder + "/run.json").Contains("\"outcome\": \"stolen\"") && System.IO.File.ReadAllText(Versus.RunFolder + "/run.json").Contains("\"outcome\": \"done\""), () => Versus.RunFolder + "/run.json");
	}
}

public sealed class VersusEffectsB : VersusEffectsBase
{
	public override string Name => "vs-eb";

	public override float TimeoutSeconds => 900f;

	private int stolenBefore;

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
				if (storeReputation.factionId == VersusFixer.BlackMarket || storeReputation.factionId == VersusFixer.Revolution)
				{
					storeReputation.SetReputation(60);
				}
			}
			stolenBefore = StolenOnCounter();
			return Fx;
		});
		WaitFor("the-rival-is-past-its-first-days", 120f, () => (Rival?.day ?? 0) >= 4, () => Fx);
		Do("hire-a-burglar", () => VersusFixer.Hire("bm_burglar", Rival.player) ?? "sent");
		WaitFor("the-fixer-took-the-burglary", 30f, () => VersusFixer.HiresOk == 1, () => Fx);
		CloseAndGoToBed("night1");
		WaitFor("the-loot-is-on-its-way", 120f, () => VersusEffects.Waiting >= 1, () => Fx);
		Do("hire-vandals", () => VersusFixer.Hire("bm_vandal", Rival.player) ?? "sent");
		WaitFor("the-fixer-took-the-vandals", 30f, () => VersusFixer.HiresOk == 2, () => Fx);
		CloseAndGoToBed("night2");
		Check("the-loot-is-on-our-counter-hot", () => VersusEffects.Delivered >= 1 && VersusEffects.Waiting == 0 && StolenOnCounter() > stolenBefore, () => Fx + "; hot stolen items " + StolenOnCounter() + " (before " + stolenBefore + ")");
		Do("hire-a-power-cut", () => VersusFixer.Hire("rev_power", Rival.player) ?? "sent");
		WaitFor("the-fixer-took-the-power-cut", 30f, () => VersusFixer.HiresOk == 3, () => Fx);
		CloseAndGoToBed("night3");
		WaitFor("told-the-power-cut-is-done", 120f, () => VersusEffects.LastOutcome == "buyer: done", () => Fx);
		Do("hire-a-crew", () => VersusFixer.Hire("bm_crew", Rival.player) ?? "sent");
		WaitFor("the-fixer-took-the-crew", 30f, () => VersusFixer.HiresOk == 4, () => Fx);
		CloseAndGoToBed("night4");
		WaitFor("told-about-the-crew", 120f, () => VersusEffects.LastOutcome.StartsWith("buyer: ", StringComparison.Ordinal) && VersusEffects.LastOutcome != "buyer: done", () => Fx);
	}
}

/// Test only (rig\versusendshots.ps1, windowed): a host and one player play one day of a buyout race or a Highest Score
/// run that B wins, and each takes a picture of every page of its end screen (--br-endshots=<folder>).
public abstract class VersusEndShotsBase : VersusBotBase
{
	protected void Steps(bool winner)
	{
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0 && r.start > 0), () => Where);
		Do("set-up-the-result", delegate
		{
			bool buyout = Versus.Rules.mode == "buyout";
			if (winner && buyout)
			{
				DayNightBotBase.Ps.playerCash = DayNightBotBase.Ps.GetStoreBuyPrice() + 1000;
				DayNightBotBase.Ps.BuyOutStore();
			}
			else
			{
				DayNightBotBase.Ps.playerCash = winner ? 50000 : (buyout ? 60000 : 20000);
			}
			return "mode " + Versus.Rules.mode + ", cash " + DayNightBotBase.Ps.playerCash + ", owned " + DayNightBotBase.Ps.IsPropertyPaid;
		});
		WaitFor("the-board-hears-it", 30f, () => Mine?.cash == DayNightBotBase.Ps.playerCash && Mine.owned == DayNightBotBase.Ps.IsPropertyPaid, () => Where);
		CloseAndGoToBed("day1");
		WaitFor("the-run-ends", 180f, () => Versus.Ended, () => Where);
		EndScreenChecks(winner, winner ? 1 : 2);
	}
}

public sealed class VersusEndShotsHost : VersusEndShotsBase
{
	public override string Name => "vs-esh";

	public override float TimeoutSeconds => 600f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		Steps(winner: false);
	}
}

public sealed class VersusEndShotsB : VersusEndShotsBase
{
	public override string Name => "vs-esb";

	public override float TimeoutSeconds => 600f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		Steps(winner: true);
	}
}
