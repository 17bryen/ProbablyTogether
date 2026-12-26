using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyTogether.Systems;
using ProbablyTogether.UI;

namespace ProbablyTogether.Bots.Scripts;

/// The night with individual outings: a trip each, both out at once, the ready barrier while anyone is out,
/// no third trip, the night, then the other player opens the next morning.
public abstract class DayNightSoloBase : DayNightBotBase
{
	protected int searches;

	protected void OpenAndClose()
	{
		Do("open-click", delegate
		{
			StoreShutterButton.Instance.OnClick();
			return "dayNight.open sent " + DayNightBotBase.SentOf("dayNight.open");
		});
		WaitFor("opened", 30f, () => DayNightBotBase.State == "OPEN", () => "state " + DayNightBotBase.State);
		WaitFor("shutter-settled", 15f, () => DayNightBotBase.Ps.lockShutterButtonFlag == 0, () => "flag " + DayNightBotBase.Ps.lockShutterButtonFlag);
		Do("queue", delegate
		{
			if (DayNightBotBase.Ps.CanEndDay())
			{
				return "every waiting customer can be sent away";
			}
			Net.ToServer("dayNight.bot", new MsgDnBot
			{
				op = "clearqueue"
			});
			return "a story customer is waiting (cannot be sent away): lab op clearqueue";
		});
		WaitFor("closable", 15f, () => DayNightBotBase.Ps.CanEndDay(), () => "queue " + DayNightBotBase.Ps.storeClientManager.clientStack.Count);
		Do("close", delegate
		{
			StoreShutterButton.Instance.EndAndClose();
			return "dayNight.close sent " + DayNightBotBase.SentOf("dayNight.close");
		});
	}

	protected void ReadyRefused(string name)
	{
		Check(name + "-indicator", delegate
		{
			ReadyBar.View view = DayNight.ReadyView();
			Vars[name] = "can press " + view.CanPress + ", note: " + view.Note;
			return !view.CanPress && ((view.Note ?? "").EndsWith("is still out.", StringComparison.Ordinal) || view.Note == "Come back from tonight's trip first.");
		}, () => Vars.TryGetValue(name, out var value) ? value : "-");
		Do(name, delegate
		{
			DayNight.LastRefusedWhat = "";
			Net.ToServer("dayNight.ready", new MsgDnReady
			{
				ready = true
			});
			return "sent ready past the indicator";
		});
		WaitFor(name + "-refused", 15f, () => DayNight.LastRefusedWhat == "ready" && DayNight.LastRefusedWhy.EndsWith("is still out.", StringComparison.Ordinal), () => "refused " + DayNight.LastRefusedWhat + ": " + DayNight.LastRefusedWhy);
		Check(name + "-not-counted", () => !DayNight.IsReady(Net.LocalPlayer), () => "ready " + string.Join(",", DayNight.ReadyPlayers));
	}

	protected void GoOut(int outAfter)
	{
		Do("door", delegate
		{
			EmporiumEntry.Instance.selectedBackpack = null;
			MapUIManager.Instance.OpenUI();
			return "asked to go out (no backpack); visits left " + DayNightBotBase.Ps.visitLeftTonight;
		});
		WaitFor("private", 20f, () => Outings.Private && TransitUI.IsOpen, () => "private " + Outings.Private + ", map " + TransitUI.IsOpen + ", refused " + DayNight.LastRefusedWhat + ": " + DayNight.LastRefusedWhy);
		WaitServer("server-sees-out", 20f, (IReadOnlyDictionary<string, string> v) => DayNightBotBase.I(v, "out.count") == outAfter, "out.count", "dn.visit");
		Do("travel", delegate
		{
			MapUIManager.Instance.Travel(AfterhourLocation.Get("dumping_ground"));
			return "travelling (dayNight.travel sent " + DayNightBotBase.SentOf("dayNight.travel") + ")";
		});
		WaitFor("at-dumping-ground", 20f, () => DayNightOuting.LocationId == "dumping_ground", () => "at " + DayNightOuting.LocationId);
		int waitingFor = -1;
		Step("search-all", 90f, delegate(BotStep st)
		{
			int scavengingAttempts = DayNightBotBase.Ps.scavengingAttempts;
			if (waitingFor >= 0 && scavengingAttempts < waitingFor)
			{
				return StepStatus.Running;
			}
			if (!ScavHelper.CanScavenge())
			{
				st.Detail = searches + " search(es); wound " + DayNightBotBase.Ps.healthData.woundState + ", " + ((GameInventory)EmporiumEntry.Instance.afterhourInventory).childItems.Count + " item(s) found";
				return StepStatus.Pass;
			}
			ScavHelper.ScavengeDumpingGrounds();
			searches++;
			waitingFor = scavengingAttempts + 1;
			return StepStatus.Running;
		});
	}

	protected void ComeHome(int outAfter)
	{
		Do("return", delegate
		{
			MapUIManager.Instance.ReturnNow();
			return "coming home";
		});
		WaitFor("home", 60f, () => !Outings.Private && DayNightBotBase.Live && DayNightOuting.LocationId == "", () => "private " + Outings.Private + ", live " + DayNightBotBase.Live + ", at " + DayNightOuting.LocationId);
		WaitServer("server-sees-home", 20f, (IReadOnlyDictionary<string, string> v) => DayNightBotBase.I(v, "out.count") == outAfter, "out.count", "dn.visit");
	}

	protected void NightAndAfter(string name)
	{
		WaitFor(name, 150f, () => DayNightBotBase.Live && DayNightBotBase.Day == day0 + 1 && DayNightBotBase.State == "MORNING", () => "day " + DayNightBotBase.Day + ", " + DayNightBotBase.State + ", live " + DayNightBotBase.Live);
		Agree("same-" + name, 30f, "day", "cash", "dn.state", "dn.digest", "dn.ready");
	}
}

public sealed class DayNightSoloA : DayNightSoloBase
{
	public override string Name => "daynight-solo-a";

	public override BotRole Role => BotRole.Client;

	public override float TimeoutSeconds => 600f;

	protected override void Build()
	{
		JoinSteps();
		WaitServer("both-live", 150f, (IReadOnlyDictionary<string, string> v) => DayNightBotBase.I(v, "dn.live") >= 2, "dn.live", "players");
		Check("individual-on", () => Outings.Individual, () => "the server told us individual outings " + Outings.Individual);
		Do("day0", delegate
		{
			day0 = DayNightBotBase.Day;
			return "day " + day0;
		});
		OpenAndClose();
		WaitFor("closed", 20f, () => DayNightBotBase.State == "CLOSED", () => "state " + DayNightBotBase.State);
		Agree("same-close", 20f, "dn.state", "dn.visit", "dn.digest");
		Check("a-trip-each", () => DayNightBotBase.Ps.visitLeftTonight == 2, () => "visits left tonight " + DayNightBotBase.Ps.visitLeftTonight + " with 2 players");
		GoOut(1);
		MarkServer("a-out");
		WaitMark("wait-b-out", "b-out", 120f);
		WaitServer("both-out", 20f, (IReadOnlyDictionary<string, string> v) => DayNightBotBase.I(v, "out.count") == 2 && DayNightBotBase.I(v, "dn.visit") == 0, "out.count", "dn.visit");
		ReadyRefused("ready-while-out");
		ComeHome(1);
		ReadyRefused("ready-while-b-out");
		MarkServer("a-refused");
		WaitServer("b-home", 120f, (IReadOnlyDictionary<string, string> v) => DayNightBotBase.I(v, "out.count") == 0, "out.count", "dn.visit");
		Agree("same-home", 30f, "dn.state", "dn.visit", "dn.digest", "cash");
		Do("third-trip", delegate
		{
			DayNight.LastRefusedWhat = "";
			EmporiumEntry.Instance.selectedBackpack = null;
			MapUIManager.Instance.OpenUI();
			return "asked to go out again with no trips left";
		});
		WaitFor("third-trip-refused", 15f, () => DayNight.LastRefusedWhat == "goOut", () => "refused " + DayNight.LastRefusedWhat + ": " + DayNight.LastRefusedWhy);
		Check("still-home", () => !Outings.Private && DayNightOuting.LocationId == "", () => "private " + Outings.Private + ", at " + DayNightOuting.LocationId);
		Ready("ready");
		WaitFor("ready-seen", 15f, () => DayNight.IsReady(Net.LocalPlayer), () => "ready " + string.Join(",", DayNight.ReadyPlayers) + ", waiting " + string.Join(",", DayNight.WaitingPlayers));
		NightAndAfter("night");
		WaitFor("opened-by-b", 120f, () => DayNightBotBase.State == "OPEN", () => "state " + DayNightBotBase.State);
		Check("a-opened-once", () => DayNightBotBase.SentOf("dayNight.open") == 1, () => "dayNight.open sent " + DayNightBotBase.SentOf("dayNight.open"));
		Agree("same-open-2", 30f, "day", "dn.state", "dn.queue", "dn.digest");
		Check("no-mismatch", () => DayNight.Mismatches == 0, () => "day-night mismatches " + DayNight.Mismatches + ", applied " + DayNight.Applied);
	}
}

public sealed class DayNightSoloB : DayNightSoloBase
{
	private int other;

	public override string Name => "daynight-solo-b";

	public override BotRole Role => BotRole.Client;

	public override float TimeoutSeconds => 600f;

	protected override void Build()
	{
		JoinSteps();
		Do("day0", delegate
		{
			day0 = DayNightBotBase.Day;
			return "day " + day0;
		});
		WaitFor("closed-by-a", 240f, () => DayNightBotBase.State == "CLOSED", () => "state " + DayNightBotBase.State);
		WaitMark("wait-a-out", "a-out", 120f);
		Check("still-in-shop", () => DayNightOuting.LocationId == "" && !Outings.Private && Outings.AnyOut, () => "at '" + DayNightOuting.LocationId + "', private " + Outings.Private + ", out: " + Outings.WhoIsOut());
		ReadyRefused("ready-while-a-out");
		GoOut(2);
		MarkServer("b-out");
		WaitMark("wait-a-refused", "a-refused", 180f);
		ComeHome(0);
		Agree("same-home", 30f, "dn.state", "dn.visit", "dn.digest", "cash");
		WaitFor("a-ready", 120f, () => DayNight.ReadyPlayers.Any((int p) => p != Net.LocalPlayer), () => "ready " + string.Join(",", DayNight.ReadyPlayers));
		Do("other", delegate
		{
			other = DayNight.ReadyPlayers.First((int p) => p != Net.LocalPlayer);
			return "player " + other + " is ready";
		});
		Check("night-waits-for-me", () => DayNightBotBase.Day == day0 && DayNightBotBase.State == "CLOSED" && DayNight.WaitingPlayers.Contains(Net.LocalPlayer), () => "day " + DayNightBotBase.Day + ", " + DayNightBotBase.State + ", waiting " + string.Join(",", DayNight.WaitingPlayers));
		Do("b-ready", delegate
		{
			ReadyBar.Press(ready: true);
			return "the ready indicator's button pressed; dayNight.ready sent " + DayNightBotBase.SentOf("dayNight.ready");
		});
		NightAndAfter("night");
		Do("open-2", delegate
		{
			StoreShutterButton.Instance.OnClick();
			return "dayNight.open sent " + DayNightBotBase.SentOf("dayNight.open") + "; shutter flag " + DayNightBotBase.Ps.lockShutterButtonFlag;
		});
		WaitFor("opened-2", 30f, () => DayNightBotBase.State == "OPEN", () => "state " + DayNightBotBase.State + ", dayNight.open sent " + DayNightBotBase.SentOf("dayNight.open") + ", shutter flag " + DayNightBotBase.Ps.lockShutterButtonFlag + "; last refusal " + DayNight.LastRefusedWhat + ": " + DayNight.LastRefusedWhy);
		Agree("same-open-2", 30f, "day", "dn.state", "dn.queue", "dn.digest");
		Check("no-mismatch", () => DayNight.Mismatches == 0, () => "day-night mismatches " + DayNight.Mismatches + ", applied " + DayNight.Applied);
	}
}
