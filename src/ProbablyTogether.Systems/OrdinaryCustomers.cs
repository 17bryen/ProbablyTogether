using System.Runtime.CompilerServices;
using HarmonyLib;

namespace ProbablyTogether.Systems;

/// Customers the game drew from its random pools: no storyline or named character, no aug. Only they say the mod's lines.
internal static class OrdinaryCustomers
{
	private static readonly ConditionalWeakTable<StoreClient, object> drawn = new ConditionalWeakTable<StoreClient, object>();

	private static readonly object Mark = new object();

	internal static void Drawn(StoreClient c)
	{
		if (c != null && !drawn.TryGetValue(c, out var _))
		{
			drawn.Add(c, Mark);
		}
	}

	internal static bool Is(StoreClient c)
	{
		return c != null && !c.isAug && drawn.TryGetValue(c, out var _);
	}
}

[HarmonyPatch(typeof(RandomClientPool), "Pick")]
internal static class OrdinaryCustomersPickPatch
{
	private static void Postfix(StoreClient __result)
	{
		OrdinaryCustomers.Drawn(__result);
	}
}
