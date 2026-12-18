using HarmonyLib;

namespace ProbablyTogether;

[HarmonyPatch(typeof(AchievementTracker), "Unlock")]
internal static class SupAchievementUnlock
{
	private static bool Prefix(string apiName)
	{
		if (!Suppress.BlockAchievements)
		{
			return true;
		}
		Suppress.BlockedAchievements++;
		Log.Info("server: Steam achievement " + apiName + " not written (" + (Suppress.TestCopy ? "test copy" : "dedicated server") + ")");
		return false;
	}
}
