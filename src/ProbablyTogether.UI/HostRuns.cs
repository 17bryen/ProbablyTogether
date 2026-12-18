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

	private static readonly Type plateType = AccessTools.Inner(typeof(LoadGameUI), "Plate");

	private static readonly FieldInfo plateSlot = (plateType != null) ? AccessTools.Field(plateType, "slotId") : null;

	private static readonly FieldInfo plateRoot = (plateType != null) ? AccessTools.Field(plateType, "root") : null;

	private static readonly FieldInfo plateTitle = (plateType != null) ? AccessTools.Field(plateType, "title") : null;

	private static readonly FieldInfo plateInfo = (plateType != null) ? AccessTools.Field(plateType, "info") : null;

	private static readonly FieldInfo plateVersion = (plateType != null) ? AccessTools.Field(plateType, "version") : null;

	private static readonly FieldInfo plateIcon = (plateType != null) ? AccessTools.Field(plateType, "icon") : null;

	private static readonly MethodInfo showDialog = AccessTools.Method(typeof(LoadGameUI), "ShowDialog");

	private static bool warnedPlate;

	/// The game's load list is the hosted shops' list while the host flow is on.
	internal static bool Listing => HostFlow.Active;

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
		return (run.Name.Length > 0) ? run.Name : Lang.Tr("Versus run");
	}

	private static string ModeLabel(Run run)
	{
		return (run.Mode == "days") ? Lang.Tr("Best score on the last day") : Lang.Tr("Buyout race");
	}

	/// After the game fills a plate: a versus run's own lines, and only the buttons that act on its folder.
	internal static void Dress(object plate)
	{
		if (plate == null || plateSlot == null || plateRoot == null)
		{
			return;
		}
		try
		{
			int key = (int)plateSlot.GetValue(plate);
			RectTransform rectTransform = plateRoot.GetValue(plate) as RectTransform;
			Transform transform = ((Object)(object)rectTransform != (Object)null) ? rectTransform.Find("Body") : null;
			Run value = null;
			bool flag = Listing && runs.TryGetValue(key, out value);
			// Plates are reused from row to row: set the buttons both ways.
			Transform transform2 = ((Object)(object)transform != (Object)null) ? transform.Find("Duplicate") : null;
			if ((Object)(object)transform2 != (Object)null)
			{
				transform2.gameObject.SetActive(!flag);
			}
			Transform transform3 = ((Object)(object)transform != (Object)null) ? transform.Find("LoadLatest") : null;
			if ((Object)(object)transform3 != (Object)null)
			{
				transform3.gameObject.SetActive(!flag || !value.Ended);
			}
			if (!flag)
			{
				return;
			}
			TextMeshProUGUI textMeshProUGUI = plateTitle?.GetValue(plate) as TextMeshProUGUI;
			TextMeshProUGUI textMeshProUGUI2 = plateInfo?.GetValue(plate) as TextMeshProUGUI;
			TextMeshProUGUI textMeshProUGUI3 = plateVersion?.GetValue(plate) as TextMeshProUGUI;
			Image image = plateIcon?.GetValue(plate) as Image;
			if ((Object)(object)textMeshProUGUI != (Object)null)
			{
				textMeshProUGUI.text = Title(value);
			}
			if ((Object)(object)textMeshProUGUI2 != (Object)null)
			{
				string text = (value.Days > 0) ? Lang.Trf("Day {0} of {1}", value.LobbyDay, value.Days) : Lang.Trf("Day {0}", value.LobbyDay);
				textMeshProUGUI2.text = Lang.Tr("Versus") + " | " + text + ((value.Players.Count > 0) ? (" | " + string.Join(", ", value.Players)) : "");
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

	internal static bool IsPlate(object plate)
	{
		try
		{
			return plate != null && plateSlot != null && Is((int)plateSlot.GetValue(plate));
		}
		catch
		{
			return false;
		}
	}

	/// Load on a versus run continues that run. True when the id is a run's.
	internal static bool Load(int id)
	{
		if (!Listing || !runs.TryGetValue(id, out var value))
		{
			return false;
		}
		NewGameUIElements.PlayClick();
		if (value.Ended)
		{
			Say(Lang.Tr("That versus run is over."));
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
			Say(Lang.Tr("The versus run could not be deleted: ") + ex.Message);
		}
		return true;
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
		if (HostRuns.Listing && __result != null)
		{
			__result = HostRuns.Merge(__result);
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
	private static bool Prefix(int slotId)
	{
		return !HostRuns.Load(slotId);
	}
}

/// Runs before the game's own delete; the game's index never held a run.
[HarmonyPatch(typeof(SaveFiles), "DeleteSlot")]
internal static class HostRunsDeletePatch
{
	private static bool Prefix(int slotId)
	{
		return !HostRuns.Delete(slotId);
	}
}

[HarmonyPatch(typeof(LoadGameUI), "OnDuplicateClicked")]
internal static class HostRunsDuplicatePatch
{
	private static bool Prefix(int slotId)
	{
		return !HostRuns.Is(slotId);
	}
}

/// A run's name is its run.json's; the plate's title does not rename it.
[HarmonyPatch(typeof(LoadGameUI), "BeginRename")]
internal static class HostRunsRenamePatch
{
	private static bool Prefix(object plate)
	{
		return !HostRuns.IsPlate(plate);
	}
}
