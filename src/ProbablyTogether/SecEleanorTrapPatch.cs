using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace ProbablyTogether;

/// Keeps the visit number each Eleanor crate trap was armed with, so a client following the server's arrest writes the same story fields.
[HarmonyPatch]
internal static class SecEleanorTrapPatch
{
	private sealed class Visit
	{
		internal int N;
	}

	private static readonly ConditionalWeakTable<StoreClient, Visit> visits = new ConditionalWeakTable<StoreClient, Visit>();

	private static readonly MethodBase target = SecHook.Check(() => AccessTools.Method(typeof(StoreClientUniqueList), "AddEleanorCrateTrap", new[] { typeof(StoreClient), typeof(int) }, (System.Type[])null), "StoreClientUniqueList.AddEleanorCrateTrap");

	private static bool Prepare()
	{
		return target != null;
	}

	private static MethodBase TargetMethod()
	{
		return target;
	}

	private static void Postfix(StoreClient eleanor, int visit)
	{
		if (eleanor != null)
		{
			visits.Remove(eleanor);
			visits.Add(eleanor, new Visit { N = visit });
		}
	}

	internal static int VisitOf(StoreClient c)
	{
		if (c == null || !visits.TryGetValue(c, out var v))
		{
			return 0;
		}
		return v.N;
	}
}
