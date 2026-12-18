using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Versus fixer's introduction: on each shop's first day the fixer's go-between joins the line early and comes to the
/// counter; the fixer is not in the phone book before the talk and is after it; the visit is kept in the run folder and
/// does not come again, neither the same day (nor after the run folder is read again) nor the next day.
public abstract class VersusFixerIntroBase : VersusBotBase
{
	protected static string Ix => "intro: queued " + VersusFixerIntro.Queued + " (place " + VersusFixerIntro.LastPlace + "), arrived " + VersusFixerIntro.Arrived + ", spoken " + VersusFixerIntro.Spoken + ", introduced " + VersusFixerIntro.Introduced + ", in book " + VersusFixerPhone.InBook + ", contact " + Contact() + ", at the counter " + AtCounter() + ", queue [" + Queue() + "]; " + Where;

	private static string Queue()
	{
		List<StoreClient> list = (BotProbes.InShop ? DayNightBotBase.Ps.storeClientManager?.clientStack : null) ?? new List<StoreClient>();
		return string.Join(",", list.Select((StoreClient c) => (c == null) ? "null" : c.identifier));
	}

	private static string Contact()
	{
		if (!BotProbes.InShop || DayNightBotBase.Ps.PhoneClientDict == null || !DayNightBotBase.Ps.PhoneClientDict.TryGetValue(VersusFixerPhone.Number, out var value) || value == null)
		{
			return "none";
		}
		return value.phoneState.ToString() + (value.dialedBefore ? " dialed" : " not dialed");
	}

	private static StoreClient Visitor()
	{
		if (!BotProbes.InShop)
		{
			return null;
		}
		StoreClientInstance currentClientInstance = DayNightBotBase.Ps.currentClientInstance;
		StoreClient storeClient = (currentClientInstance == null) ? null : currentClientInstance.GetClientBlueprint();
		if (storeClient == null || storeClient.identifier != VersusFixerIntro.VisitorId)
		{
			return null;
		}
		return storeClient;
	}

	private static string AtCounter()
	{
		if (!BotProbes.InShop)
		{
			return "-";
		}
		StoreClientInstance currentClientInstance = DayNightBotBase.Ps.currentClientInstance;
		return ((currentClientInstance == null) ? null : currentClientInstance.GetClientBlueprint()?.identifier) ?? "nobody";
	}

	private static bool InLine()
	{
		return DayNightBotBase.Ps.storeClientManager.clientStack.Any((StoreClient c) => c != null && c.identifier == VersusFixerIntro.VisitorId);
	}

	/// The talk's last line: the game runs its end action when the line is done.
	private static Dialogue LastLine(StoreClient c)
	{
		Dialogue dialogue = c?.mainDialogue;
		int num = 0;
		while (dialogue != null && dialogue.nextDialogue != null && num < 20)
		{
			dialogue = dialogue.nextDialogue;
			num++;
		}
		return dialogue;
	}

	private static int Lines(StoreClient c)
	{
		int num = 0;
		for (Dialogue dialogue = c?.mainDialogue; dialogue != null && num < 20; dialogue = dialogue.nextDialogue)
		{
			num++;
		}
		return num;
	}

	private string fileText = "";

	protected void IntroSteps()
	{
		SoloChecks();
		Check("the-fixer-is-not-in-our-phone-book-yet", () => !VersusFixerPhone.InBook && !VersusFixerIntro.Introduced && (Contact() == "none" || Contact() == "None not dialed"), () => Ix);
		Check("nothing-queued-before-the-opening", () => VersusFixerIntro.Queued == 0 && VersusFixerIntro.Spoken == 0, () => Ix);
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0 && r.day == 1), () => Where);
		Do("open-the-shutter-day-1", delegate
		{
			if (DayNightBotBase.Ps.storeState.ToString() == "MORNING")
			{
				StoreShutterButton.Instance.OpenShutter();
			}
			return "state " + DayNightBotBase.State;
		});
		WaitFor("shop-open-day-1", 20f, () => DayNightBotBase.State == "OPEN", () => Ix);
		Check("the-go-between-is-queued-early", () => VersusFixerIntro.Queued == 1 && InLine() && VersusFixerIntro.LastPlace >= 0 && VersusFixerIntro.LastPlace <= 1 && DayNightBotBase.Ps.storeClientManager.clientStack.IndexOf(VersusFixerIntro.LastVisitor) == VersusFixerIntro.LastPlace, () => Ix);
		Check("a-talk-with-no-trade", () => VersusFixerIntro.LastVisitor != null && VersusFixerIntro.LastVisitor.clientIntent == StoreClient.ClientIntent.DIALOGUE && !VersusFixerIntro.LastVisitor.dismissable && VersusFixerIntro.LastVisitor.nonShootable && Lines(VersusFixerIntro.LastVisitor) >= 4 && LastLine(VersusFixerIntro.LastVisitor)?.endAction != null, () => "lines " + Lines(VersusFixerIntro.LastVisitor) + ", name " + VersusFixerIntro.LastVisitor?.displayName + "; " + Ix);
		Do("only-the-go-between-in-line", delegate
		{
			DayNightBotBase.Ps.storeClientManager.clientStack.RemoveAll((StoreClient c) => c == null || c.identifier != VersusFixerIntro.VisitorId);
			return "queue [" + Queue() + "]";
		});
		WaitFor("nobody-at-the-counter", 20f, () => DayNightBotBase.Ps.currentClientInstance == null, () => Ix);
		Do("ring-the-bell", delegate
		{
			DayNightBotBase.Ps.TryCallNextClient();
			return "at the counter " + AtCounter();
		});
		WaitFor("the-go-between-comes-to-the-counter", 30f, () => Visitor() != null && Visitor().isMainDialogueStarted && VersusFixerIntro.Arrived == 1, () => Ix);
		Check("still-not-in-our-phone-book-mid-talk", () => !VersusFixerPhone.InBook && !VersusFixerIntro.Introduced, () => Ix);
		Do("the-talk-ends", delegate
		{
			Dialogue dialogue = LastLine(Visitor());
			if (dialogue == null)
			{
				return "no last line";
			}
			dialogue.ExecuteEndAction();
			return Ix;
		});
		WaitFor("the-go-between-leaves", 20f, () => Visitor() == null, () => Ix);
		Check("the-fixer-is-in-our-phone-book", () => VersusFixerPhone.InBook && VersusFixerIntro.Introduced && VersusFixerIntro.Spoken == 1 && Contact() == "Regular dialed", () => Ix);
		Check("the-visit-is-kept-in-the-run-folder", delegate
		{
			string path = Versus.RunFolder + "/fixer-intro.json";
			fileText = File.Exists(path) ? File.ReadAllText(path) : "";
			return fileText.Contains(DayNightBotBase.Ps.runID) && DayNightBotBase.Ps.runID.Length > 0;
		}, () => "file '" + fileText + "', run id " + DayNightBotBase.Ps.runID);
		Do("try-to-queue-again", () => VersusFixerIntro.TryQueue(DayNightBotBase.Ps) ? "queued (wrong)" : "refused");
		Do("read-the-run-folder-again-and-try", delegate
		{
			VersusFixerIntro.Forget();
			return VersusFixerIntro.TryQueue(DayNightBotBase.Ps) ? "queued (wrong)" : "refused";
		});
		Check("not-a-second-time-today", () => VersusFixerIntro.Queued == 1 && !InLine() && VersusFixerIntro.Introduced, () => Ix);
		CloseAndGoToBed("day1");
		WaitFor("day-2", 150f, () => Versus.NightsRun == 1 && DayNightBotBase.Day == 2 && DayNightBotBase.State == "MORNING", () => Ix);
		Check("still-in-our-phone-book-on-day-2", () => VersusFixerPhone.InBook && Contact() == "Regular dialed", () => Ix);
		Do("open-the-shutter-day-2", delegate
		{
			StoreShutterButton.Instance.OpenShutter();
			return "state " + DayNightBotBase.State;
		});
		WaitFor("shop-open-day-2", 20f, () => DayNightBotBase.State == "OPEN", () => Ix);
		Check("not-on-day-2", () => VersusFixerIntro.Queued == 1 && VersusFixerIntro.Spoken == 1 && !InLine(), () => Ix);
	}
}

public sealed class VersusFixerIntroHost : VersusFixerIntroBase
{
	public override string Name => "vs-xh";

	public override float TimeoutSeconds => 480f;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		IntroSteps();
	}
}

public sealed class VersusFixerIntroB : VersusFixerIntroBase
{
	public override string Name => "vs-xb";

	public override float TimeoutSeconds => 480f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		IntroSteps();
	}
}
