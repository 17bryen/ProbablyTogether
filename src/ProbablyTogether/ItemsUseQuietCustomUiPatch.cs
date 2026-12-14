using HarmonyLib;

namespace ProbablyTogether;

/// Mod windows (the game's CustomUIManager.Window) opened by an item use, such as a mod phone, opened on every copy
/// when the use was replayed. During a quiet replay the window is not made; Window already returns null when it
/// cannot make one, so mods that follow the guide stop there and keep the use's other effects.
[HarmonyPatch(typeof(CustomUIManager), "Window")]
internal static class ItemsUseQuietCustomUiPatch
{
	private static bool Prefix(ref CustomUIBuilder __result)
	{
		if (!ItemsUse.QuietUi)
		{
			return true;
		}
		__result = null;
		return false;
	}
}

/// Mod paper books (ModHelper.OpenPaper) opened by an item use: same rule. Open returns null when it cannot open one.
[HarmonyPatch(typeof(PaperBookRegistry), "Open", new System.Type[1] { typeof(PaperBookRegistry.Entry) })]
internal static class ItemsUseQuietPaperBookPatch
{
	private static bool Prefix(ref PaperUI __result)
	{
		if (!ItemsUse.QuietUi)
		{
			return true;
		}
		__result = null;
		return false;
	}
}
