using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using ProbablyTogether.Systems;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProbablyTogether.UI;

/// The host's saves from inside the shop: the game's load list with only the shop being played, its drawer of
/// earlier days, and loads that keep every player connected. Return to lobby leaves for the shop's lobby.
internal static class HostSaves
{
	private const string ListWindow = "load_game";

	/// The game's load list is up from the shop, listing this shop alone.
	internal static bool InGame;

	internal static int Opened;

	internal static int Loads;

	internal static int Asked;

	internal static string LastAsk = "";

	internal static string LastLoad = "";

	private static int lobbySlot;

	private static string lobbyRun;

	private static bool lobbyPending;

	internal static int LobbyReturns;

	private static bool exitOk;

	private static bool menuOk;

	/// The local player hosts the shop: a co-op shop's host or a Rival Shops run's.
	internal static bool Hosting
	{
		get
		{
			if (!Game.ShopLoaded)
			{
				return false;
			}
			if (Net.Versus)
			{
				return Net.LinkHost && Versus.RunFolder != null;
			}
			return Net.IsHost && !Net.HostAway && ServerMode.Config != null;
		}
	}

	private static string Norm(string path)
	{
		try
		{
			return Path.GetFullPath(path).Replace('\\', '/').TrimEnd('/');
		}
		catch
		{
			return path ?? "";
		}
	}

	/// The shop is one of the hosted shops, so its lobby can be opened again from the menu.
	internal static bool CanReturnToLobby
	{
		get
		{
			try
			{
				string a = Norm(HostMenu.HostFolder);
				if (Net.Versus)
				{
					DirectoryInfo parent = System.IO.Directory.GetParent(Versus.RunFolder);
					return parent != null && parent.Parent != null && string.Equals(Norm(parent.Parent.FullName), a, StringComparison.OrdinalIgnoreCase);
				}
				return string.Equals(Norm(Paths.Root), a, StringComparison.OrdinalIgnoreCase);
			}
			catch
			{
				return false;
			}
		}
	}

	/// The list's ids while it is up in the shop.
	internal static List<int> Ids()
	{
		List<int> list = new List<int>();
		if (Net.Versus)
		{
			int num = HostRuns.Only(Versus.RunFolder);
			if (num > 0)
			{
				list.Add(num);
			}
		}
		else if (ServerMode.Config != null)
		{
			list.Add(ServerMode.Config.saveSlot);
		}
		return list;
	}

	internal static void OpenInGame()
	{
		EscapeMenu.CloseMenu();
		if (!Hosting)
		{
			return;
		}
		CustomUIManager instance = CustomUIManager.Instance;
		if ((Object)(object)instance == (Object)null || (Object)(object)instance.loadGamePrefab == (Object)null)
		{
			Log.Warn("ui: the save list is not available in the shop (no load list prefab)");
			return;
		}
		try
		{
			InGame = true;
			SaveUIManager.InvalidateCache();
			LoadGameUI.Open();
			CustomUIWindow window = instance.GetWindow(ListWindow);
			LoadGameFrame loadGameFrame = (window != null && window.IsAlive) ? window.root.GetComponent<LoadGameFrame>() : null;
			if ((Object)(object)loadGameFrame == (Object)null)
			{
				InGame = false;
				return;
			}
			if ((Object)(object)loadGameFrame.headerTitle != (Object)null)
			{
				loadGameFrame.headerTitle.text = Lang.Tr("Manage Saves");
			}
			if ((Object)(object)loadGameFrame.discoverButton != (Object)null)
			{
				loadGameFrame.discoverButton.gameObject.SetActive(false);
			}
			Opened++;
			Log.Info("host: the save list is up in the shop (" + string.Join(", ", Ids()) + ")");
		}
		catch (Exception ex)
		{
			InGame = false;
			Log.Warn("host: the save list did not open in the shop: " + ex.Message);
		}
	}

	internal static void Closed()
	{
		InGame = false;
	}

	private static void ShowDialog(string body, Action onConfirm)
	{
		AccessTools.Method(typeof(LoadGameUI), "ShowDialog")?.Invoke(null, new object[4]
		{
			Lang.Tr("Manage Saves"),
			body,
			onConfirm,
			true
		});
	}

	/// Load on the list in the shop: the latest save or an earlier day of this shop.
	internal static void Load(int id, string file)
	{
		NewGameUIElements.PlayClick();
		List<KeyValuePair<string, string>> saved = SavedPlayers(file);
		List<KeyValuePair<string, string>> here = Connected();
		List<string> missing = saved.Where((KeyValuePair<string, string> s) => !here.Any((KeyValuePair<string, string> h) => Same(s, h))).Select((KeyValuePair<string, string> s) => s.Value).ToList();
		List<string> extra = here.Where((KeyValuePair<string, string> h) => !saved.Any((KeyValuePair<string, string> s) => Same(s, h))).Select((KeyValuePair<string, string> h) => h.Value).ToList();
		if (saved.Count > 0 && (missing.Count > 0 || extra.Count > 0))
		{
			List<string> list = new List<string> { Lang.Tr("The players of this save are not the players connected now.") };
			if (missing.Count > 0)
			{
				list.Add(Lang.Trf("Not connected: {0}.", string.Join(", ", missing)));
			}
			if (extra.Count > 0)
			{
				list.Add(Lang.Trf("Not in this save: {0}.", string.Join(", ", extra)));
			}
			list.Add(Lang.Tr("Load it anyway?"));
			Asked++;
			LastAsk = string.Join(" ", list);
			Log.Info("host: the save's players differ from those connected (not connected: " + string.Join(", ", missing) + "; not in the save: " + string.Join(", ", extra) + "): asking first");
			ShowDialog(string.Join("\n\n", list), delegate
			{
				Go(id, file);
			});
			return;
		}
		Go(id, file);
	}

	private static bool Same(KeyValuePair<string, string> a, KeyValuePair<string, string> b)
	{
		if (a.Key.Length > 0 && a.Key != "0" && b.Key.Length > 0 && b.Key != "0")
		{
			return a.Key == b.Key;
		}
		return string.Equals(a.Value, b.Value, StringComparison.OrdinalIgnoreCase);
	}

	/// Steam id and name of every player connected now, the host among them.
	private static List<KeyValuePair<string, string>> Connected()
	{
		if (Net.Versus)
		{
			return Versus.Rows.Where((VsRow r) => r.state != "offline").Select((VsRow r) => new KeyValuePair<string, string>(r.steam.ToString(), r.name ?? "")).ToList();
		}
		return Net.Players.Values.Select((PlayerInfo p) => new KeyValuePair<string, string>(p.SteamId.ToString(), p.Name ?? "")).ToList();
	}

	/// Steam id and name of every player of the save.
	private static List<KeyValuePair<string, string>> SavedPlayers(string file)
	{
		List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
		try
		{
			if (Net.Versus)
			{
				VersusDays.Day day = DayOf(file);
				if (day != null)
				{
					list.AddRange(day.Players);
				}
				return list;
			}
			string path = Paths.Under("shop_" + ServerMode.Config.saveSlot + ".json");
			if (File.Exists(path))
			{
				foreach (JToken item in (JObject.Parse(File.ReadAllText(path))["members"] as JArray) ?? new JArray())
				{
					string text = ((string)item["key"]) ?? "";
					list.Add(new KeyValuePair<string, string>(text.StartsWith("steam:", StringComparison.Ordinal) ? text.Substring(6) : "", ((string)item["name"]) ?? ""));
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn("host: the save's players could not be read: " + ex.Message);
		}
		return list;
	}

	private static VersusDays.Day DayOf(string file)
	{
		string runFolder = Versus.RunFolder;
		if (string.IsNullOrEmpty(file))
		{
			return VersusDays.Current(runFolder);
		}
		return file.StartsWith(VersusDays.FilePrefix, StringComparison.Ordinal) ? VersusDays.Find(runFolder, file.Substring(VersusDays.FilePrefix.Length)) : null;
	}

	private static void Go(int id, string file)
	{
		LoadGameUI.Close();
		InGame = false;
		if (!Hosting)
		{
			return;
		}
		string text;
		if (Net.Versus)
		{
			VersusDays.Day day = DayOf(file);
			text = (day == null) ? "the day is no longer kept" : Versus.HostRollback(day.Name);
		}
		else
		{
			text = ServerMode.ReloadInPlace(file, (file == null) ? "the host loads the latest save" : ("the host loads " + file));
		}
		if (text != null)
		{
			Log.Warn("host: the save did not load: " + text);
			Notices.Show(Lang.Tr("That save could not be loaded."), "host");
			return;
		}
		Loads++;
		LastLoad = file ?? "latest";
	}

	private static ConfirmPanelUIManager Panel => ((Object)(object)StoreUIManager.Instance != (Object)null) ? StoreUIManager.Instance.confirmPanelUIManager : null;

	private static void Confirm(string text, Action yes)
	{
		ConfirmPanelUIManager panel = Panel;
		if ((Object)(object)panel == (Object)null)
		{
			yes();
			return;
		}
		panel.OpenPanel(text, yes, (Action)null, false);
	}

	internal static void AskReturnToLobby()
	{
		EscapeMenu.CloseMenu();
		if (!Hosting || !CanReturnToLobby)
		{
			return;
		}
		Confirm(Lang.Tr("Return to the lobby? The shop starts again from the start of the last day."), ReturnToLobby);
	}

	/// Leaves the shop for the menu, where the shop's lobby opens again.
	internal static void ReturnToLobby()
	{
		if (!Hosting || !CanReturnToLobby)
		{
			return;
		}
		lobbyPending = true;
		LobbyReturns++;
		LoadingScreen.CoverBackToLobby();
		if (Net.Versus)
		{
			lobbyRun = Versus.RunFolder;
			lobbySlot = 0;
			Log.Info("host: back to the lobby of the Rival Shops run in " + lobbyRun);
			Versus.HostToLobby();
			return;
		}
		lobbyRun = null;
		lobbySlot = ServerMode.Config.saveSlot;
		Log.Info("host: back to the lobby of shop " + lobbySlot);
		ServerMode.HostToLobby();
	}

	/// On the menu after Return to lobby: the shop's lobby opens.
	[SystemTick]
	private static void MenuTick()
	{
		if (!lobbyPending || !Ui.AtMenu || Net.Versus || (Object)(object)NewGameData.Instance == (Object)null || (Object)(object)MainMenuUIController.Instance == (Object)null || Core.MenuUpFor < 0.5f)
		{
			return;
		}
		lobbyPending = false;
		string text = HostFlow.OpenLobby(lobbySlot, lobbyRun);
		if (text != null)
		{
			Log.Warn("host: the shop's lobby did not open again: " + text);
			LoadingScreen.BackToLobby = false;
			// The players waiting in it go back to their menu.
			foreach (ProbablyTogether.Server.Peer item in ProbablyTogether.Server.LobbyPeers())
			{
				ProbablyTogether.Server.RefuseLobby(item, Lang.Tr("The host closed the shop."));
			}
			if (!LobbyNet.Hosting && ProbablyTogether.Server.Listening)
			{
				ProbablyTogether.Server.StopListening();
				ProbablyTogether.Server.ResetAfterHost();
				Net.Role = Role.Off;
				Net.LocalPlayer = 0;
				Net.Players.Clear();
			}
		}
	}

	/// The host's Exit asks first: every player is disconnected.
	internal static bool AskExit(EscapeUIManager esc)
	{
		if (exitOk || !Hosting)
		{
			return true;
		}
		try
		{
			esc.CloseEscapeMenu();
		}
		catch
		{
		}
		Confirm(Lang.Tr("Quit the game? Every player is disconnected, and the shop starts again from the start of the last day."), delegate
		{
			exitOk = true;
			esc.OnExit();
		});
		return false;
	}

	/// A Rival Shops host's Main Menu asks first: every player is disconnected.
	internal static bool AskMainMenu(EscapeUIManager esc)
	{
		if (menuOk || !Net.Versus || !Hosting)
		{
			menuOk = false;
			return true;
		}
		try
		{
			esc.CloseEscapeMenu();
		}
		catch
		{
		}
		Confirm(Lang.Tr("Leave for the main menu? Every player is disconnected, and the shop starts again from the start of the last day."), delegate
		{
			menuOk = true;
			esc.OnMainMenu();
		});
		return false;
	}
}

[HarmonyPatch(typeof(LoadGameUI), "OnWindowClosed")]
internal static class HostSavesClosedPatch
{
	private static void Postfix()
	{
		HostSaves.Closed();
	}
}

[HarmonyPatch(typeof(EscapeUIManager), "OnExit")]
internal static class HostSavesExitPatch
{
	private static bool Prefix(EscapeUIManager __instance)
	{
		return HostSaves.AskExit(__instance);
	}
}
