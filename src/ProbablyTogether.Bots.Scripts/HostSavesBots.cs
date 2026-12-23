using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using ProbablyTogether.Systems;
using ProbablyTogether.UI;
using Object = UnityEngine.Object;

namespace ProbablyTogether.Bots.Scripts;

/// The host's saves in the shop. Co-op: two saves on the morning, the list in the shop holds this shop alone, its
/// drawer holds the earlier saves; Load reloads in place with B connected, an earlier save too; a player list that
/// differs asks first; Return to lobby opens the shop's lobby. Phase 2 loads an earlier save from the menu's drawer.
internal static class SaveListProbe
{
	internal static string Hs => "day " + Game.Day + ", cash " + PlayerStore.Instance?.playerCash + ", list open " + LoadGameUI.IsOpen + " (in the shop " + HostSaves.InGame + "), opened " + HostSaves.Opened + ", loads " + HostSaves.Loads + " (last " + HostSaves.LastLoad + "), asked " + HostSaves.Asked + ", reloads " + ServerMode.Reloads + ", players " + Net.Players.Count + ", role " + Net.Role;

	internal static List<SaveHistoryEntry> Drawer => (Traverse.Create(typeof(LoadGameUI)).Field("expandedHistory").GetValue() as List<SaveHistoryEntry>) ?? new List<SaveHistoryEntry>();

	internal static string DrawerText => string.Join(" | ", Drawer.Select((SaveHistoryEntry h) => h.file + " day " + h.dayCount + " credit " + h.credit));

	internal static void LoadOnList(int id, string file)
	{
		AccessTools.Method(typeof(LoadGameUI), "OnLoadClicked").Invoke(null, new object[3] { id, file, null });
	}

	internal static bool DialogUp
	{
		get
		{
			LoadGameFrame frame = Frame;
			return (Object)(object)frame != (Object)null && (Object)(object)frame.dialogRoot != (Object)null && frame.dialogRoot.activeSelf;
		}
	}

	internal static LoadGameFrame Frame
	{
		get
		{
			CustomUIWindow window = CustomUIManager.Instance?.GetWindow("load_game");
			return (window != null && window.IsAlive) ? window.root.GetComponent<LoadGameFrame>() : null;
		}
	}

	internal static string LobbyText => "client " + Net.ClientState + ", at menu " + Ui.AtMenu + ", lobby up " + Lobby.Up + ", hosting " + LobbyNet.Hosting + ", lobby players [" + string.Join(", ", (LobbyNet.View?.players ?? new List<LobbyPlayer>()).Select((LobbyPlayer p) => p.name + (p.offline ? " offline" : "") + (p.ready ? " ready" : ""))) + "], backs " + LobbyNet.Backs + ", cover ended by '" + LoadingScreen.BackEnded + "' (on the menu " + LoadingScreen.BackCoveredMenu + "), loading " + LoadingScreen.Visible + ", lobby peers " + ProbablyTogether.Server.LobbyPeers().Count;

	/// The other player is in the host's lobby, connected.
	internal static bool OtherInLobby(string steam)
	{
		return LobbyNet.Hosting && ProbablyTogether.Server.LobbyPeers().Any((ProbablyTogether.Server.Peer p) => p.Info.SteamId.ToString() == steam) && (LobbyNet.View?.players.Any((LobbyPlayer p) => p.steam == steam && !p.offline) ?? false);
	}

	/// This player followed the host into the lobby without ever leaving the server.
	internal static bool FollowedIntoLobby => Net.ClientState == ClientState.Lobby && Ui.AtMenu && Lobby.Up && LobbyNet.Backs == 1 && LoadingScreen.BackEnded == "lobby" && LoadingScreen.BackCoveredMenu;

	internal static string ChangeSave()
	{
		HostFlow.ChangeSave();
		return "swapping " + HostFlow.Swapping + ", list " + LoadGameUI.IsOpen + "; " + LobbyText;
	}

	internal static bool ListFromLobby => LoadGameUI.IsOpen && HostFlow.Swapping && !HostPanels.LobbyOpen;

	internal static string ConfirmIfAsked()
	{
		if (DialogUp)
		{
			Frame.dialogConfirm.button.onClick.Invoke();
			return "confirmed";
		}
		return "not asked";
	}

	internal static string OpenEscape()
	{
		EscapeUIManager escapeUIManager = Object.FindObjectOfType<EscapeUIManager>();
		if ((Object)(object)escapeUIManager == (Object)null)
		{
			throw new Exception("no escape menu in the shop");
		}
		escapeUIManager.OpenEscapeMenu();
		return "escape menu opened";
	}

	internal static string CloseEscape()
	{
		EscapeUIManager escapeUIManager = Object.FindObjectOfType<EscapeUIManager>();
		if ((Object)(object)escapeUIManager != (Object)null)
		{
			escapeUIManager.CloseEscapeMenu();
		}
		return "closed";
	}
}

public abstract class HostSavesBase : DayNightBotBase
{
	/// The cash written in a save file of the shop's folder.
	protected static int Cash(string file)
	{
		System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Paths.Under(file)), "\"playerCash\":(-?\\d+)");
		return match.Success ? int.Parse(match.Groups[1].Value) : -1;
	}

	protected static string Hs => SaveListProbe.Hs + ", snapshot loads " + Snapshot.Loads + " (last '" + Snapshot.LastReason + "')";
}

public sealed class HostSavesHost : HostSavesBase
{
	public override string Name => "hs-h";

	public override BotRole Role => BotRole.Any;

	public override float TimeoutSeconds => 600f;

	private int slot;

	private int asked;

	protected override void Build()
	{
		WaitFor("hosting-with-b", 200f, () => Net.IsHost && Net.IsLive && DayNightBotBase.Live && Net.Players.Count == 2, () => Hs);
		Do("two-saves-this-morning", delegate
		{
			slot = DayNightBotBase.Ps.saveSlotId;
			DayNightBotBase.Ps.playerCash = 1111;
			DayNightBotBase.Ps.SaveGame();
			return "slot " + slot + " saved with 1111";
		});
		Delay("a-second-apart", 2f);
		Do("the-second-save", delegate
		{
			DayNightBotBase.Ps.playerCash = 2222;
			DayNightBotBase.Ps.SaveGame();
			DayNightBotBase.Ps.playerCash = 3333;
			return "saved with 2222; 3333 not saved";
		});
		WaitFor("earlier-saves-kept", 20f, () => SaveFiles.LoadHistory(slot).Count >= 1 && SaveFiles.LoadHistory(slot)[0].credit == 1111, () => "history " + SaveFiles.LoadHistory(slot).Count);
		Do("escape-menu", SaveListProbe.OpenEscape);
		Check("manage-saves-and-return-to-lobby-shown", () => EscapeMenu.ManageShown && EscapeMenu.ManageLabel == "Manage Saves" && EscapeMenu.LobbyShown && EscapeMenu.LobbyLabel == "Return to lobby" && EscapeMenu.InviteShown, () => "manage " + EscapeMenu.ManageShown + " '" + EscapeMenu.ManageLabel + "', lobby " + EscapeMenu.LobbyShown + " '" + EscapeMenu.LobbyLabel + "', invite " + EscapeMenu.InviteShown + "; " + EscapeMenu.Layout);
		Do("escape-menu-closed", SaveListProbe.CloseEscape);
		Do("open-manage-saves", delegate
		{
			HostSaves.OpenInGame();
			return Hs;
		});
		WaitFor("the-list-is-up-in-the-shop", 10f, () => LoadGameUI.IsOpen && HostSaves.InGame, () => Hs);
		Check("it-lists-this-shop-alone", () => SaveUIManager.GetOrderedSlotIds().SequenceEqual(new int[1] { slot }), () => "ids " + string.Join(",", SaveUIManager.GetOrderedSlotIds()));
		Check("its-drawer-holds-the-earlier-saves", () => SaveListProbe.Drawer.Count >= 1 && SaveListProbe.Drawer[0].credit == 1111, () => SaveListProbe.DrawerText);
		Do("a-player-on-the-card-who-is-not-here", delegate
		{
			string path = Paths.Under("shop_" + slot + ".json");
			Newtonsoft.Json.Linq.JObject jObject = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path));
			((Newtonsoft.Json.Linq.JArray)jObject["members"]).Add(new Newtonsoft.Json.Linq.JObject
			{
				["key"] = "steam:76561190000009999",
				["name"] = "Ghost"
			});
			File.WriteAllText(path, jObject.ToString());
			asked = HostSaves.Asked;
			SaveListProbe.LoadOnList(slot, null);
			return Hs;
		});
		Check("asked-first", () => HostSaves.Asked == asked + 1 && HostSaves.LastAsk.Contains("Ghost") && SaveListProbe.DialogUp && ServerMode.Reloads == 0, () => "'" + HostSaves.LastAsk + "'; dialog " + SaveListProbe.DialogUp + "; " + Hs);
		Do("load-anyway", delegate
		{
			SaveListProbe.Frame.dialogConfirm.button.onClick.Invoke();
			return Hs;
		});
		WaitFor("the-latest-save-reloads-in-place", 120f, () => ServerMode.Reloads == 1 && ProbablyTogether.Server.ShopReady && DayNightBotBase.Live && DayNightBotBase.Ps.playerCash == 2222 && Net.Players.Count == 2, () => Hs);
		Do("open-manage-saves-again", delegate
		{
			HostSaves.OpenInGame();
			return Hs;
		});
		WaitFor("the-list-is-up-again", 10f, () => LoadGameUI.IsOpen && SaveListProbe.Drawer.Count >= 1, () => Hs + "; " + SaveListProbe.DrawerText);
		Do("load-the-earlier-save", delegate
		{
			SaveHistoryEntry saveHistoryEntry = SaveListProbe.Drawer.First((SaveHistoryEntry h) => h.credit == 1111);
			asked = HostSaves.Asked;
			SaveListProbe.LoadOnList(slot, saveHistoryEntry.file);
			if (SaveListProbe.DialogUp)
			{
				SaveListProbe.Frame.dialogConfirm.button.onClick.Invoke();
			}
			return saveHistoryEntry.file + "; " + Hs;
		});
		WaitFor("the-earlier-save-reloads-in-place", 120f, () => ServerMode.Reloads == 2 && ProbablyTogether.Server.ShopReady && DayNightBotBase.Live && DayNightBotBase.Ps.playerCash == 1111 && Net.Players.Count == 2, () => Hs);
		Delay("b-has-it", 8f);
		Do("return-to-the-lobby", delegate
		{
			HostSaves.ReturnToLobby();
			return Hs;
		});
		WaitFor("in-the-shop's-lobby", 120f, () => Boot.Scene == "EmporiumMenu" && HostFlow.Active && HostPanels.LobbyOpen && LobbyNet.Hosting && HostFlow.Slot == slot, () => "scene " + Boot.Scene + ", flow " + HostFlow.Active + ", lobby " + HostPanels.LobbyOpen + ", hosting " + LobbyNet.Hosting + ", slot " + HostFlow.Slot + "; " + Hs);
		Check("covered-from-the-shop-to-the-lobby", () => LoadingScreen.BackEnded == "lobby" && LoadingScreen.BackCoveredMenu, () => SaveListProbe.LobbyText);
		WaitFor("b-is-in-the-lobby-still-connected", 60f, () => SaveListProbe.OtherInLobby("76561190000007002"), () => SaveListProbe.LobbyText);
		Check("the-earlier-save-is-the-latest-and-the-newer-is-kept", () => Cash(SaveFiles.Slot(slot)) == 1111 && SaveFiles.LoadHistory(slot).Count >= 1 && Cash(SaveFiles.LoadHistory(slot)[0].file) == 2222, () => "latest " + Cash(SaveFiles.Slot(slot)) + "; " + string.Join(" | ", SaveFiles.LoadHistory(slot).Select((SaveHistoryEntry h) => h.file + " " + Cash(h.file))));
		Do("change-save", SaveListProbe.ChangeSave);
		WaitFor("the-list-from-the-lobby", 10f, () => SaveListProbe.ListFromLobby, () => SaveListProbe.LobbyText);
		string morning = null;
		Do("load-the-earlier-morning-into-the-lobby", delegate
		{
			morning = SaveFiles.LoadHistory(slot).First((SaveHistoryEntry h) => Cash(h.file) == 2222).file;
			SaveListProbe.LoadOnList(slot, morning);
			return morning + "; " + SaveListProbe.ConfirmIfAsked();
		});
		WaitFor("the-lobby-holds-it-with-b", 30f, () => HostPanels.LobbyOpen && LobbyNet.Hosting && HostFlow.Swaps == 1 && HostFlow.MorningFile == morning && SaveListProbe.OtherInLobby("76561190000007002"), () => "morning " + HostFlow.MorningFile + "; " + SaveListProbe.LobbyText);
		Do("ready", delegate
		{
			LobbyNet.SetReady(ready: true);
			return SaveListProbe.LobbyText;
		});
		WaitFor("every-player-ready", 60f, () => LobbyNet.AllReady, () => SaveListProbe.LobbyText);
		Do("start-from-the-lobby", delegate
		{
			HostFlow.LobbyStart();
			return SaveListProbe.LobbyText;
		});
		WaitFor("in-the-shop-again-with-b", 180f, () => Net.IsHost && DayNightBotBase.Live && Net.Players.Count == 2 && DayNightBotBase.Ps.playerCash == 2222, () => Hs);
	}
}

public sealed class HostSavesB : HostSavesBase
{
	public override string Name => "hs-b";

	public override BotRole Role => BotRole.Client;

	public override float TimeoutSeconds => 600f;

	protected override void Build()
	{
		JoinSteps();
		WaitFor("the-host's-earlier-save-reloaded-here", 200f, () => DayNightBotBase.Live && Snapshot.LastReason == "reload" && DayNightBotBase.Ps.playerCash == 1111, () => Hs);
		WaitFor("in-the-lobby-with-the-host-still-connected", 200f, () => SaveListProbe.FollowedIntoLobby, () => SaveListProbe.LobbyText);
		WaitFor("still-in-the-lobby-after-the-host-changed-the-save", 120f, () => LobbyNet.ClientSessions >= 2 && Net.ClientState == ClientState.Lobby && Lobby.Up, () => "sessions " + LobbyNet.ClientSessions + "; " + SaveListProbe.LobbyText);
		Do("ready", delegate
		{
			LobbyNet.SetReady(ready: true);
			return SaveListProbe.LobbyText;
		});
		WaitFor("in-the-shop-again", 200f, () => DayNightBotBase.Live && Net.ClientState == ClientState.Ready && DayNightBotBase.Ps.playerCash == 2222, () => Hs + "; " + SaveListProbe.LobbyText);
	}
}

public sealed class HostSavesMenu : HostSavesBase
{
	public override string Name => "hs-h2";

	public override BotRole Role => BotRole.Any;

	public override float TimeoutSeconds => 300f;

	protected override void Build()
	{
		WaitFor("hosting-the-earlier-save-from-the-drawer", 200f, () => Net.IsHost && Net.IsLive && DayNightBotBase.Live && HostFlow.Reached == 1, () => Hs);
		Check("its-cash", () => DayNightBotBase.Ps.playerCash == 2222, () => Hs);
		Check("a-renamed-copy-of-the-shop", delegate
		{
			string path = System.IO.Directory.GetFiles(Paths.Root, "shop_*.json").FirstOrDefault((string f) => File.ReadAllText(f).Contains("\"RenamedCopy\""));
			if (path == null)
			{
				return false;
			}
			int num = int.Parse(Path.GetFileNameWithoutExtension(path).Substring(5));
			return num != DayNightBotBase.Ps.saveSlotId && File.Exists(Paths.Under(SaveFiles.Slot(num))) && SaveFiles.LoadHistory(num).Count >= 1 && (Paths.IndexLoad<SavePreviewData>("preview_" + num, null)?.customName ?? "") == "RenamedCopy";
		}, () => string.Join(", ", System.IO.Directory.GetFiles(Paths.Root, "shop_*.json").Select((string f) => Path.GetFileName(f) + " " + File.ReadAllText(f).Replace("\n", " ").Substring(0, Math.Min(80, File.ReadAllText(f).Length)))));
	}
}

/// Rival Shops: two nights, then the host loads lobby day 2 from the list in the shop: every shop goes back in place,
/// B's newer save kept in its history. Phase 2 loads the oldest kept day from the menu's drawer.
public abstract class VersusSavesBase : VersusBotBase
{
	protected static string Hs => SaveListProbe.Hs;

	protected static string Vs => "lobby day " + Versus.Rules?.lobbyDay + ", rollbacks " + Versus.Rollbacks + " (days rolled back " + VersusDays.RolledBack + ", last " + VersusDays.LastRollback + "), restores " + Versus.Restores + ", days kept " + ((Versus.RunFolder != null) ? string.Join(",", VersusDays.List(Versus.RunFolder).Select((VersusDays.Day d) => d.Name + (d.Frozen ? "*" : ""))) : "-") + "; " + Where + "; cash " + DayNightBotBase.Ps?.playerCash;

	protected static bool Near(int cash, int want)
	{
		return Math.Abs(cash - want) < 2000;
	}
}

public sealed class VersusSavesHost : VersusSavesBase
{
	public override string Name => "vs-svh";

	public override float TimeoutSeconds => 720f;

	private int id;

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		SetCash(6000);
		CloseAndGoToBed("day1");
		WaitFor("both-day-2-copies", 180f, () => Versus.Rules.lobbyDay == 2 && Versus.Board.All((VsRow r) => r.copyDay == 2 && r.InSync), () => Vs);
		SetCash(16000);
		CloseAndGoToBed("day2");
		WaitFor("both-day-3-copies", 180f, () => Versus.Rules.lobbyDay == 3 && Versus.Board.All((VsRow r) => r.copyDay == 3 && r.InSync), () => Vs);
		WaitFor("lobby-days-2-and-3-kept", 30f, () => VersusDays.List(Versus.RunFolder).Count((VersusDays.Day d) => d.LobbyDay == 2 || d.LobbyDay == 3) == 2 && VersusDays.Current(Versus.RunFolder)?.LobbyDay == 3 && VersusDays.Current(Versus.RunFolder).Frozen, () => Vs);
		Check("no-more-than-the-game's-history", () => VersusDays.List(Versus.RunFolder).Count <= Math.Max(1, EmporiumOption.SaveHistoryDays), () => Vs);
		Do("escape-menu", SaveListProbe.OpenEscape);
		Check("manage-saves-and-return-to-lobby-shown", () => EscapeMenu.ManageShown && EscapeMenu.LobbyShown && !EscapeMenu.InviteShown, () => "manage " + EscapeMenu.ManageShown + ", lobby " + EscapeMenu.LobbyShown + ", invite " + EscapeMenu.InviteShown);
		Do("escape-menu-closed", SaveListProbe.CloseEscape);
		Do("open-manage-saves", delegate
		{
			HostSaves.OpenInGame();
			id = SaveUIManager.GetOrderedSlotIds().FirstOrDefault();
			return "id " + id + "; " + Hs;
		});
		WaitFor("the-list-is-up-in-the-shop", 10f, () => LoadGameUI.IsOpen && HostSaves.InGame, () => Hs);
		Check("it-lists-this-run-alone", () => SaveUIManager.GetOrderedSlotIds().Count == 1 && HostRuns.Is(id), () => "ids " + string.Join(",", SaveUIManager.GetOrderedSlotIds()));
		Check("its-drawer-holds-the-earlier-days", () => SaveListProbe.Drawer.Count >= 1 && SaveListProbe.Drawer.Any((SaveHistoryEntry h) => h.dayCount == 2) && SaveListProbe.Drawer.All((SaveHistoryEntry h) => h.dayCount < 3), () => SaveListProbe.DrawerText);
		Do("load-lobby-day-2", delegate
		{
			SaveHistoryEntry saveHistoryEntry = SaveListProbe.Drawer.First((SaveHistoryEntry h) => h.dayCount == 2);
			SaveListProbe.LoadOnList(id, saveHistoryEntry.file);
			return saveHistoryEntry.file + "; asked " + HostSaves.Asked + "; " + Vs;
		});
		Check("the-same-players-so-not-asked", () => HostSaves.Asked == 0, () => HostSaves.LastAsk);
		WaitFor("our-shop-is-back-on-day-2", 120f, () => Versus.Rollbacks == 1 && Versus.ShopUp && Game.ShopLoaded && DayNightBotBase.Day == 2 && Versus.Rules.lobbyDay == 2, () => Vs);
		Check("our-day-2-cash", () => Near(DayNightBotBase.Ps.playerCash, 6000), () => Vs);
		Check("run-json-is-on-day-2", () => File.ReadAllText(Versus.RunFolder + "/run.json").Contains("\"lobbyDay\": 2"), () => Versus.RunFolder);
		Check("our-newer-save-kept-in-the-history", () => System.IO.Directory.GetFiles(Versus.RunFolder, "save_*_day3_*.es3").Length >= 1, () => string.Join(", ", System.IO.Directory.GetFiles(Versus.RunFolder, "save_*.es3").Select(Path.GetFileName)));
		WaitFor("b-is-back-on-day-2", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.day == 2 && r.copyDay == 2 && r.InSync), () => Vs);
		Check("the-current-day-is-day-2", () => VersusDays.Current(Versus.RunFolder)?.LobbyDay == 2, () => Vs);
		Do("return-to-the-lobby", delegate
		{
			HostSaves.ReturnToLobby();
			return SaveListProbe.LobbyText;
		});
		WaitFor("in-the-run's-lobby", 120f, () => Ui.AtMenu && HostFlow.Active && HostPanels.LobbyOpen && LobbyNet.Hosting && (LobbyNet.View?.versus ?? false), () => SaveListProbe.LobbyText);
		Check("covered-from-the-shop-to-the-lobby", () => LoadingScreen.BackEnded == "lobby" && LoadingScreen.BackCoveredMenu, () => SaveListProbe.LobbyText);
		WaitFor("b-is-in-the-lobby-still-connected", 60f, () => SaveListProbe.OtherInLobby("76561190000007002"), () => SaveListProbe.LobbyText);
		Do("change-save", SaveListProbe.ChangeSave);
		WaitFor("the-list-from-the-lobby", 10f, () => SaveListProbe.ListFromLobby, () => SaveListProbe.LobbyText);
		Do("a-new-co-op-shop", delegate
		{
			HostFlow.NewChoice();
			HostPanels.RulesContinue(delegate(HostPanels.Rules r)
			{
				typeof(HostFlow).GetMethod("RulesDone", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Invoke(null, new object[1] { r });
			});
			return SaveListProbe.LobbyText;
		});
		WaitFor("a-new-co-op-lobby-with-b", 30f, () => HostPanels.LobbyOpen && LobbyNet.Hosting && LobbyNet.View != null && !LobbyNet.View.versus && !LobbyNet.View.loaded && SaveListProbe.OtherInLobby("76561190000007002"), () => SaveListProbe.LobbyText);
		Do("change-save-again", SaveListProbe.ChangeSave);
		WaitFor("the-list-from-the-lobby-again", 10f, () => SaveListProbe.ListFromLobby, () => SaveListProbe.LobbyText);
		Do("load-the-run-into-the-lobby", delegate
		{
			int num = SaveUIManager.GetOrderedSlotIds().First(HostRuns.Is);
			SaveListProbe.LoadOnList(num, null);
			return num + "; " + SaveListProbe.ConfirmIfAsked();
		});
		WaitFor("the-run's-lobby-again-with-b", 30f, () => HostPanels.LobbyOpen && LobbyNet.Hosting && LobbyNet.View != null && LobbyNet.View.versus && LobbyNet.View.loaded && HostFlow.Swaps == 1 && SaveListProbe.OtherInLobby("76561190000007002"), () => "swaps " + HostFlow.Swaps + "; " + SaveListProbe.LobbyText);
		Do("ready", delegate
		{
			LobbyNet.SetReady(ready: true);
			return SaveListProbe.LobbyText;
		});
		WaitFor("every-player-ready", 60f, () => LobbyNet.AllReady, () => SaveListProbe.LobbyText);
		Do("start-from-the-lobby", delegate
		{
			HostFlow.LobbyStart();
			return SaveListProbe.LobbyText;
		});
		WaitFor("our-shop-again-on-day-2", 180f, () => Net.Versus && Versus.ShopUp && Game.ShopLoaded && DayNightBotBase.Day == 2, () => Vs);
		WaitFor("b-is-back-in-the-run", 180f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.state != "offline" && r.day == 2), () => Vs);
	}
}

public sealed class VersusSavesB : VersusSavesBase
{
	public override string Name => "vs-svb";

	public override float TimeoutSeconds => 720f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		SetCash(7000);
		CloseAndGoToBed("day1");
		WaitFor("our-day-2-copy", 180f, () => DayNightBotBase.Day == 2 && (Mine?.InSync ?? false) && Mine.copyDay == 2, () => Vs);
		SetCash(17000);
		CloseAndGoToBed("day2");
		WaitFor("our-day-3-copy", 180f, () => DayNightBotBase.Day == 3 && (Mine?.InSync ?? false) && Mine.copyDay == 3, () => Vs);
		WaitFor("the-host-took-us-back-to-day-2", 300f, () => Versus.Restores == 1 && Versus.ShopUp && Game.ShopLoaded && DayNightBotBase.Day == 2 && Versus.Rules.lobbyDay == 2, () => Vs);
		Check("our-day-2-cash", () => Near(DayNightBotBase.Ps.playerCash, 7000), () => Vs);
		Check("our-day-3-save-kept-in-the-history", () => System.IO.Directory.GetFiles(Versus.RunFolder, "save_*_day3_*.es3").Length >= 1, () => string.Join(", ", System.IO.Directory.GetFiles(Versus.RunFolder, "save_*.es3").Select(Path.GetFileName)));
		WaitFor("in-the-lobby-with-the-host-still-connected", 200f, () => SaveListProbe.FollowedIntoLobby, () => SaveListProbe.LobbyText);
		WaitFor("in-the-host's-new-co-op-lobby", 120f, () => LobbyNet.ClientSessions >= 2 && Net.ClientState == ClientState.Lobby && LobbyNet.View != null && !LobbyNet.View.versus, () => "sessions " + LobbyNet.ClientSessions + "; " + SaveListProbe.LobbyText);
		WaitFor("in-the-run's-lobby-again", 120f, () => LobbyNet.ClientSessions >= 3 && Net.ClientState == ClientState.Lobby && LobbyNet.View != null && LobbyNet.View.versus && Lobby.Up, () => "sessions " + LobbyNet.ClientSessions + "; " + SaveListProbe.LobbyText);
		Do("ready", delegate
		{
			LobbyNet.SetReady(ready: true);
			return SaveListProbe.LobbyText;
		});
		WaitFor("our-shop-again-on-day-2", 200f, () => Net.Versus && Versus.ShopUp && Game.ShopLoaded && DayNightBotBase.Day == 2, () => Vs + "; " + SaveListProbe.LobbyText);
	}

}

public sealed class VersusSavesMenu : VersusSavesBase
{
	public override string Name => "vs-svh2";

	public override float TimeoutSeconds => 300f;

	protected override void Build()
	{
		WaitFor("the-run-continues-from-the-drawer's-day", 200f, () => Net.Versus && Net.LinkHost && Versus.Rules != null && VersusDays.RolledBack == 1 && Versus.ShopUp && Game.ShopLoaded && DayNightBotBase.Day == Versus.Rules.lobbyDay, () => Vs);
		Check("not-day-2", () => Versus.Rules.lobbyDay != 2, () => Vs);
		Check("b's-copy-is-of-that-day", () => File.ReadAllText(Versus.RunFolder + "/players/76561190000007002/copy.json").Contains("\"day\": " + Versus.Rules.lobbyDay), () => File.ReadAllText(Versus.RunFolder + "/players/76561190000007002/copy.json"));
		Check("our-cash-of-that-day", () => (Versus.Rules.lobbyDay == 3) ? Near(DayNightBotBase.Ps.playerCash, 16000) : (DayNightBotBase.Ps.playerCash < 6000 - 1000), () => Vs);
		Check("a-renamed-copy-of-the-run-in-its-own-folder", delegate
		{
			string text = Path.GetDirectoryName(Versus.RunFolder);
			string text2 = System.IO.Directory.GetDirectories(text, "vs-*").FirstOrDefault((string d) => File.Exists(d + "/run.json") && File.ReadAllText(d + "/run.json").Contains("\"RenamedCopy\""));
			if (text2 == null || Path.GetFileName(text2) == Versus.Rules.run)
			{
				return false;
			}
			string text3 = Path.GetFileName(text2);
			bool flag = System.IO.Directory.GetFiles(text2 + "/days", "run.json", SearchOption.AllDirectories).All((string f) => File.ReadAllText(f).Contains("\"run\": \"" + text3 + "\"") && File.ReadAllText(f).Contains("\"RenamedCopy\""));
			return flag && File.ReadAllText(text2 + "/run.json").Contains("\"run\": \"" + text3 + "\"") && System.IO.Directory.GetDirectories(text2 + "/players").Length == System.IO.Directory.GetDirectories(Versus.RunFolder + "/players").Length && System.IO.Directory.GetDirectories(text2 + "/days").Length >= 1;
		}, () => string.Join(", ", System.IO.Directory.GetDirectories(Path.GetDirectoryName(Versus.RunFolder), "vs-*").Select(Path.GetFileName)));
	}
}
