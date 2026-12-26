using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ProbablyTogether.Systems;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProbablyTogether.UI;

/// Hosting through the game's own screens: setup, the hosted save list, a new shop's rules, then the lobby.
/// While Active the screens use the hosted folder; a shop chosen on the list opens its lobby.
internal static class HostFlow
{
	private const string ListWindow = "load_game";

	private const string DifficultyWindow = "new_game_difficulty";


	/// While on, the data folder is the hosted folder and starting a game hosts it.
	internal static bool Active;

	/// 0 none chosen, -1 a new shop, above 0 the shop in that slot.
	internal static int Slot;

	/// An earlier morning's save to continue from, or null for the latest.
	internal static string MorningFile;

	private static HostPanels.Rules pending;

	/// The new shop's rules give every player a trade of their own.
	internal static bool OwnTrades => pending?.OwnTrades ?? true;

	/// A Rival Shops run being set up on the new shop screen.
	private static HostPanels.VersusRules versusPending;

	/// The lobby up is a Rival Shops run's.
	private static bool lobbyVersus;

	/// The lobby up is a new shop's (else a saved one's).
	private static bool lobbyNew;

	/// The host is in a Rival Shops run's lobby.
	internal static bool VersusFlow => Active && lobbyVersus && LobbyNet.Hosting;

	private static bool syncing;

	private static bool moving;

	private static string last = "";

	private static float idleSince = -1f;

	internal static int Opened;

	internal static int Reached;

	internal static string LastProblem = "";

	private static CustomUIWindow Window(string id)
	{
		try
		{
			CustomUIManager instance = CustomUIManager.Instance;
			CustomUIWindow customUIWindow = ((Object)(object)instance != (Object)null) ? instance.GetWindow(id) : null;
			return (customUIWindow != null && customUIWindow.IsAlive) ? customUIWindow : null;
		}
		catch
		{
			return null;
		}
	}

	private static string ConfigPath => HostMenu.HostFolder + "/server.json";

	private static JObject Config()
	{
		try
		{
			return File.Exists(ConfigPath) ? JObject.Parse(File.ReadAllText(ConfigPath)) : new JObject();
		}
		catch
		{
			return new JObject();
		}
	}

	private static void WriteConfig(JObject cfg)
	{
		File.WriteAllText(ConfigPath, cfg.ToString());
	}

	private static string CardPath(int slot)
	{
		return HostMenu.HostFolder + "/shop_" + slot + ".json";
	}

	private static JObject Card(int slot)
	{
		try
		{
			string path = CardPath(slot);
			return File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : null;
		}
		catch
		{
			return null;
		}
	}

	private static string EndedNote(JObject card)
	{
		string text = (card != null) ? (string)card["ended"] : null;
		if (string.IsNullOrEmpty(text))
		{
			return "";
		}
		return Lang.Trf(" (run ended on day {0}: {1})", ((string)card["endedDay"]) ?? "?", text);
	}

	private static string Strip(string shown)
	{
		int num = (shown ?? "").IndexOf(" (run ended", StringComparison.Ordinal);
		return ((num >= 0) ? shown.Substring(0, num) : (shown ?? "")).Trim();
	}

	/// The game forgets a run's custom name at every save; put the shop's name back.
	private static void SyncNames()
	{
		syncing = true;
		try
		{
			foreach (int item in Paths.IndexLoad("activeSaveSlotId", new List<int>()).ToList())
			{
				JObject jObject = Card(item);
				string text = (jObject != null) ? (string)jObject["name"] : null;
				if (string.IsNullOrWhiteSpace(text))
				{
					continue;
				}
				string text2 = text + EndedNote(jObject);
				SavePreviewData savePreviewData = Paths.IndexLoad<SavePreviewData>("preview_" + item, null);
				if (savePreviewData != null && savePreviewData.customName != text2)
				{
					SaveFiles.RenameSlot(item, text2);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn("host: putting the shops' names on the list threw: " + ex.Message);
		}
		finally
		{
			syncing = false;
		}
	}

	/// A duplicated shop takes its card along, under the copy's name.
	internal static void Duplicated(int from, int to, string name)
	{
		if (!Active || to <= 0 || HostRuns.Is(from))
		{
			return;
		}
		try
		{
			JObject jObject = Card(from) ?? new JObject();
			jObject["name"] = new JValue(Strip(name));
			File.WriteAllText(CardPath(to), jObject.ToString());
			Log.Info("host: shop " + from + " duplicated as shop " + to + " '" + Strip(name) + "'");
		}
		catch (Exception ex)
		{
			Log.Warn("host: the duplicated shop's card was not written: " + ex.Message);
		}
	}

	internal static void Renamed(int slot, string name)
	{
		if (!Active || syncing || slot <= 0 || HostRuns.Is(slot))
		{
			return;
		}
		try
		{
			string text = Strip(name);
			JObject jObject = Card(slot) ?? new JObject();
			if (text.Length == 0)
			{
				jObject.Remove("name");
			}
			else
			{
				jObject["name"] = new JValue(text);
			}
			File.WriteAllText(CardPath(slot), jObject.ToString());
			Log.Info("host: shop " + slot + " is now called '" + text + "'");
		}
		catch (Exception ex)
		{
			Log.Warn("host: the new name of shop " + slot + " was not kept: " + ex.Message);
		}
	}

	internal static void Deleted(int slot)
	{
		if (!Active || slot <= 0 || HostRuns.Is(slot))
		{
			return;
		}
		try
		{
			if (File.Exists(CardPath(slot)))
			{
				File.Delete(CardPath(slot));
			}
			Log.Info("host: shop " + slot + " deleted from the list of hosted shops");
		}
		catch (Exception ex)
		{
			Log.Warn("host: the card of deleted shop " + slot + " stayed: " + ex.Message);
		}
	}

	/// False if the game's screens could not be used; the old window opens instead.
	internal static bool Open()
	{
		CustomUIManager instance = CustomUIManager.Instance;
		if (!Ui.AtMenu || Net.IsOnline || (Object)(object)instance == (Object)null || (Object)(object)instance.loadGamePrefab == (Object)null || (Object)(object)instance.newGameDifficultyPrefab == (Object)null)
		{
			return false;
		}
		try
		{
			if (!Paths.SetOverride(HostMenu.HostFolder))
			{
				LastProblem = "the hosted shop folder could not be created";
				return false;
			}
			Paths.KeepSettings = true;
			SaveUIManager.InvalidateCache();
			Active = true;
			scanned = false;
			Slot = 0;
			MorningFile = null;
			pending = null;
			ShowSetup();
			if (!HostPanels.SetupOpen)
			{
				throw new InvalidOperationException("the setup screen did not open");
			}
			Opened++;
			Log.Info("host: the host flow is on (hosted shops in " + HostMenu.HostFolder + ")");
			return true;
		}
		catch (Exception ex)
		{
			LastProblem = "setup: " + ex.Message;
			Log.Warn("host: the game's screens could not be used for hosting, the old window comes instead: " + ex.Message);
			End("the setup screen could not open");
			return false;
		}
	}

	/// Return to lobby from the shop: the host flow comes on again at that shop's lobby, a co-op shop's slot or a Rival
	/// Shops run's folder. Null when the lobby is up; else the reason it is not, and the list comes instead.
	internal static string OpenLobby(int slot, string runFolder)
	{
		CustomUIManager instance = CustomUIManager.Instance;
		if (Active || !Ui.AtMenu || (Net.IsOnline && !Server.Listening) || (Object)(object)instance == (Object)null || (Object)(object)instance.loadGamePrefab == (Object)null)
		{
			return "the menu is not ready for the host flow";
		}
		if (!Paths.SetOverride(HostMenu.HostFolder))
		{
			return "the hosted shop folder could not be used";
		}
		Paths.KeepSettings = true;
		SaveUIManager.InvalidateCache();
		Active = true;
		scanned = false;
		Slot = 0;
		MorningFile = null;
		pending = null;
		versusPending = null;
		Opened++;
		string text;
		if (runFolder != null)
		{
			text = ContinueVersus(runFolder);
		}
		else
		{
			Slot = slot;
			text = LobbyLoaded();
		}
		if (text != null)
		{
			Slot = 0;
			ShowList();
			return text;
		}
		Log.Info("host: back in the lobby of " + ((runFolder != null) ? ("the Rival Shops run in " + runFolder) : ("shop " + slot)));
		return null;
	}

	/// The host is picking another save from the lobby; the lobby's players wait in it.
	private static bool swapping;

	internal static bool Swapping => swapping && Active;

	internal static int Swaps;

	/// Change save in the lobby: the list of the hosted shops comes, its drawer and New shop included.
	internal static void ChangeSave()
	{
		if (!Active || !LobbyNet.Hosting || swapping)
		{
			return;
		}
		swapping = true;
		Lobby.Held = true;
		HostPanels.CloseLobby();
		Log.Info("host: Change save from the lobby; " + Server.LobbyPeers().Count + " player(s) wait in it");
		ShowList();
	}

	/// The save the lobby holds while the host picks another.
	internal static bool HoldsSave(int id)
	{
		if (!Swapping)
		{
			return false;
		}
		string text = HostRuns.FolderOf(id);
		if (lobbyVersus)
		{
			return text != null && Systems.Versus.RunFolder != null && string.Equals(Path.GetFullPath(text), Path.GetFullPath(Systems.Versus.RunFolder), StringComparison.OrdinalIgnoreCase);
		}
		return text == null && id == Slot && Slot > 0;
	}

	/// Back from the list: the lobby comes back as it was.
	private static void SwapBack()
	{
		swapping = false;
		Lobby.Held = false;
		pending = null;
		versusPending = null;
		ShowLobby();
		Lobby.Refresh();
		Log.Info("host: back in the lobby with its save unchanged");
	}

	/// The players connected now are more than the save takes: the reason, or null.
	private static string TooMany(int max)
	{
		int count = LobbyNet.Online().Count;
		if (count <= max)
		{
			return null;
		}
		return Lang.Trf("That save takes {0} players, and {1} are connected.", max.ToString(CultureInfo.InvariantCulture), count.ToString(CultureInfo.InvariantCulture));
	}

	private static bool Same(KeyValuePair<string, string> a, KeyValuePair<string, string> b)
	{
		if (a.Key.Length > 0 && a.Key != "0" && b.Key.Length > 0 && b.Key != "0")
		{
			return a.Key == b.Key;
		}
		return string.Equals(a.Value, b.Value, StringComparison.OrdinalIgnoreCase);
	}

	private static void ListDialog(string body, Action onConfirm)
	{
		AccessTools.Method(typeof(LoadGameUI), "ShowDialog")?.Invoke(null, new object[4]
		{
			Lang.Tr("Your shops"),
			body,
			onConfirm,
			onConfirm != null
		});
	}

	/// Load on the list while changing the save: a co-op shop (an earlier morning of it too) or a Rival Shops run (an
	/// earlier day too) opens its lobby around the players connected now. True when it took the click.
	internal static bool SwapTo(int id, string file)
	{
		if (!Swapping)
		{
			return false;
		}
		NewGameUIElements.PlayClick();
		List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
		int max;
		string folder = HostRuns.FolderOf(id);
		try
		{
			if (folder != null)
			{
				string path = folder + "/run.json";
				string text0 = (file != null && file.StartsWith(Systems.VersusDays.FilePrefix, StringComparison.Ordinal)) ? (Systems.VersusDays.DaysFolder(folder) + "/" + file.Substring(Systems.VersusDays.FilePrefix.Length) + "/run.json") : path;
				foreach (JToken item in (JObject.Parse(File.ReadAllText(File.Exists(text0) ? text0 : path))["players"] as JArray) ?? new JArray())
				{
					list.Add(new KeyValuePair<string, string>(((string)item["steam"]) ?? "", ((string)item["name"]) ?? ""));
				}
				max = Mathf.Clamp(ServerConfig.Load().maxPlayers, 1, 4);
			}
			else
			{
				JObject jObject = Card(id) ?? new JObject();
				foreach (JToken item2 in (jObject["members"] as JArray) ?? new JArray())
				{
					string text = ((string)item2["key"]) ?? "";
					list.Add(new KeyValuePair<string, string>(text.StartsWith("steam:", StringComparison.Ordinal) ? text.Substring(6) : "", ((string)item2["name"]) ?? ""));
				}
				max = Mathf.Clamp(((int?)jObject["maxPlayers"]) ?? ((int?)Config()["maxPlayers"]) ?? 4, 1, 4);
			}
		}
		catch (Exception ex)
		{
			Log.Warn("host: the save's players could not be read: " + ex.Message);
			max = 4;
		}
		string text2 = TooMany(max);
		if (text2 != null)
		{
			Log.Info("host: Change save refused: " + text2);
			ListDialog(text2, null);
			return true;
		}
		List<KeyValuePair<string, string>> online = LobbyNet.Online();
		List<string> missing = list.Where((KeyValuePair<string, string> s) => !online.Any((KeyValuePair<string, string> o) => Same(s, o))).Select((KeyValuePair<string, string> s) => s.Value).ToList();
		List<string> extra = online.Where((KeyValuePair<string, string> o) => !list.Any((KeyValuePair<string, string> s) => Same(s, o))).Select((KeyValuePair<string, string> o) => o.Value).ToList();
		Action action = delegate
		{
			SwapNow(id, file, folder);
		};
		if (list.Count > 0 && (missing.Count > 0 || extra.Count > 0))
		{
			List<string> list2 = new List<string> { Lang.Tr("The players of this save are not the players connected now.") };
			if (missing.Count > 0)
			{
				list2.Add(Lang.Trf("Not connected: {0}.", string.Join(", ", missing)));
			}
			if (extra.Count > 0)
			{
				list2.Add(Lang.Trf("Not in this save: {0}.", string.Join(", ", extra)));
			}
			list2.Add(Lang.Tr("Load it anyway?"));
			Log.Info("host: Change save: the save's players differ from those connected (not connected: " + string.Join(", ", missing) + "; not in the save: " + string.Join(", ", extra) + "): asking first");
			ListDialog(string.Join("\n\n", list2), action);
			return true;
		}
		action();
		return true;
	}

	private static void SwapNow(int id, string file, string folder)
	{
		if (!Swapping)
		{
			return;
		}
		if (folder != null && !string.IsNullOrEmpty(file))
		{
			string text = Systems.VersusDays.Rollback(folder, file.StartsWith(Systems.VersusDays.FilePrefix, StringComparison.Ordinal) ? file.Substring(Systems.VersusDays.FilePrefix.Length) : "");
			if (text != null)
			{
				Log.Warn("host: the run did not go back to " + file + ": " + text);
				ListDialog(Lang.Tr("That save could not be loaded."), null);
				return;
			}
		}
		Detach();
		LoadGameUI.Close();
		string text2;
		if (folder != null)
		{
			text2 = ContinueVersus(folder);
		}
		else
		{
			Slot = id;
			MorningFile = file;
			text2 = LobbyLoaded();
		}
		if (text2 != null)
		{
			Log.Warn("host: the other save's lobby did not open: " + text2);
			Slot = 0;
			MorningFile = null;
			ShowList();
			return;
		}
		Swaps++;
		Log.Info("host: the lobby now holds " + ((folder != null) ? ("the Rival Shops run in " + folder) : ("shop " + id)) + "; " + Server.LobbyPeers().Count + " player(s) came along");
	}

	/// The lobby up makes way for the next save: its players stay connected for it.
	private static void Detach()
	{
		if (!swapping)
		{
			return;
		}
		swapping = false;
		LobbyNet.HostDetach();
		if (lobbyVersus)
		{
			Systems.Versus.DetachLobby(lobbyNew);
		}
		else
		{
			ServerMode.DetachLobby();
		}
		Lobby.Held = false;
		Paths.SetOverride(HostMenu.HostFolder);
		Paths.KeepSettings = true;
		SaveUIManager.InvalidateCache();
	}

	/// A shop joined through Steam only opens no port.
	private static bool PortTaken(JObject config, int port)
	{
		return !Server.Listening && (string)config["joinBy"] != "steam" && !HostPanels.PortFree(port);
	}

	private static void ShowSetup()
	{
		JObject jObject = Config();
		int result;
		int port = (int.TryParse((string)jObject["port"], NumberStyles.Integer, CultureInfo.InvariantCulture, out result) && result >= 1024 && result <= 65535) ? result : 27700;
		// Never chosen before: both ways, so friends can join without a forwarded port. Test copies stay out of Steam.
		HostPanels.SetupJoinBy = ServerConfig.CleanJoinBy(((string)jObject["joinBy"]) ?? (Systems.SteamLobby.Available ? "both" : "ip"));
		HostPanels.SetupSteamOpen = ((string)jObject["steamOpen"]) ?? "friends";
		HostPanels.OpenSetup(((string)jObject["password"]) ?? "", port, ((bool?)jObject["modsMustMatch"]) ?? false, SetupDone);
		last = HostPanels.SetupWindow;
		HookBack(HostPanels.SetupWindow);
		idleSince = -1f;
	}

	private static void SetupDone(string password, int port)
	{
		moving = true;
		try
		{
			JObject jObject = Config();
			jObject["password"] = new JValue(password ?? "");
			jObject["port"] = new JValue(port);
			jObject["modsMustMatch"] = new JValue(HostPanels.SetupMustMatch);
			jObject["joinBy"] = new JValue(HostPanels.SetupJoinBy);
			jObject["steamOpen"] = new JValue(HostPanels.SetupSteamOpen);
			WriteConfig(jObject);
			HostPanels.CloseSetup();
			SyncNames();
			SaveUIManager.InvalidateCache();
			ShowList();
			Log.Info("host: joined by " + HostPanels.SetupJoinBy + ", port " + port + ", " + (string.IsNullOrEmpty(password) ? "no password" : "with a password") + "; the list of hosted shops is up (" + SaveUIManager.GetOrderedSlotIds().Count + " shop(s))");
		}
		catch (Exception ex)
		{
			LastProblem = "list: " + ex.Message;
			Log.Error("host: the list of hosted shops did not open: " + ex);
		}
		finally
		{
			moving = false;
		}
	}

	private static void ShowList()
	{
		// Take in save files dropped into the folder, using the game's own orphan scan.
		try
		{
			// Scan once per visit; Back also returns to the list.
			List<int> list = scanned ? null : SaveFiles.ScanAndRegisterOrphans();
			scanned = true;
			if (list != null && list.Count > 0)
			{
				Log.Info("host: " + list.Count + " save file(s) found in the folder and added to the list: slot " + string.Join(", ", list));
			}
		}
		catch (Exception ex)
		{
			Log.Warn("host: looking for unlisted save files threw: " + ex.Message);
		}
		LoadGameUI.Open();
		CustomUIWindow customUIWindow = Window(ListWindow);
		LoadGameFrame loadGameFrame = (customUIWindow != null) ? customUIWindow.root.GetComponent<LoadGameFrame>() : null;
		if ((Object)(object)loadGameFrame == (Object)null)
		{
			return;
		}
		last = ListWindow;
		HookBack(ListWindow);
		BackArrow(loadGameFrame);
		idleSince = -1f;
		try
		{
			if ((Object)(object)loadGameFrame.headerTitle != (Object)null)
			{
				loadGameFrame.headerTitle.text = Lang.Tr("Your shops");
			}
			if (customUIWindow.root.transform.Find("bellun_probably_together_new_shop") == null && loadGameFrame.panel.Find("bellun_probably_together_new_shop") == null)
			{
				RectTransform panel = loadGameFrame.panel;
				float num = ((Object)(object)panel != (Object)null) ? panel.rect.width : 1110f;
				NewGameCommonButton.Build(loadGameFrame, ((Object)(object)panel != (Object)null) ? panel : (RectTransform)customUIWindow.root.transform, "bellun_probably_together_new_shop", num - 420f, 28f, 260f, 48f, Lang.Tr("New shop"), NewChoice);
			}
		}
		catch (Exception ex)
		{
			Log.Warn("host: dressing the list threw (it works without): " + ex.Message);
		}
	}

	/// New on the list: the new shop screen.
	internal static void NewChoice()
	{
		if (!Active)
		{
			return;
		}
		moving = true;
		try
		{
			LoadGameUI.Close();
			NewShop();
		}
		catch (Exception ex)
		{
			Log.Warn("host: the new shop's screen did not open: " + ex.Message);
		}
		finally
		{
			moving = false;
		}
	}

	internal static void NewShop()
	{
		if (!Active)
		{
			return;
		}
		moving = true;
		try
		{
			Slot = -1;
			MorningFile = null;
			RandomBoxes.ResetHost();
			pending = null;
			versusPending = null;
			NewGameData.Instance.saveSlot = -1;
			NewGameData.Instance.saveFile = null;
			LoadGameUI.Close();
			ShowRules(null);
			Log.Info("host: a new shop: its rules first");
		}
		catch (Exception ex)
		{
			Log.Warn("host: the rules screen did not open: " + ex.Message);
		}
		finally
		{
			moving = false;
		}
	}

	/// Continues the Rival Shops run in that folder, from the list: its lobby opens with the run's players.
	/// Null when under way; else the reason it did not.
	internal static string ContinueVersus(string folder)
	{
		if (!Active)
		{
			return Lang.Tr("The host flow is over.");
		}
		JObject jObject = Config();
		int port = ((int?)jObject["port"]) ?? 27700;
		string text2 = null;
		if (string.IsNullOrEmpty(folder) || !File.Exists(folder + "/run.json"))
		{
			text2 = Lang.Tr("That Rival Shops run is no longer in the folder.");
		}
		else if (PortTaken(jObject, port))
		{
			text2 = Lang.Trf("Port {0} is already in use on this PC.", port.ToString(CultureInfo.InvariantCulture));
		}
		if (text2 == null)
		{
			ServerConfig serverConfig = ServerConfig.Load();
			serverConfig.versus = true;
			Systems.Versus.Held = true;
			text2 = Systems.Versus.HostResume(serverConfig, folder, DataFolder());
			if (text2 != null)
			{
				Systems.Versus.Held = false;
			}
		}
		if (text2 != null)
		{
			Log.Warn("host: the versus run did not continue: " + text2);
			return text2;
		}
		VsRules rules = Systems.Versus.Rules;
		List<LobbyPlayer> list = new List<LobbyPlayer>();
		// Every shop of the run, the host's own included: offline until its player is back.
		foreach (VsRow item in Systems.Versus.Rows)
		{
			list.Add(new LobbyPlayer
			{
				name = item.name ?? "",
				steam = item.steam.ToString(CultureInfo.InvariantCulture),
				trade = item.spec ?? "",
				perks = (item.perks ?? new List<string>()).ToList(),
				locked = true
			});
		}
		LoadGameUI.Close();
		lobbyVersus = true;
		lobbyNew = false;
		Slot = 0;
		LobbyNet.HostOpen(rules.name, versus: true, loaded: true, Server.Config?.maxPlayers ?? 4, rules.ownTrades, rules.difficulty, list);
		ShowLobby();
		Log.Info("host: the Rival Shops run in " + folder + " is in its lobby (" + list.Count + " shop(s) of the run)");
		return null;
	}

	/// --br-data's folder, where the saves go back after a run of its own folder.
	private static string DataFolder()
	{
		string text = Args.Data;
		if (string.IsNullOrEmpty(text))
		{
			return null;
		}
		try
		{
			return Path.GetFullPath(text).Replace('\\', '/');
		}
		catch
		{
			return null;
		}
	}

	private static void ShowRules(string note, bool rival = false)
	{
		JObject jObject = Config();
		if (pending == null)
		{
			pending = new HostPanels.Rules
			{
				Name = HostMenu.DefaultShopName(),
				Players = Mathf.Clamp(((int?)jObject["maxPlayers"]) ?? 4, 1, 4),
				OwnTrades = ((bool?)jObject["playerOwnership"]) ?? true,
				SoloTrips = ((bool?)jObject["individualOutings"]) ?? false,
				CustomersPerPlayer = ((double?)jObject["customersPerPlayer"]) ?? 2.0,
				RentPercentPerPlayer = ((int?)jObject["rentPercentPerPlayer"]) ?? 50
			};
		}
		if (versusPending == null)
		{
			versusPending = new HostPanels.VersusRules
			{
				Name = pending.Name,
				Players = pending.Players,
				OwnTrades = pending.OwnTrades,
				Days = Mathf.Clamp(((int?)jObject["versusDays"]) ?? 14, 1, 365),
				BedSeconds = Mathf.Clamp(((int?)jObject["readyTimeoutSeconds"]) ?? 120, 5, 600),
				MinDayMinutes = Mathf.Clamp(((int?)jObject["versusMinDayMinutes"]) ?? 5, 0, 60),
				MarketAdditions = ((bool?)jObject["versusMarketAdditions"]) ?? true,
				Mode = (((string)jObject["versusMode"]) == "days") ? "days" : "buyout"
			};
		}
		HostPanels.OpenRules(pending, versusPending, rival, RulesDone, VersusDone);
		if (!string.IsNullOrEmpty(note))
		{
			HostPanels.RulesNote(note);
		}
		last = HostPanels.RulesWindow;
		HookBack(HostPanels.RulesWindow);
		idleSince = -1f;
	}

	private static void RulesDone(HostPanels.Rules r)
	{
		pending = r;
		versusPending = null;
		LobbyNew(versus: false);
	}

	private static void VersusDone(HostPanels.VersusRules r)
	{
		versusPending = r;
		pending = new HostPanels.Rules
		{
			Name = r.Name,
			Players = r.Players,
			OwnTrades = r.OwnTrades,
			SoloTrips = pending?.SoloTrips ?? false,
			CustomersPerPlayer = pending?.CustomersPerPlayer ?? 2.0,
			RentPercentPerPlayer = pending?.RentPercentPerPlayer ?? 50
		};
		LobbyNew(versus: true);
	}

	/// A new shop's lobby: the server listens from here; the shop itself starts at the lobby's Start.
	private static void LobbyNew(bool versus)
	{
		moving = true;
		try
		{
			if (Swapping)
			{
				string text0 = TooMany(versus ? versusPending.Players : pending.Players);
				if (text0 != null)
				{
					HostPanels.RulesNote(text0);
					return;
				}
				Detach();
			}
			string text = versus ? ListenVersus() : ListenCoop();
			if (text != null)
			{
				Log.Warn("host: the lobby did not open: " + text);
				HostPanels.RulesNote(text);
				return;
			}
			HostPanels.CloseRules();
			lobbyVersus = versus;
			lobbyNew = true;
			if (versus)
			{
				HostPanels.VersusRules versusRules = versusPending;
				LobbyNet.HostOpen(versusRules.Name, versus: true, loaded: false, versusRules.Players, versusRules.OwnTrades, Systems.Versus.Rules.difficulty, null);
				Log.Info("host: a new versus run '" + versusRules.Name + "': " + versusRules.Players + " player(s), " + versusRules.Mode + ", " + versusRules.Days + " day(s) at most, bedtime timer " + versusRules.BedSeconds + " s, own trades " + versusRules.OwnTrades + "; its lobby is up");
			}
			else
			{
				HostPanels.Rules rules = pending;
				LobbyNet.HostOpen(rules.Name, versus: false, loaded: false, rules.Players, rules.OwnTrades, NewDifficulty(), null);
				Log.Info("host: a new shop '" + rules.Name + "': " + rules.Players + " player(s), own trades " + rules.OwnTrades + ", solo trips " + rules.SoloTrips + ", +" + rules.CustomersPerPlayer.ToString(CultureInfo.InvariantCulture) + " customer(s) and +" + rules.RentPercentPerPlayer + "% rent per added player; its lobby is up");
			}
			ShowLobby();
		}
		catch (Exception ex)
		{
			Log.Error("host: the lobby did not open: " + ex);
		}
		finally
		{
			moving = false;
		}
	}

	private static string NewDifficulty()
	{
		string text = NewGameData.Instance?.difficultyId;
		return (string.IsNullOrEmpty(text) || text == "custom") ? "normal" : text;
	}

	private static void ShowLobby()
	{
		last = HostPanels.LobbyWindow;
		HookBack(HostPanels.LobbyWindow);
		idleSince = -1f;
	}

	/// Writes the shared shop's settings and starts the server, held at the menu. Null when listening.
	private static string ListenCoop()
	{
		NewGameData instance = NewGameData.Instance;
		JObject jObject = Config();
		int port = ((int?)jObject["port"]) ?? 27700;
		if (PortTaken(jObject, port))
		{
			return Lang.Trf("Port {0} is already in use on this PC.", port.ToString(CultureInfo.InvariantCulture));
		}
		HostPanels.Rules rules = pending;
		int num;
		string text;
		bool flag = Slot < 0;
		if (flag)
		{
			num = NextSlot();
			text = rules.Name;
			JObject jObject2 = new JObject();
			jObject2["scenario"] = new JValue("APPRENTICE");
			jObject2["difficulty"] = new JValue(NewDifficulty());
			jObject2["skipIntro"] = new JValue(instance.skipIntro);
			jObject2["randomTrade"] = new JValue(false);
			jObject2["randomPerks"] = new JValue(false);
			jObject["newRun"] = jObject2;
			jObject["forceRandomTrade"] = new JValue(false);
			jObject["forceRandomPerks"] = new JValue(false);
			jObject["endless"] = new JValue(instance.endlessMode);
		}
		else
		{
			num = Slot;
			text = rules.Name;
			// A shop's own rule; shops from before it deal nothing at random.
			JObject jObject3 = Card(num) ?? new JObject();
			jObject["forceRandomTrade"] = new JValue(((bool?)jObject3["forceRandomTrade"]) ?? false);
			jObject["forceRandomPerks"] = new JValue(((bool?)jObject3["forceRandomPerks"]) ?? false);
		}
		jObject["name"] = new JValue(text);
		jObject["maxPlayers"] = new JValue(rules.Players);
		jObject["saveSlot"] = new JValue(num);
		jObject["individualOutings"] = new JValue(rules.SoloTrips);
		jObject["playerOwnership"] = new JValue(rules.OwnTrades);
		jObject["customersPerPlayer"] = new JValue(rules.CustomersPerPlayer);
		jObject["rentPercentPerPlayer"] = new JValue(rules.RentPercentPerPlayer);
		try
		{
			WriteConfig(jObject);
		}
		catch (Exception ex)
		{
			return Lang.Tr("Could not write the shop settings: ") + ex.Message;
		}
		Paths.KeepSettings = true;
		Net.Role = Role.Host;
		ServerMode.Hold = true;
		ServerMode.Start();
		if (!Server.Listening)
		{
			ServerMode.CloseLobby("could not listen");
			return Lang.Trf("Port {0} is already in use on this PC.", port.ToString(CultureInfo.InvariantCulture));
		}
		Log.Info("host: listening for the lobby: '" + text + "' on port " + port + ", " + rules.Players + " player(s), slot " + num + (flag ? " (new)" : ((MorningFile != null) ? (" (continue from " + MorningFile + ")") : " (continue)")));
		return null;
	}

	/// Opens the Rival Shops run's session for its lobby. Null when listening.
	private static string ListenVersus()
	{
		HostPanels.VersusRules versusRules = versusPending;
		JObject jObject = Config();
		int port = ((int?)jObject["port"]) ?? 27700;
		if (PortTaken(jObject, port))
		{
			return Lang.Trf("Port {0} is already in use on this PC.", port.ToString(CultureInfo.InvariantCulture));
		}
		jObject["maxPlayers"] = new JValue(versusRules.Players);
		jObject["versusDays"] = new JValue(versusRules.Days);
		jObject["readyTimeoutSeconds"] = new JValue(versusRules.BedSeconds);
		jObject["versusMode"] = new JValue(versusRules.Mode);
		jObject["versusMinDayMinutes"] = new JValue(versusRules.MinDayMinutes);
		jObject["versusMarketAdditions"] = new JValue(versusRules.MarketAdditions);
		jObject["playerOwnership"] = new JValue(versusRules.OwnTrades);
		try
		{
			WriteConfig(jObject);
		}
		catch (Exception ex)
		{
			return Lang.Tr("Could not write the shop settings: ") + ex.Message;
		}
		ServerConfig serverConfig = ServerConfig.Load();
		serverConfig.name = versusRules.Name;
		serverConfig.maxPlayers = versusRules.Players;
		serverConfig.versus = true;
		serverConfig.versusDays = versusRules.Days;
		serverConfig.readyTimeoutSeconds = versusRules.BedSeconds;
		serverConfig.versusMode = versusRules.Mode;
		serverConfig.versusMinDayMinutes = versusRules.MinDayMinutes;
		serverConfig.versusMarketAdditions = versusRules.MarketAdditions;
		Systems.Versus.Held = true;
		string text = Systems.Versus.HostBegin(serverConfig, NewDifficulty(), HostMenu.HostFolder, DataFolder());
		if (text != null)
		{
			Systems.Versus.Held = false;
			return text;
		}
		Systems.Versus.Rules.ownTrades = versusRules.OwnTrades;
		return null;
	}

	/// The host's own row of the lobby, as NewGameData for the shop's start.
	private static void OwnStart(NewGameData ngd, LobbyPlayer mine, bool versus)
	{
		if (!Enum.TryParse<NewGameData.StartType>(mine?.dealt ?? mine?.trade ?? "", ignoreCase: true, out var result) || (int)result == 0)
		{
			result = NewGameData.StartType.APPRENTICE;
		}
		ngd.startType = result;
		ngd.startScenarioId = StartingScenario.GetByStartType(result)?.id ?? "";
		ngd.startingPerks = (mine?.dealtPerks ?? mine?.perks ?? new List<string>()).Select(Systems.Perks.Def).Where((StartingPerk p) => p != null).ToList();
		ngd.saveSlot = -1;
		ngd.saveFile = null;
		ngd.isLoadFromMainMenu = false;
		ngd.difficultyId = LobbyNet.View?.difficulty ?? "normal";
		Difficulty difficulty = Difficulty.Get(ngd.difficultyId);
		ngd.hardMode = difficulty != null && difficulty.IsAtLeast("hard");
		ngd.skipIntro = LobbyNet.SkipsIntro(LobbyNet.View);
		if (versus)
		{
			ngd.endlessMode = false;
		}
	}

	/// The lobby's Start: the host's shop opens and every lobby player goes in.
	internal static void LobbyStart()
	{
		MsgLobby view = LobbyNet.View;
		if (!Active || !LobbyNet.Hosting || view == null || !LobbyNet.AllReady)
		{
			return;
		}
		moving = true;
		try
		{
			// Every random trade and perks of the lobby are dealt first, the host's own among them.
			LobbyNet.Deal();
			LobbyPlayer mine = LobbyNet.Mine;
			NewGameData instance = NewGameData.Instance;
			bool flag = view.ownTrades && view.forceTrade;
			bool flag2 = view.ownTrades && view.forcePerks;
			if (lobbyVersus)
			{
				if (lobbyNew)
				{
					VsRules rules = Systems.Versus.Rules;
					rules.difficulty = view.difficulty;
					rules.randomTrade = view.forceTrade;
					rules.randomPerks = view.forcePerks;
					rules.skipIntro = LobbyNet.SkipsIntro(view);
					Systems.Versus.SetHostRandom(false, (mine != null && mine.randomPerks) || view.forcePerks);
					OwnStart(instance, mine, versus: true);
					if (mine?.dealt != null)
					{
						Systems.Versus.HostDealt();
					}
				}
				LobbyNet.HostStart();
				if (lobbyNew)
				{
					Systems.Versus.HostStartNow();
				}
				else
				{
					Systems.Versus.Release();
				}
				Log.Info("host: the Rival Shops run starts from its lobby" + (lobbyNew ? (" (host's own shop " + instance.startType.ToString() + ", " + instance.difficultyId + ")") : " (the host's shop continues)"));
			}
			else
			{
				ServerConfig config = ServerMode.Config;
				if (lobbyNew)
				{
					OwnStart(instance, mine, versus: false);
					bool flag3 = mine?.dealt != null;
					bool flag4 = mine?.dealtPerks != null;
					// The founding draw takes what the lobby dealt the host.
					Systems.RandomStarts.FounderTrade = mine?.dealt;
					Systems.RandomStarts.FounderPerks = mine?.dealtPerks?.ToList();
					if (flag4)
					{
						instance.startingPerks = new List<StartingPerk>();
					}
					config.newRun.scenario = instance.startType.ToString();
					config.newRun.difficulty = instance.difficultyId;
					config.newRun.skipIntro = instance.skipIntro;
					config.newRun.randomTrade = flag3;
					config.newRun.randomPerks = flag4;
					config.endless = instance.endlessMode;
					config.forceRandomTrade = flag;
					config.forceRandomPerks = flag2;
					Systems.RandomStarts.ForceTrade = flag;
					Systems.RandomStarts.ForcePerks = flag2;
					try
					{
						JObject jObject = Config();
						JObject jObject2 = (jObject["newRun"] as JObject) ?? new JObject();
						jObject2["scenario"] = new JValue(config.newRun.scenario);
						jObject2["difficulty"] = new JValue(config.newRun.difficulty);
						jObject2["skipIntro"] = new JValue(config.newRun.skipIntro);
						jObject2["randomTrade"] = new JValue(flag3);
						jObject2["randomPerks"] = new JValue(flag4);
						jObject["newRun"] = jObject2;
						jObject["endless"] = new JValue(config.endless);
						jObject["forceRandomTrade"] = new JValue(flag);
						jObject["forceRandomPerks"] = new JValue(flag2);
						WriteConfig(jObject);
					}
					catch (Exception ex)
					{
						Log.Warn("host: the new shop's start was not written to server.json: " + ex.Message);
					}
				}
				// Keep the menu's choices (founder's perks, a mod's difficulty) instead of the server's defaults.
				ServerMode.KeepMenuChoices = lobbyNew;
				Systems.Perks.FounderPickedOnMenu = lobbyNew;
				ServerMode.MorningFile = lobbyNew ? null : MorningFile;
				LoadingScreen.HostStarting = true;
				LobbyNet.HostStart();
				ServerMode.Release();
				Log.Info("host: the shop starts from its lobby: " + (lobbyNew ? ("new (" + instance.startType.ToString() + ", " + instance.difficultyId + ", " + ((instance.startingPerks != null) ? instance.startingPerks.Count : 0) + " perk(s); random trade " + config.newRun.randomTrade + ", perks " + config.newRun.randomPerks + "; forced trade " + flag + ", perks " + flag2 + ")") : ((MorningFile != null) ? ("continued from " + MorningFile) : "continued")));
			}
			Reached++;
			Active = false;
			Slot = 0;
			MorningFile = null;
			pending = null;
			versusPending = null;
			last = "";
			idleSince = -1f;
			Lobby.Closed();
		}
		catch (Exception ex2)
		{
			Log.Error("host: starting from the lobby threw: " + ex2);
		}
		finally
		{
			moving = false;
		}
	}

	private const string BackWindow = "bellun_probably_together.lobby_back";

	/// The host is asked whether to leave a lobby with players in it.
	private static bool askingBack;

	/// The host's Back from the lobby: with players in it the host confirms first, as they are all disconnected.
	private static void LobbyBack()
	{
		int others = LobbyNet.Others;
		if (others == 0 || !HostPanels.Available)
		{
			LeaveLobby();
			return;
		}
		try
		{
			askingBack = true;
			Lobby.Held = true;
			last = BackWindow;
			idleSince = -1f;
			string text = (others == 1) ? Lang.Tr("The player in the lobby is disconnected.") : Lang.Trf("The {0} players in the lobby are disconnected.", others.ToString(CultureInfo.InvariantCulture));
			HostPanels.OpenMessage(BackWindow, lobbyNew ? Lang.Tr("Change the shop's settings?") : Lang.Tr("Close the shop?"), new string[1] { text }, 0, new HostPanels.Choice[2]
			{
				new HostPanels.Choice(Lang.Tr("Stay in the lobby"), StayInLobby),
				new HostPanels.Choice(lobbyNew ? Lang.Tr("Change the settings") : Lang.Tr("Close the shop"), LeaveLobby)
			});
			Log.Info("host: Back from the lobby with " + others + " player(s) in it: asking first");
		}
		catch (Exception ex)
		{
			Log.Warn("host: the lobby's Back could not ask first: " + ex.Message);
			StayInLobby();
		}
	}

	/// The host stays: the lobby comes back as it is.
	private static void StayInLobby()
	{
		askingBack = false;
		Lobby.Held = false;
		HostPanels.CloseMessage(BackWindow);
		if (!LobbyNet.Hosting)
		{
			LeaveLobby();
			return;
		}
		Lobby.Refresh();
		ShowLobby();
		Log.Info("host: stays in the lobby");
	}

	/// Its players are sent away, the server stops, the screen before comes back.
	private static void LeaveLobby()
	{
		askingBack = false;
		Lobby.Held = false;
		CloseLobbySession(lobbyNew ? Lang.Tr("The host went back to change the shop's settings.") : Lang.Tr("The host closed the shop."));
		Lobby.Closed();
		if (lobbyNew)
		{
			ShowRules(null, lobbyVersus);
		}
		else
		{
			ShowList();
		}
	}

	private static void CloseLobbySession(string why)
	{
		LobbyNet.HostClose(why);
		Lobby.PickingDifficulty = false;
		if (lobbyVersus)
		{
			Systems.Versus.LeaveLobby("the host left the lobby", lobbyNew);
		}
		else
		{
			ServerMode.CloseLobby("the host left the lobby");
		}
		Paths.SetOverride(HostMenu.HostFolder);
		Paths.KeepSettings = true;
		SaveUIManager.InvalidateCache();
	}

	/// True when this is not a hosted start; the game goes on by itself.
	internal static bool OnStartGame(MainMenuUIController menu)
	{
		if (!Active)
		{
			Systems.Versus.OnStartGame();
			return true;
		}
		try
		{
			NewGameData instance = NewGameData.Instance;
			// The first step of the game's own method, which this replaces.
			instance.skipIntro = instance.skipIntro || ((Object)(object)menu.skipIntroLock != (Object)null && menu.skipIntroLock.activeSelf) || ((Object)(object)menu.skipToggle != (Object)null && menu.skipToggle.isOn);
			if (instance.saveSlot <= 0 || LobbyNet.Hosting)
			{
				return false;
			}
			// A shop chosen on the list: its lobby, with its settings as they were.
			Slot = instance.saveSlot;
			MorningFile = instance.saveFile;
			string text = LobbyLoaded();
			if (text != null)
			{
				Log.Warn("host: not hosted: " + text);
				Slot = 0;
				MorningFile = null;
				ShowList();
			}
		}
		catch (Exception ex)
		{
			Log.Error("host: hosting from the flow threw: " + ex);
		}
		return false;
	}

	/// A saved shop's lobby: its rules from its card, its players listed from it until they connect.
	private static string LobbyLoaded()
	{
		JObject jObject = Config();
		JObject jObject2 = Card(Slot) ?? new JObject();
		string text = ((string)jObject2["name"]) ?? ((string)jObject["name"]) ?? HostMenu.DefaultShopName();
		pending = new HostPanels.Rules
		{
			Name = text,
			Players = Mathf.Clamp(((int?)jObject2["maxPlayers"]) ?? ((int?)jObject["maxPlayers"]) ?? 4, 1, 4),
			OwnTrades = ((bool?)jObject2["playerOwnership"]) ?? ((bool?)jObject["playerOwnership"]) ?? true,
			SoloTrips = ((bool?)jObject2["individualOutings"]) ?? ((bool?)jObject["individualOutings"]) ?? false,
			CustomersPerPlayer = ((double?)jObject2["customersPerPlayer"]) ?? ((double?)jObject["customersPerPlayer"]) ?? 2.0,
			RentPercentPerPlayer = ((int?)jObject2["rentPercentPerPlayer"]) ?? ((int?)jObject["rentPercentPerPlayer"]) ?? 50
		};
		moving = true;
		try
		{
			string text2 = ListenCoop();
			if (text2 != null)
			{
				return text2;
			}
			List<LobbyPlayer> list = new List<LobbyPlayer>();
			foreach (JToken item in (jObject2["members"] as JArray) ?? new JArray())
			{
				string text3 = ((string)item["key"]) ?? "";
				list.Add(new LobbyPlayer
				{
					name = ((string)item["name"]) ?? "",
					steam = text3.StartsWith("steam:", StringComparison.Ordinal) ? text3.Substring(6) : "",
					trade = ((string)item["trade"]) ?? "",
					perks = (((string)item["perks"]) ?? "").Split(new char[1] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList(),
					locked = true
				});
			}
			lobbyVersus = false;
			lobbyNew = false;
			LobbyNet.HostOpen(text, versus: false, loaded: true, pending.Players, pending.OwnTrades, (string)jObject2["difficulty"], list);
			ShowLobby();
			Log.Info("host: shop " + Slot + " '" + text + "' is in its lobby (" + list.Count + " player(s) on its card)");
			return null;
		}
		finally
		{
			moving = false;
		}
	}

	private static int NextSlot()
	{
		int num = 0;
		try
		{
			foreach (string file in System.IO.Directory.GetFiles(HostMenu.HostFolder, "save_*.es3"))
			{
				Match match = Regex.Match(Path.GetFileName(file), "^save_(\\d+)(_day\\d+_.*)?\\.es3$");
				if (match.Success && int.TryParse(match.Groups[1].Value, out var result))
				{
					num = Math.Max(num, result);
				}
			}
			foreach (int item in Paths.IndexLoad("activeSaveSlotId", new List<int>()))
			{
				num = Math.Max(num, item);
			}
		}
		catch
		{
		}
		return num + 1;
	}

	/// Closes the host flow's screens and its lobby, back to the plain menu.
	internal static void Quit(string why)
	{
		End(why);
		LoadGameUI.Close();
	}

	private static void End(string why)
	{
		if (!Active)
		{
			return;
		}
		Active = false;
		swapping = false;
		Lobby.Held = false;
		Slot = 0;
		MorningFile = null;
		askingBack = false;
		Lobby.Held = false;
		HostPanels.CloseMessage(BackWindow);
		if (LobbyNet.Hosting)
		{
			CloseLobbySession(Lang.Tr("The host closed the shop."));
		}
		Lobby.Closed();
		pending = null;
		versusPending = null;
		lobbyVersus = false;
		last = "";
		idleSince = -1f;
		HostPanels.CloseSetup();
		HostPanels.CloseRules();
		if (!Net.IsOnline && Net.Role != Role.Host && !Net.Versus)
		{
			Paths.ClearOverride();
			Paths.KeepSettings = false;
		}
		try
		{
			SaveUIManager.InvalidateCache();
		}
		catch
		{
		}
		Log.Info("host: the host flow is over (" + why + ")");
	}

	/// Each menu tick, a flow whose screen closed steps back or ends.
	private static int idleFrame;

	private static bool scanned;

	internal static void Tick()
	{
		if (!Active || moving)
		{
			return;
		}
		if (!Ui.AtMenu)
		{
			End("left the menu");
			return;
		}
		string text = HostPanels.SetupOpen ? HostPanels.SetupWindow : ((Window(ListWindow) != null) ? ListWindow : (HostPanels.RulesOpen ? HostPanels.RulesWindow : (HostPanels.LobbyOpen ? HostPanels.LobbyWindow : ((Window(DifficultyWindow) != null) ? DifficultyWindow : ((askingBack && HostPanels.MessageOpen(BackWindow)) ? BackWindow : null)))));
		if (text != null)
		{
			last = text;
			idleSince = -1f;
			return;
		}
		// Closed with Back or Escape: open the screen before at once.
		// Two frames tell a step back from the game moving to its next screen.
		if (idleSince < 0f)
		{
			idleSince = Time.realtimeSinceStartup;
			idleFrame = Time.frameCount;
			return;
		}
		if (Time.frameCount - idleFrame < 2)
		{
			return;
		}
		StepBack(last);
	}

	private static void StepBack(string from)
	{
		try
		{
			if (from == BackWindow)
			{
				// Escape on the question: the host stays.
				StayInLobby();
			}
			else if (from == HostPanels.LobbyWindow || (from == DifficultyWindow && LobbyNet.Hosting))
			{
				LobbyBack();
			}
			else if (from == HostPanels.RulesWindow)
			{
				pending = null;
				versusPending = null;
				ShowList();
			}
			else if (from == ListWindow && swapping)
			{
				SwapBack();
			}
			else if (from == ListWindow)
			{
				ShowSetup();
			}
			else
			{
				End("closed");
			}
		}
		catch (Exception ex)
		{
			End("a step back could not open: " + ex.Message);
		}
	}

	/// Opens the previous screen in the same frame a Back or Escape closes this one; other closes are left to Tick.
	private static void HookBack(string id)
	{
		try
		{
			CustomUIWindow w = Window(id);
			if (w == null || (Object)(object)w.root == (Object)null)
			{
				return;
			}
			NewGamePanelFrame frame = w.root.GetComponent<NewGamePanelFrame>();
			Action before = w.onClose;
			w.onClose = delegate
			{
				before?.Invoke();
				try
				{
					if (Active && !moving && last == id && AskedToGoBack(frame))
					{
						StepBack(id);
					}
				}
				catch (Exception ex)
				{
					Log.Warn("host: stepping back from " + id + " threw: " + ex.Message);
				}
			};
		}
		catch (Exception ex2)
		{
			Log.Warn("host: listening for Back on " + id + " threw: " + ex2.Message);
		}
	}

	private static bool AskedToGoBack(NewGamePanelFrame frame)
	{
		if (Input.GetKeyDown(KeyCode.Escape))
		{
			return true;
		}
		if ((Object)(object)frame == (Object)null || (Object)(object)frame.backButton == (Object)null)
		{
			return false;
		}
		UnityEngine.EventSystems.EventSystem current = UnityEngine.EventSystems.EventSystem.current;
		if ((Object)(object)current != (Object)null && (Object)(object)current.currentSelectedGameObject == (Object)(object)frame.backButton.gameObject)
		{
			return true;
		}
		// A click that did not select the button: the pointer is on it as the mouse button comes up.
		return (Input.GetMouseButtonUp(0) || Input.GetMouseButton(0)) && RectTransformUtility.RectangleContainsScreenPoint((RectTransform)frame.backButton.transform, Input.mousePosition, null);
	}

	/// The Load screen's close cross leads back a screen here, so it gets the back arrow.
	private static void BackArrow(LoadGameFrame frame)
	{
		try
		{
			CustomUIManager instance = CustomUIManager.Instance;
			NewGamePanelFrame newGamePanelFrame = ((Object)(object)instance != (Object)null && (Object)(object)instance.newGameDifficultyPrefab != (Object)null) ? instance.newGameDifficultyPrefab.GetComponent<NewGamePanelFrame>() : null;
			if ((Object)(object)newGamePanelFrame == (Object)null || (Object)(object)newGamePanelFrame.backButton == (Object)null || (Object)(object)frame.backButton == (Object)null)
			{
				return;
			}
			UnityEngine.UI.Button backButton = newGamePanelFrame.backButton;
			UnityEngine.UI.Button backButton2 = frame.backButton;
			UnityEngine.UI.Image image = backButton.targetGraphic as UnityEngine.UI.Image;
			UnityEngine.UI.Image image2 = backButton2.targetGraphic as UnityEngine.UI.Image;
			if ((Object)(object)image != (Object)null && (Object)(object)image2 != (Object)null)
			{
				image2.sprite = image.sprite;
			}
			backButton2.spriteState = backButton.spriteState;
			// The image may be on a child.
			UnityEngine.UI.Image[] componentsInChildren = backButton.GetComponentsInChildren<UnityEngine.UI.Image>(includeInactive: true);
			UnityEngine.UI.Image[] componentsInChildren2 = backButton2.GetComponentsInChildren<UnityEngine.UI.Image>(includeInactive: true);
			for (int i = 0; i < componentsInChildren.Length && i < componentsInChildren2.Length; i++)
			{
				componentsInChildren2[i].sprite = componentsInChildren[i].sprite;
			}
		}
		catch (Exception ex)
		{
			Log.Warn("host: the list's back arrow: " + ex.Message);
		}
	}
}

/// Starts a game from the menu: a new game after difficulty, or a loaded save.
[HarmonyPatch(typeof(MainMenuUIController), "StartNewGameClick")]
internal static class HostFlowStartPatch
{
	private static bool Prefix(MainMenuUIController __instance)
	{
		return HostFlow.OnStartGame(__instance);
	}
}

[HarmonyPatch(typeof(SaveFiles), "RenameSlot")]
internal static class HostFlowRenamePatch
{
	private static void Postfix(int slotId, string name)
	{
		HostFlow.Renamed(slotId, name);
	}
}

[HarmonyPatch(typeof(SaveFiles), "DeleteSlot")]
internal static class HostFlowDeletePatch
{
	private static void Postfix(int slotId)
	{
		HostFlow.Deleted(slotId);
	}
}

/// A host with no finished run in this folder still picks perks for a new shop.
[HarmonyPatch(typeof(NewGamePerksUI), "Open")]
internal static class HostFlowPerksOpenPatch
{
	private static void Postfix()
	{
		if (HostFlow.Active)
		{
			PerkScreens.Unlock();
		}
	}
}
