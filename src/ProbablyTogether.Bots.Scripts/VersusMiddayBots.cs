using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Rival Shops, game 1.0.2.2 saves during the day: B saves its open shop; the host keeps it as B's latest copy while
/// lobby day 1's entry keeps B's morning copy; the night's copy goes into lobby day 2's entry.
public abstract class VersusMiddayBase : VersusBotBase
{
	protected const string BSteam = "76561190000007002";

	protected static int Cash(string file)
	{
		if (!File.Exists(file))
		{
			return -1;
		}
		Match match = Regex.Match(File.ReadAllText(file), "\"playerCash\":(-?\\d+)");
		return match.Success ? int.Parse(match.Groups[1].Value) : -1;
	}

	protected static VsRow BRow => Versus.Rows.FirstOrDefault((VsRow r) => r.steam.ToString() == BSteam);

	protected static string Latest => (BRow == null) ? "" : (Versus.RunFolder + "/players/" + Versus.CopyDir(BRow));

	protected static string InDay(int lobbyDay)
	{
		VersusDays.Day day = (Versus.RunFolder == null) ? null : VersusDays.List(Versus.RunFolder).FirstOrDefault((VersusDays.Day d) => d.LobbyDay == lobbyDay);
		return (day == null || BRow == null) ? "" : (day.Path + "/players/" + Versus.CopyDir(BRow));
	}

	protected static string Copies => "mid-day copies " + Versus.MiddayCopies + "; latest cash " + Cash(Latest + "/save.es3") + " " + (File.Exists(Latest + "/copy.json") ? File.ReadAllText(Latest + "/copy.json").Replace("\n", " ").Replace("  ", "") : "-") + "; day 1 entry cash " + Cash(InDay(1) + "/save.es3") + ", day 2 entry cash " + Cash(InDay(2) + "/save.es3") + "; " + Where;
}

public sealed class VersusMiddayHost : VersusMiddayBase
{
	public override string Name => "vs-mdh";

	public override float TimeoutSeconds => 600f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		WaitFor("b's-mid-day-copy-is-its-latest", 300f, () => Versus.MiddayCopies >= 1 && Cash(Latest + "/save.es3") == 7777 && File.ReadAllText(Latest + "/copy.json").Contains("\"midday\": true"), () => Copies);
		Check("lobby-day-1-keeps-b's-morning-copy", () => Cash(InDay(1) + "/save.es3") > 0 && Cash(InDay(1) + "/save.es3") != 7777, () => Copies);
		CloseAndGoToBed("day1");
		WaitFor("both-day-2-copies", 240f, () => Versus.Rules.lobbyDay == 2 && Versus.Board.All((VsRow r) => r.copyDay == 2 && r.InSync), () => Copies);
		Check("lobby-day-2-holds-b's-night-copy", () => File.Exists(InDay(2) + "/save.es3") && File.ReadAllBytes(InDay(2) + "/save.es3").SequenceEqual(File.ReadAllBytes(Latest + "/save.es3")) && File.ReadAllText(Latest + "/copy.json").Contains("\"midday\": false"), () => Copies);
		Check("lobby-day-1-still-the-morning", () => Cash(InDay(1) + "/save.es3") > 0 && Cash(InDay(1) + "/save.es3") != 7777, () => Copies);
	}
}

public sealed class VersusMiddayB : VersusMiddayBase
{
	public override string Name => "vs-mdb";

	public override float TimeoutSeconds => 600f;

	private int confirmed;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("our-morning-copy", 120f, () => (Mine?.InSync ?? false) && Mine.copyDay == 1, () => Where);
		Do("open", delegate
		{
			StoreShutterButton.Instance.OpenShutter();
			return "opening";
		});
		WaitFor("opened", 30f, () => DayNightBotBase.State == "OPEN", () => Where);
		Step("settled", 60f, delegate(BotStep st)
		{
			PlayerStore ps = DayNightBotBase.Ps;
			ps.storeClientManager?.clientStack?.Clear();
			if (ps.currentClientInstance != null && ps.lockNextBellFlag == 0)
			{
				ps.TryPlayerDismissCurrentClient(false);
			}
			string text = AutosaveHelper.GetBlockReason();
			st.Detail = text ?? "settled";
			return (text == null) ? StepStatus.Pass : StepStatus.Running;
		});
		Do("save-the-open-shop", delegate
		{
			confirmed = Versus.SavesConfirmed;
			DayNightBotBase.Ps.playerCash = 7777;
			return AutosaveHelper.BeginSave() ?? "saving";
		});
		WaitFor("the-host-kept-it", 60f, () => Versus.SavesConfirmed > confirmed && (Mine?.InSync ?? false) && (int)DayNightBotBase.Ps.storeState == 1, () => Where);
		CloseAndGoToBed("day1");
		WaitFor("our-day-2-copy", 240f, () => DayNightBotBase.Day == 2 && (Mine?.InSync ?? false) && Mine.copyDay == 2, () => Where);
	}
}
