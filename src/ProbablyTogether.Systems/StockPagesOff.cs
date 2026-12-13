using HarmonyLib;

namespace ProbablyTogether.Systems;

/// Game 1.0.1.5 pages a seller's offers that do not fit the front counter (StockPageHelper).
/// Each copy pages and flips on its own, so in co-op offers go straight to the counter as before:
/// what does not fit is skipped the same way on every copy.
[HarmonyPatch(typeof(StockPageHelper), "IsPagingFor")]
internal static class StockPagesOff
{
	private static bool Prefix(ref bool __result)
	{
		if (!Net.IsOnline)
		{
			return true;
		}
		__result = false;
		return false;
	}
}
