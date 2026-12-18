using HarmonyLib;

namespace ProbablyTogether;

[HarmonyPatch(typeof(AchievementTracker), "IncrementCountAndUnlock")]
internal static class SupAchievementIncrement
{
	private static bool Prefix(string statName)
	{
		if (!Suppress.BlockAchievements)
		{
			return true;
		}
		Suppress.BlockedAchievements++;
		Log.Info("server: Steam stat " + statName + " not written (" + (Suppress.TestCopy ? "test copy" : "dedicated server") + ")");
		return false;
	}
}
