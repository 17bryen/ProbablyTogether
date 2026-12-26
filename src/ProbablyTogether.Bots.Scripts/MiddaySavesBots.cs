using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ProbablyTogether.Systems;
using Object = UnityEngine.Object;

namespace ProbablyTogether.Bots.Scripts;

public sealed class MiddaySavesProbes : BotProbeSet
{
	public override void Register()
	{
		BotProbes.Add("saves.midday", () => (!Net.IsServer) ? "" : Str(SharedSaves.MiddaySaves));
		BotProbes.Add("saves.block", () => (!Net.IsServer) ? "" : (SharedSaves.BlockReason ?? ""));
		BotProbes.Add("saves.hostbusy", () => (!Net.IsServer) ? "" : Str(MiddaySavesBase.HostBusy));
		BotProbes.Add("saves.reloads", () => (!Net.IsServer) ? "" : Str(ServerMode.Reloads));
	}
}

/// Shared shop, game 1.0.2.2 saves during the day: the host's game saves the open shop while every player is settled,
/// holds its saves while B is not, answers B's Save, and a load of the open shop's save brings both back open.
public abstract class MiddaySavesBase : DayNightBotBase
{
	internal static int HostBusy;

	protected static string SlotFile => Paths.Under(SaveFiles.Slot(DayNightBotBase.Ps.saveSlotId));

	protected static string Field(string name)
	{
		if (!File.Exists(SlotFile))
		{
			return "no file";
		}
		Match match = Regex.Match(File.ReadAllText(SlotFile), "\"" + name + "\":(-?\\d+)");
		return match.Success ? match.Groups[1].Value : "-";
	}

	protected static string Sv => "state " + DayNightBotBase.State + ", day " + DayNightBotBase.Day + ", cash " + DayNightBotBase.Ps?.playerCash + ", block '" + SharedSaves.BlockReason + "', game block '" + AutosaveHelper.GetBlockReason() + "', mid-day saves " + SharedSaves.MiddaySaves + ", asks sent " + SharedSaves.AsksSent + " saved " + SharedSaves.AsksSaved + " refused " + SharedSaves.AsksRefused + " (" + SharedSaves.LastRefusal + "), answer '" + SharedSaves.LastAnswer + "', snapshot loads " + Snapshot.Loads + " ('" + Snapshot.LastReason + "')";

	protected static string SlotText => "slot file " + File.Exists(SlotFile) + ", cash " + Field("playerCash") + ", storeState " + Field("storeState") + ", preview autosave " + (Paths.IndexLoad<SavePreviewData>("preview_" + DayNightBotBase.Ps.saveSlotId, null)?.isAutosave.ToString() ?? "-");

	protected static bool LineEmpty
	{
		get
		{
			PlayerStore ps = DayNightBotBase.Ps;
			return ps.storeClientManager.clientStack.Count == 0 && ps.currentClientInstance == null && !ps.callNextWhenPossible && ps.lockNextBellFlag == 0 && ps.lockShutterButtonFlag == 0;
		}
	}

	protected void EmptyTheLine(string tag)
	{
		Do("clear-the-line-" + tag, delegate
		{
			Net.ToServer("dayNight.bot", new MsgDnBot
			{
				op = "clearqueue"
			});
			return "lab op clearqueue";
		});
		Step("the-line-is-empty-" + tag, 60f, delegate(BotStep st)
		{
			PlayerStore ps = DayNightBotBase.Ps;
			if (LineEmpty)
			{
				return StepStatus.Pass;
			}
			if (Net.IsServer && ps.currentClientInstance != null && ps.lockNextBellFlag == 0)
			{
				ps.TryPlayerDismissCurrentClient(false);
			}
			if (Net.IsServer && ps.storeClientManager.clientStack.Count > 0)
			{
				Net.ToServer("dayNight.bot", new MsgDnBot
				{
					op = "clearqueue"
				});
			}
			st.Detail = "queue " + ps.storeClientManager.clientStack.Count + ", at the counter " + (ps.currentClientInstance != null) + ", bell lock " + ps.lockNextBellFlag + ", shutter lock " + ps.lockShutterButtonFlag;
			return StepStatus.Running;
		});
	}

	protected static string Other => Net.PlayerName(Net.Players.Keys.FirstOrDefault((int k) => k != Net.LocalPlayer));

	protected static string EscapeHotkey()
	{
		EscapeUIManager escapeUIManager = Object.FindObjectOfType<EscapeUIManager>();
		if ((Object)(object)escapeUIManager == (Object)null)
		{
			return "no escape menu";
		}
		escapeUIManager.OnSaveHotkey();
		return "F5";
	}
}

public sealed class MiddaySavesHost : MiddaySavesBase
{
	public override string Name => "md-h";

	public override BotRole Role => BotRole.Any;

	public override float TimeoutSeconds => 720f;

	private int saves;

	private int refused;

	protected override void Build()
	{
		WaitFor("hosting", 240f, () => Net.IsHost && Net.IsLive && DayNightBotBase.Live, () => "role " + Net.Role);
		WaitFor("b-here", 240f, () => ProbablyTogether.Server.PlayerCount >= 2, () => ProbablyTogether.Server.PlayerCount + " player(s)");
		Delay("b-settles", 6f);
		Do("open-click", delegate
		{
			StoreShutterButton.Instance.OnClick();
			return "sent";
		});
		WaitFor("opened", 30f, () => DayNightBotBase.State == "OPEN", () => Sv);
		EmptyTheLine("1");
		WaitFor("every-player-settled", 60f, () => SharedSaves.BlockReason == null && AutosaveHelper.GetBlockReason() == null, () => Sv);
		Do("save-the-open-shop", delegate
		{
			DayNightBotBase.Ps.playerCash = 4444;
			string text = AutosaveHelper.BeginSave();
			return (text == null) ? "saving" : ("refused: " + text);
		});
		WaitFor("saved-open", 20f, () => SharedSaves.MiddaySaves >= 1 && Field("playerCash") == "4444" && Field("storeState") == "1", () => Sv + "; " + SlotText);
		Do("a-snapshot-after-the-save", delegate
		{
			MsgSnapshot msgSnapshot = Snapshot.Capture("lab check");
			return (msgSnapshot == null) ? "no snapshot" : ("snapshot #" + msgSnapshot.seq);
		});
		Check("the-save-is-still-there", () => Field("playerCash") == "4444" && Field("storeState") == "1" && Paths.IndexLoad<SavePreviewData>("preview_" + DayNightBotBase.Ps.saveSlotId, null)?.isAutosave == true, () => SlotText);
		WaitFor("held-while-b-is-busy", 60f, () => (SharedSaves.BlockReason ?? "").StartsWith(Other + ":"), () => Sv);
		Do("try-to-save", delegate
		{
			saves = SharedSaves.MiddaySaves;
			DayNightBotBase.Ps.playerCash = 5555;
			string text = AutosaveHelper.BeginSave();
			return "BeginSave: " + (text ?? "saving") + "; " + EscapeHotkey();
		});
		Delay("nothing-written", 4f);
		Check("not-saved-while-b-is-busy", () => SharedSaves.MiddaySaves == saves && Field("playerCash") == "4444", () => Sv + "; " + SlotText);
		WaitFor("b-settled-again", 60f, () => SharedSaves.BlockReason == null, () => Sv);
		Do("the-host-gets-busy", delegate
		{
			refused = SharedSaves.AsksRefused;
			DayNightBotBase.Ps.lockAllFlag++;
			MiddaySavesBase.HostBusy = 1;
			return "lockAllFlag " + DayNightBotBase.Ps.lockAllFlag;
		});
		WaitFor("b's-ask-refused", 60f, () => SharedSaves.AsksRefused > refused && SharedSaves.LastRefusal.StartsWith("the host:"), () => Sv);
		Do("the-host-is-settled", delegate
		{
			saves = SharedSaves.MiddaySaves;
			DayNightBotBase.Ps.lockAllFlag--;
			MiddaySavesBase.HostBusy = 0;
			return "lockAllFlag " + DayNightBotBase.Ps.lockAllFlag;
		});
		WaitFor("b's-ask-saved", 60f, () => SharedSaves.AsksSaved >= 1 && SharedSaves.MiddaySaves > saves && Field("playerCash") == "5555", () => Sv + "; " + SlotText);
		Do("spend-after-the-save", delegate
		{
			DayNightBotBase.Ps.playerCash = 6666;
			return "6666 not saved";
		});
		Do("load-the-open-shop's-save", () => ServerMode.ReloadInPlace(null, "lab: mid-day save") ?? "reloading");
		WaitFor("loaded-open", 180f, () => ServerMode.Reloads == 1 && ProbablyTogether.Server.ShopReady && DayNightBotBase.Live && DayNightBotBase.State == "OPEN" && DayNightBotBase.Ps.playerCash == 5555 && Net.Players.Count == 2, () => Sv);
		WaitFor("b-back-in", 120f, () => ProbablyTogether.Server.PlayerCount >= 2 && SharedSaves.BlockReason == null, () => Sv);
		Do("day", () => "day " + (day0 = DayNightBotBase.Day));
		EmptyTheLine("2");
		Do("close", delegate
		{
			StoreShutterButton.Instance.EndAndClose();
			return "sent";
		});
		WaitFor("closed", 30f, () => DayNightBotBase.State == "CLOSED", () => Sv);
		Ready("end-day");
		WaitFor("next-morning", 240f, () => DayNightBotBase.Day == day0 + 1 && DayNightBotBase.State == "MORNING" && DayNightBotBase.Live, () => Sv);
		Check("the-night-saved-the-morning", () => Field("storeState") == "2", () => SlotText);
		Delay("b-checks", 20f);
	}
}

public sealed class MiddaySavesB : MiddaySavesBase
{
	public override string Name => "md-b";

	public override BotRole Role => BotRole.Client;

	public override float TimeoutSeconds => 720f;

	private int loads;

	protected override void Build()
	{
		JoinSteps();
		WaitFor("opened-by-host", 240f, () => DayNightBotBase.State == "OPEN", () => Sv);
		WaitServer("the-host-saved-the-open-shop", 120f, (v) => I(v, "saves.midday") >= 1, "saves.midday", "saves.block");
		Do("loads", () => "snapshot loads " + (loads = Snapshot.Loads));
		Do("busy", delegate
		{
			DayNightBotBase.Ps.lockAllFlag++;
			return "lockAllFlag " + DayNightBotBase.Ps.lockAllFlag + "; local reason '" + SharedSaves.LocalReason() + "'";
		});
		WaitServer("the-host-holds-its-saves", 30f, (v) => V(v, "saves.block").StartsWith(Net.PlayerName(Net.LocalPlayer) + ":"), "saves.block");
		Do("ask-while-busy", delegate
		{
			SharedSaves.Ask();
			return Sv;
		});
		Check("not-asked-while-busy-here", () => SharedSaves.AsksSent == 0, () => Sv);
		Delay("the-host-tries", 8f);
		Do("settled", delegate
		{
			DayNightBotBase.Ps.lockAllFlag--;
			return "lockAllFlag " + DayNightBotBase.Ps.lockAllFlag;
		});
		WaitServer("the-host-is-busy", 60f, (v) => V(v, "saves.hostbusy") == "1" && V(v, "saves.block") == "", "saves.hostbusy", "saves.block");
		Do("ask-the-busy-host", delegate
		{
			SharedSaves.LastAnswer = "";
			SharedSaves.Ask();
			return Sv;
		});
		WaitFor("told-why-not", 20f, () => SharedSaves.LastAnswer.StartsWith("the host:"), () => Sv);
		WaitServer("the-host-is-settled", 60f, (v) => V(v, "saves.hostbusy") == "0" && V(v, "saves.block") == "", "saves.hostbusy", "saves.block");
		Do("ask-again", delegate
		{
			SharedSaves.LastAnswer = "";
			SharedSaves.Ask();
			return Sv;
		});
		WaitFor("told-it-saved", 20f, () => SharedSaves.LastAnswer == "saved", () => Sv);
		Check("no-night-snapshot-from-the-day's-saves", () => Snapshot.Loads == loads, () => Sv);
		WaitFor("the-open-shop's-save-loaded-here", 240f, () => DayNightBotBase.Live && Snapshot.LastReason == "reload" && DayNightBotBase.State == "OPEN" && DayNightBotBase.Ps.playerCash == 5555, () => Sv);
		Do("day", () => "day " + (day0 = DayNightBotBase.Day));
		WaitFor("closed-by-host", 240f, () => DayNightBotBase.State == "CLOSED", () => Sv);
		Ready("end-day");
		WaitFor("next-morning", 240f, () => DayNightBotBase.Day == day0 + 1 && DayNightBotBase.State == "MORNING" && DayNightBotBase.Live, () => Sv);
		Check("no-reload-asked", () => Digest.ReloadsAsked == 0 && DayNight.Mismatches == 0, () => "reloads asked " + Digest.ReloadsAsked + ", day/night mismatches " + DayNight.Mismatches);
	}
}
