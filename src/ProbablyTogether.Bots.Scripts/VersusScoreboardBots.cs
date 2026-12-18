using System.Collections.Generic;
using System.Linq;
using ProbablyTogether.Systems;
using Kit = ProbablyTogether.UI.Kit;
using VersusScoreboard = ProbablyTogether.UI.VersusScoreboard;

namespace ProbablyTogether.Bots.Scripts;

/// Versus scoreboard: a host and a player each note their cash at the start of day 1, set it and change it, and go
/// to bed. After the night the report screen has a Scoreboard tab; it opens, lists both shops ranked as the board
/// with their cash, trade, perks, yesterday's profit and score, and each copy's yesterday is its own cash change.
public abstract class VersusScoreboardBase : VersusBotBase
{
	protected static string Sx => "scoreboard: tab " + VersusScoreboard.HasTab + ", report up " + VersusScoreboard.ReportUp + ", shown " + VersusScoreboard.IsShown + ", opened " + VersusScoreboard.Opened + "; header '" + VersusScoreboard.Header + "'; rows [" + string.Join(" / ", VersusScoreboard.Rows) + "]; " + Where;

	private int dayOneStart;

	private int dayTwoStart;

	/// The row of a shop as the scoreboard shows it: the rank, then the name.
	protected static string RowText(int index)
	{
		IReadOnlyList<string> rows = VersusScoreboard.Rows;
		return (index < rows.Count) ? rows[index] : "";
	}

	/// The row shows the shop's name, cash, trade, every perk, yesterday's profit and the score, at its rank.
	protected static bool Shows(int index, VsRow r)
	{
		string text = RowText(index);
		string[] cells = text.Split(new string[1] { " | " }, System.StringSplitOptions.None);
		if (cells.Length != 9)
		{
			return false;
		}
		return cells[0] == (index + 1).ToString() && cells[1] == Kit.Name(r.name) && cells[2] == VersusScoreboard.Money(r.cash) && cells[3] == VersusScoreboard.TradeName(r.spec) && VersusScoreboard.PerkNames(r).All((string p) => cells[4].Contains(p)) && cells[5] == VersusScoreboard.Signed(r.pnlYesterday) && cells[7] == VersusScoreboard.Money(r.Worth);
	}

	protected void Steps(int setCash, int change)
	{
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		Do("note-our-cash-at-the-start-of-day-1", delegate
		{
			dayOneStart = DayNightBotBase.Ps.playerCash;
			return "cash " + dayOneStart;
		});
		WaitFor("the-board-counts-the-day-from-it", 30f, () => Mine != null && Mine.day == 1 && Mine.cash - Mine.pnlToday == dayOneStart, () => "start " + dayOneStart + "; " + Where);
		SetCash(setCash);
		Do("change-our-cash", delegate
		{
			DayNightBotBase.Ps.playerCash += change;
			return "cash " + DayNightBotBase.Ps.playerCash;
		});
		WaitFor("today-so-far-on-the-board", 30f, () => Mine != null && Mine.pnlToday == setCash + change - dayOneStart, () => "expected " + (setCash + change - dayOneStart) + "; " + Where);
		Check("no-scoreboard-before-the-report-screen", () => !VersusScoreboard.IsShown, () => Sx);
		CloseAndGoToBed("day1");
		WaitFor("the-night-comes", 240f, () => Versus.NightsRun == 1 && DayNightBotBase.Day == 2, () => Where);
		WaitFor("the-report-screen-has-the-tab", 60f, () => VersusScoreboard.ReportUp && VersusScoreboard.HasTab, () => Sx);
		// The morning report has run the night's actions: the cash is the day's start.
		Do("note-our-cash-at-the-start-of-day-2", delegate
		{
			dayTwoStart = DayNightBotBase.Ps.playerCash;
			return "cash " + dayTwoStart + " (day 1 started at " + dayOneStart + ")";
		});
		Check("on-the-nightly-report-not-the-scoreboard", () => !VersusScoreboard.IsShown && AdvCalendarUIManager.Instance.nightlyReportSection.activeSelf, () => Sx);
		WaitFor("yesterday-is-our-own-cash-change", 30f, () => Mine != null && Mine.day == 2 && Mine.pnlYesterday == dayTwoStart - dayOneStart, () => "expected " + (dayTwoStart - dayOneStart) + " (" + dayOneStart + " -> " + dayTwoStart + "); " + Where);
		Check("today-starts-from-the-morning", () => Mine.cash - Mine.pnlToday == dayTwoStart, () => "day 2 start " + dayTwoStart + "; " + Where);
		Do("open-the-tab", () => VersusScoreboard.Open() ? "open" : ("not open; " + Sx));
		WaitFor("it-opens", 10f, () => VersusScoreboard.IsShown && VersusScoreboard.Opened >= 1 && !AdvCalendarUIManager.Instance.nightlyReportSection.activeSelf, () => Sx);
		Check("each-shop-has-perks-to-show", () => Versus.Board.All((VsRow r) => r.perks != null && r.perks.Count > 0), () => Where);
		WaitFor("both-shops-ranked-with-cash-trade-perks-yesterday-score", 15f, () => VersusScoreboard.Rows.Count == 2 && Versus.Board.Count == 2 && Shows(0, Versus.Board[0]) && Shows(1, Versus.Board[1]), () => Sx);
		Check("the-header-has-the-run-day-and-mode", () => VersusScoreboard.Header.Contains(Kit.Name(Versus.Rules.name)) && VersusScoreboard.Header.Contains(Versus.Rules.days.ToString()), () => Sx);
		Do("back-to-the-report", delegate
		{
			VersusScoreboard.Close();
			return Sx;
		});
		Check("closed-on-the-nightly-report", () => !VersusScoreboard.IsShown && VersusScoreboard.ReportUp && AdvCalendarUIManager.Instance.nightlyReportSection.activeSelf, () => Sx);
	}
}

public sealed class VersusScoreboardHost : VersusScoreboardBase
{
	public override string Name => "vs-sch";

	public override float TimeoutSeconds => 600f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		Check("a-days-race", () => Versus.Rules.mode == "days" && Versus.Rules.days >= 2, () => "mode " + Versus.Rules.mode + ", days " + Versus.Rules.days);
		Steps(5000, 1234);
	}
}

public sealed class VersusScoreboardB : VersusScoreboardBase
{
	public override string Name => "vs-scb";

	public override float TimeoutSeconds => 600f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		Steps(9000, -700);
	}
}
