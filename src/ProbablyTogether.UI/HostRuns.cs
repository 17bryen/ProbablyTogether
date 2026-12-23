using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ProbablyTogether.UI;

/// Versus runs on the hosted shops' list, among the co-op shops. Each run's folder stands under an id from FirstId up,
/// which no save slot reaches; the list's Load and Delete act on that folder instead of a slot.
internal static class HostRuns
{
	private const int FirstId = 1000000;

	private sealed class Run
	{
		public string Folder;

		public string Name = "";

		public int LobbyDay = 1;

		public int Days;

		public string Mode = "buyout";

		public bool Ended;

		public readonly List<string> Players = new List<string>();

		public string Spec = "";

		public DateTime Saved;
	}

	private static readonly Dictionary<string, int> ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<int, Run> runs = new Dictionary<int, Run>();

	private static int nextId = FirstId;

	/// A field of the list's private plate type, read through the plate itself.
	private static T PlateField<T>(object plate, string name) where T : class
	{
		return Traverse.Create(plate).Field(name).GetValue() as T;
	}

	private static int PlateSlot(object plate)
	{
		object value = Traverse.Create(plate).Field("slotId").GetValue();
		return (value is int) ? ((int)value) : (-1);
	}

	private static readonly MethodInfo showDialog = AccessTools.Method(typeof(LoadGameUI), "ShowDialog");

	private static bool warnedPlate;

	/// The game's load list is the hosted shops' list while the host flow is on, or the shop's own list in the shop.
	internal static bool Listing => HostFlow.Active || HostSaves.InGame;

	private static string Base => HostMenu.HostFolder + "/versus";

	internal static bool Is(int id)
	{
		return Listing && runs.ContainsKey(id);
	}

	/// Reads every run's record again; a run seen before keeps its id.
	private static void Scan()
	{
		runs.Clear();
		try
		{
			DirectoryInfo directoryInfo = new DirectoryInfo(Base);
			if (!directoryInfo.Exists)
			{
				return;
			}
			foreach (DirectoryInfo item in directoryInfo.GetDirectories("vs-*"))
			{
				string path = item.FullName + "/run.json";
				if (!File.Exists(path))
				{
					continue;
				}
				Run run = Read(item.FullName.Replace('\\', '/'), path);
				if (run == null)
				{
					continue;
				}
				if (!ids.TryGetValue(run.Folder, out var value))
				{
					value = nextId++;
					ids[run.Folder] = value;
				}
				runs[value] = run;
			}
		}
		catch (Exception ex)
		{
			Log.Warn("host: listing the versus runs threw: " + ex.Message);
		}
	}

	/// The list holds this run alone (the save list in the shop). Its id, or -1.
	internal static int Only(string folder)
	{
		runs.Clear();
		if (string.IsNullOrEmpty(folder) || !File.Exists(folder + "/run.json"))
		{
			return -1;
		}
		Run run = Read(folder.Replace('\\', '/'), folder + "/run.json");
		if (run == null)
		{
			return -1;
		}
		if (!ids.TryGetValue(run.Folder, out var value))
		{
			value = nextId++;
			ids[run.Folder] = value;
		}
		runs[value] = run;
		return value;
	}

	/// The run's earlier days for the list's drawer, the newest first.
	internal static List<SaveHistoryEntry> History(int id)
	{
		if (!runs.TryGetValue(id, out var value))
		{
			return null;
		}
		return Systems.VersusDays.Earlier(value.Folder).Select((Systems.VersusDays.Day d) => new SaveHistoryEntry
		{
			file = Systems.VersusDays.FilePrefix + d.Name,
			dayCount = d.LobbyDay,
			credit = d.Cash,
			saveDateTime = d.At,
			version = ""
		}).ToList();
	}

	private static Run Read(string folder, string path)
	{
		try
		{
			JObject jObject = JObject.Parse(File.ReadAllText(path));
			Run run = new Run
			{
				Folder = folder,
				Name = ((string)jObject["name"]) ?? "",
				LobbyDay = ((int?)jObject["lobbyDay"]) ?? 1,
				Days = ((int?)jObject["days"]) ?? 0,
				Mode = ((string)jObject["mode"]) ?? "buyout",
				Ended = ((bool?)jObject["ended"]) ?? false,
				Saved = File.GetLastWriteTime(path)
			};
			foreach (JToken item in (jObject["players"] as JArray) ?? new JArray())
			{
				string text = ((string)item["name"]) ?? "";
				if (text.Length > 0)
				{
					run.Players.Add(text);
				}
				// The host is player 0; its trade gives the run's icon.
				if ((((int?)item["player"]) ?? (-1)) == 0)
				{
					run.Spec = ((string)item["spec"]) ?? "";
				}
			}
			return run;
		}
		catch (Exception ex)
		{
			Log.Warn("host: the versus run in " + folder + " is unreadable and left off the list: " + ex.Message);
			return null;
		}
	}

	/// The co-op shops and the versus runs together, the most recently played first, as the list sorts.
	internal static List<int> Merge(List<int> slots)
	{
		Scan();
		if (runs.Count == 0)
		{
			return slots;
		}
		List<KeyValuePair<int, DateTime>> list = new List<KeyValuePair<int, DateTime>>();
		foreach (int slot in slots)
		{
			SavePreviewData preview = SaveUIManager.GetPreview(slot);
			list.Add(new KeyValuePair<int, DateTime>(slot, (preview != null) ? preview.lastSaveDateTime : DateTime.MinValue));
		}
		foreach (KeyValuePair<int, Run> run in runs)
		{
			list.Add(new KeyValuePair<int, DateTime>(run.Key, run.Value.Saved));
		}
		return list.OrderByDescending((KeyValuePair<int, DateTime> e) => e.Value).Select((KeyValuePair<int, DateTime> e) => e.Key).ToList();
	}

	internal static SavePreviewData Preview(int id)
	{
		if (!runs.TryGetValue(id, out var value))
		{
			return null;
		}
		SavePreviewData savePreviewData = new SavePreviewData
		{
			slotId = id,
			dayCount = value.LobbyDay,
			lastSaveDateTime = value.Saved,
			customName = Title(value),
			version = ""
		};
		if (Trade(value, out var result))
		{
			savePreviewData.startType = result;
		}
		return savePreviewData;
	}

	private static bool Trade(Run run, out NewGameData.StartType type)
	{
		type = default(NewGameData.StartType);
		return run.Spec.Length > 0 && !run.Spec.All(char.IsDigit) && Enum.TryParse<NewGameData.StartType>(run.Spec, ignoreCase: true, out type);
	}

	private static string Title(Run run)
	{
		return (run.Name.Length > 0) ? run.Name : Lang.Tr("Rival Shops run");
	}

	private static string ModeLabel(Run run)
	{
		return (run.Mode == "days") ? Lang.Tr("Best score on the last day") : Lang.Tr("Buyout race");
	}

	/// After the game fills a plate: a versus run's own lines, and only the buttons that act on its folder.
	internal static void Dress(object plate)
	{
		if (plate == null)
		{
			return;
		}
		try
		{
			int key = PlateSlot(plate);
			RectTransform rectTransform = PlateField<RectTransform>(plate, "root");
			Transform transform = ((Object)(object)rectTransform != (Object)null) ? rectTransform.Find("Body") : null;
			Run value = null;
			bool flag = Listing && runs.TryGetValue(key, out value);
			// Plates are reused from row to row: set the buttons both ways.
			Transform transform2 = ((Object)(object)transform != (Object)null) ? transform.Find("Duplicate") : null;
			if ((Object)(object)transform2 != (Object)null)
			{
				transform2.gameObject.SetActive(!HostSaves.InGame);
			}
			Transform transform4 = ((Object)(object)transform != (Object)null) ? transform.Find("Delete") : null;
			if ((Object)(object)transform4 != (Object)null)
			{
				transform4.gameObject.SetActive(!HostSaves.InGame);
			}
			Transform transform3 = ((Object)(object)transform != (Object)null) ? transform.Find("LoadLatest") : null;
			if ((Object)(object)transform3 != (Object)null)
			{
				transform3.gameObject.SetActive(!flag || !value.Ended || HostSaves.InGame);
			}
			if (!flag)
			{
				return;
			}
			TextMeshProUGUI textMeshProUGUI = PlateField<TextMeshProUGUI>(plate, "title");
			TextMeshProUGUI textMeshProUGUI2 = PlateField<TextMeshProUGUI>(plate, "info");
			TextMeshProUGUI textMeshProUGUI3 = PlateField<TextMeshProUGUI>(plate, "version");
			Image image = PlateField<Image>(plate, "icon");
			if ((Object)(object)textMeshProUGUI != (Object)null)
			{
				textMeshProUGUI.text = Title(value);
			}
			if ((Object)(object)textMeshProUGUI2 != (Object)null)
			{
				string text = (value.Days > 0) ? Lang.Trf("Day {0} of {1}", value.LobbyDay, value.Days) : Lang.Trf("Day {0}", value.LobbyDay);
				textMeshProUGUI2.text = Lang.Tr("Rival Shops") + " | " + text + ((value.Players.Count > 0) ? (" | " + string.Join(", ", value.Players)) : "");
			}
			if ((Object)(object)textMeshProUGUI3 != (Object)null)
			{
				textMeshProUGUI3.text = ModeLabel(value) + (value.Ended ? (" | " + Lang.Tr("Ended")) : "");
			}
			if ((Object)(object)image != (Object)null && !Trade(value, out var _))
			{
				image.enabled = false;
			}
		}
		catch (Exception ex)
		{
			if (!warnedPlate)
			{
				warnedPlate = true;
				Log.Warn("ui: a versus run's plate on the list could not be filled: " + ex.Message);
			}
		}
	}

	internal static void Busy()
	{
		Say(Lang.Tr("That save is in the lobby now."));
	}

	internal static string FolderOf(int id)
	{
		return (Listing && runs.TryGetValue(id, out var value)) ? value.Folder : null;
	}

	internal static bool IsPlate(object plate)
	{
		try
		{
			return plate != null && Is(PlateSlot(plate));
		}
		catch
		{
			return false;
		}
	}

	/// Load on a versus run continues that run; on one of its earlier days, the run goes back to that day first.
	/// True when the id is a run's.
	internal static bool Load(int id, string file)
	{
		if (!Listing || !runs.TryGetValue(id, out var value))
		{
			return false;
		}
		NewGameUIElements.PlayClick();
		if (!string.IsNullOrEmpty(file))
		{
			string text0 = file.StartsWith(Systems.VersusDays.FilePrefix, StringComparison.Ordinal) ? Systems.VersusDays.Rollback(value.Folder, file.Substring(Systems.VersusDays.FilePrefix.Length)) : "not a day of the run";
			if (text0 != null)
			{
				Log.Warn("host: the run did not go back to " + file + ": " + text0);
				Say(Lang.Tr("That save could not be loaded."));
				return true;
			}
			value.Ended = false;
		}
		if (value.Ended)
		{
			Say(Lang.Tr("That Rival Shops run is over."));
			return true;
		}
		string text = HostFlow.ContinueVersus(value.Folder);
		if (text != null)
		{
			Say(text);
		}
		return true;
	}

	/// Delete on a versus run removes that run's folder and nothing else. True when the id is a run's.
	internal static bool Delete(int id)
	{
		if (!Listing || !runs.TryGetValue(id, out var value))
		{
			return false;
		}
		try
		{
			string fullPath = Path.GetFullPath(value.Folder);
			string fullPath2 = Path.GetFullPath(Base);
			DirectoryInfo directoryInfo = new DirectoryInfo(fullPath);
			// Only a vs-* folder directly in the hosted shops' versus folder.
			if (directoryInfo.Parent == null || !string.Equals(Path.GetFullPath(directoryInfo.Parent.FullName).TrimEnd('\\', '/'), fullPath2.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) || !directoryInfo.Name.StartsWith("vs-", StringComparison.Ordinal))
			{
				Log.Warn("host: versus run '" + value.Name + "' not deleted: " + value.Folder + " is not a run folder of the hosted shops");
				return true;
			}
			if (directoryInfo.Exists)
			{
				directoryInfo.Delete(recursive: true);
			}
			// The entry goes at the list's next read, which follows the delete.
			ids.Remove(value.Folder);
			Log.Info("host: versus run '" + value.Name + "' deleted from the list of hosted shops (" + value.Folder + ")");
		}
		catch (Exception ex)
		{
			Log.Warn("host: versus run '" + value.Name + "' could not be deleted: " + ex.Message);
			Say(Lang.Tr("The Rival Shops run could not be deleted: ") + ex.Message);
		}
		return true;
	}

	internal static int Duplicates;

	internal static int Renames;

	/// A plate the host clicked last: a second click on its name renames it.
	private static int selected = -1;

	/// The game's own copy name, as its Duplicate gives a save.
	internal static string CopyName(string name)
	{
		return LocHelper.GetLocalizedOrDefault("MainMenu", "load_copy_name", "{0} (copy)", name);
	}

	/// Sets a field of the run's record and of every kept day's record, so a rollback keeps it.
	private static void SetRunField(string folder, string key, string value)
	{
		List<string> list = new List<string> { folder + "/run.json" };
		if (System.IO.Directory.Exists(folder + "/days"))
		{
			list.AddRange(System.IO.Directory.GetFiles(folder + "/days", "run.json", SearchOption.AllDirectories));
		}
		foreach (string item in list)
		{
			if (File.Exists(item))
			{
				JObject jObject = JObject.Parse(File.ReadAllText(item));
				jObject[key] = value;
				File.WriteAllText(item, jObject.ToString());
			}
		}
	}

	/// Duplicate on a run: the whole folder, its players' copies and kept days included, under a run id of its own.
	/// True when the id is a run's.
	internal static bool Duplicate(int id)
	{
		if (!Listing || !runs.TryGetValue(id, out var value))
		{
			return false;
		}
		NewGameUIElements.PlayClick();
		try
		{
			string text = "vs-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
			string text2 = text;
			int num = 2;
			while (System.IO.Directory.Exists(Base + "/" + text2))
			{
				text2 = text + "-" + num;
				num++;
			}
			string text3 = Base + "/" + text2;
			CopyTree(value.Folder, text3);
			SetRunField(text3, "run", text2);
			SetRunField(text3, "name", CopyName(Title(value)));
			Duplicates++;
			Log.Info("host: versus run '" + value.Name + "' duplicated as " + text3);
			AccessTools.Method(typeof(LoadGameUI), "RebuildList")?.Invoke(null, null);
		}
		catch (Exception ex)
		{
			Log.Warn("host: versus run '" + value.Name + "' could not be duplicated: " + ex.Message);
			Say(LocHelper.GetLocalizedOrDefault("MainMenu", "load_duplicate_failed", "The save could not be copied."));
		}
		return true;
	}

	private static void CopyTree(string from, string to)
	{
		System.IO.Directory.CreateDirectory(to);
		foreach (string file in System.IO.Directory.GetFiles(from))
		{
			File.Copy(file, to + "/" + Path.GetFileName(file));
		}
		foreach (string dir in System.IO.Directory.GetDirectories(from))
		{
			CopyTree(dir, to + "/" + Path.GetFileName(dir));
		}
	}

	/// The run's new name goes into its record. True when the id is a run's.
	internal static bool Rename(int id, string name)
	{
		if (!runs.TryGetValue(id, out var value))
		{
			return false;
		}
		string text = (name ?? "").Trim();
		if (text.Length == 0)
		{
			return true;
		}
		try
		{
			SetRunField(value.Folder, "name", text);
			value.Name = text;
			Renames++;
			Log.Info("host: versus run in " + value.Folder + " is now called '" + text + "'");
		}
		catch (Exception ex)
		{
			Log.Warn("host: the versus run's new name was not kept: " + ex.Message);
		}
		return true;
	}

	internal static void Selected(object plate)
	{
		if (plate != null)
		{
			selected = PlateSlot(plate);
		}
	}

	/// A click on a plate's name: the first selects the plate, a second one renames it.
	internal static bool RenameNow(object plate)
	{
		if (HostSaves.InGame)
		{
			return false;
		}
		if (!Listing || plate == null)
		{
			return true;
		}
		int num = PlateSlot(plate);
		object obj = Traverse.Create(typeof(LoadGameUI)).Field("expandedIndex").GetValue();
		object obj2 = Traverse.Create(plate).Field("index").GetValue();
		if (num == selected || Equals(obj, obj2))
		{
			selected = num;
			return true;
		}
		AccessTools.Method(typeof(LoadGameUI), "ToggleExpanded")?.Invoke(null, new object[1] { plate });
		selected = num;
		return false;
	}

	/// A line on the list's own dialog; the notice corner when the list is not up.
	private static void Say(string text)
	{
		try
		{
			if (showDialog != null && LoadGameUI.IsOpen)
			{
				showDialog.Invoke(null, new object[4]
				{
					Lang.Tr("Your shops"),
					text,
					null,
					false
				});
				return;
			}
		}
		catch
		{
		}
		Notices.Show(text, "host");
	}
}

[HarmonyPatch(typeof(SaveUIManager), "GetOrderedSlotIds")]
internal static class HostRunsOrderPatch
{
	private static void Postfix(ref List<int> __result)
	{
		if (HostSaves.InGame)
		{
			__result = HostSaves.Ids();
		}
		else if (HostRuns.Listing && __result != null)
		{
			__result = HostRuns.Merge(__result);
		}
	}
}

[HarmonyPatch(typeof(SaveFiles), "LoadHistory")]
internal static class HostRunsHistoryPatch
{
	private static void Postfix(int slotId, ref List<SaveHistoryEntry> __result)
	{
		if (HostRuns.Is(slotId))
		{
			__result = HostRuns.History(slotId) ?? __result;
		}
	}
}

[HarmonyPatch(typeof(SaveUIManager), "GetPreview")]
internal static class HostRunsPreviewPatch
{
	private static void Postfix(int slotId, ref SavePreviewData __result)
	{
		if (__result == null && HostRuns.Listing)
		{
			__result = HostRuns.Preview(slotId);
		}
	}
}

[HarmonyPatch(typeof(LoadGameUI), "Bind")]
internal static class HostRunsBindPatch
{
	private static void Postfix(object plate)
	{
		HostRuns.Dress(plate);
	}
}

[HarmonyPatch(typeof(LoadGameUI), "OnLoadClicked")]
internal static class HostRunsLoadPatch
{
	private static bool Prefix(int slotId, string file)
	{
		if (HostFlow.SwapTo(slotId, file))
		{
			return false;
		}
		if (HostSaves.InGame)
		{
			HostSaves.Load(slotId, file);
			return false;
		}
		return !HostRuns.Load(slotId, file);
	}
}

/// Runs before the game's own delete; the game's index never held a run.
[HarmonyPatch(typeof(SaveFiles), "DeleteSlot")]
internal static class HostRunsDeletePatch
{
	private static bool Prefix(int slotId)
	{
		if (HostFlow.HoldsSave(slotId))
		{
			HostRuns.Busy();
			return false;
		}
		return !HostRuns.Delete(slotId);
	}
}

[HarmonyPatch(typeof(LoadGameUI), "OnDuplicateClicked")]
internal static class HostRunsDuplicatePatch
{
	private static bool Prefix(int slotId)
	{
		return !HostRuns.Duplicate(slotId);
	}
}

[HarmonyPatch(typeof(SaveFiles), "RenameSlot")]
internal static class HostRunsRenameSlotPatch
{
	private static bool Prefix(int slotId, string name)
	{
		return !(HostRuns.Is(slotId) && HostRuns.Rename(slotId, name));
	}
}

[HarmonyPatch(typeof(LoadGameUI), "ToggleExpanded")]
internal static class HostRunsSelectPatch
{
	private static void Postfix(object plate)
	{
		HostRuns.Selected(plate);
	}
}

[HarmonyPatch(typeof(SaveFiles), "DuplicateSlot")]
internal static class HostFlowDuplicatePatch
{
	private static void Postfix(int slotId, string copyName, int __result)
	{
		HostFlow.Duplicated(slotId, __result, copyName);
	}
}

/// On the hosted shops' list the name renames on a second click, once its plate is selected.
[HarmonyPatch(typeof(LoadGameUI), "BeginRename")]
internal static class HostRunsRenamePatch
{
	private static bool Prefix(object plate)
	{
		return HostRuns.RenameNow(plate);
	}
}
