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

