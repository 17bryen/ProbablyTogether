using System.Reflection;
using HarmonyLib;

namespace ProbablyTogether;

[HarmonyPatch(typeof(SaveFiles), "RotateIntoHistory")]
internal static class RotateIntoHistoryPatch
{
	private static bool Prefix(ref string __result)
	{
		if (!Snapshot.Capturing && !Snapshot.SuppressRotate)
		{
			return true;
		}
		__result = null;
		return false;
	}
}

[HarmonyPatch(typeof(SaveFiles), "RotateLatestIntoHistory")]
internal static class RotateLatestIntoHistoryPatch
{
	private static bool Prefix(ref string __result)
	{
		if (!Snapshot.Capturing && !Snapshot.SuppressRotate)
		{
			return true;
		}
		__result = null;
		return false;
	}
}

/// A snapshot capture writes no slot file, so the slot's latest save stays where it is.
[HarmonyPatch(typeof(SaveFiles), "SetAsideLatest")]
internal static class SetAsideLatestPatch
{
	private static bool Prefix(ref string __result)
	{
		if (!Snapshot.Capturing)
		{
			return true;
		}
		__result = null;
		return false;
	}
}

[HarmonyPatch(typeof(SaveFiles), "DiscardSetAside")]
internal static class DiscardSetAsidePatch
{
	private static bool Prefix()
	{
		return !Snapshot.Capturing;
	}
}

[HarmonyPatch(typeof(SaveFiles), "TrimHistoryDays")]
internal static class TrimHistoryDaysPatch
{
	private static bool Prefix()
	{
		return !Snapshot.Capturing;
	}
}

/// What a snapshot capture's run of PlayerStore.SaveGame changes besides the slot file, put back after it.
internal sealed class CaptureKeep
{
	private static readonly FieldInfo fLoadedEarlier = AccessTools.Field(typeof(PlayerStore), "loadedEarlierDay");

	private int slot;

	private SavePreviewData preview;

	private object loadedEarlier;

	internal static CaptureKeep Take(PlayerStore store)
	{
		CaptureKeep captureKeep = new CaptureKeep
		{
			slot = store.saveSlotId
		};
		try
		{
			captureKeep.preview = SaveFiles.IndexLoad<SavePreviewData>("preview_" + store.saveSlotId, null);
			captureKeep.loadedEarlier = fLoadedEarlier?.GetValue(store);
		}
		catch (System.Exception ex)
		{
			Log.Warn("server: the slot's preview was not read before a snapshot: " + ex.Message);
		}
		return captureKeep;
	}

	internal void Restore(PlayerStore store)
	{
		try
		{
			if (loadedEarlier != null)
			{
				fLoadedEarlier.SetValue(store, loadedEarlier);
			}
			if (preview != null && store.saveSlotId == slot)
			{
				SaveFiles.IndexSave("preview_" + slot, preview);
				SaveUIManager.UpdateCacheEntry(slot, preview);
			}
		}
		catch (System.Exception ex)
		{
			Log.Warn("server: the slot's preview was not put back after a snapshot: " + ex.Message);
		}
	}
}
