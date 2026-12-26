using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// Versus: when the bedtime timer closes a shop, the game's story and scripted visitors still waiting are booked for
/// the next morning with the game's own future-visitor queue, instead of being lost with the rest of the queue.
internal static class VersusVisitors
{
	private static readonly ConditionalWeakTable<StoreClient, object> made = new ConditionalWeakTable<StoreClient, object>();

	private static readonly object Mark = new object();

	/// The game's visitors the mod sends for its own reasons: they keep their own state.
	private static readonly HashSet<string> ModIds = new HashSet<string>(StringComparer.Ordinal)
	{
		VersusEffectsSecurity.InspectorId,
		VersusEffectsCustomers.DiscountId,
		VersusWalkOuts.FeedbackId
	};

	/// The visitor at the counter when the player last picked a choice: their visit has had its say.
	private static StoreClientInstance choseWith;

	internal static int Booked;

	internal static string LastBooked = "";

	/// A visitor the mod put in the queue (a rival's walk-out, a sent customer).
	internal static void Made(StoreClient c)
	{
		if (c != null && !made.TryGetValue(c, out object _))
		{
			made.Add(c, Mark);
		}
	}

	internal static bool Rebookable(StoreClient c)
	{
		if (c == null || string.IsNullOrEmpty(c.identifier) || !StoreClientListDict.storeClientDict.ContainsKey(c.identifier))
		{
			return false;
		}
		if (OrdinaryCustomers.Is(c) || c.isAug || made.TryGetValue(c, out object _) || VersusIntel.IsIntel(c))
		{
			return false;
		}
		if (ModIds.Contains(c.identifier) || VersusEffectsCustomers.TimeWasterIds.Contains(c.identifier))
		{
			return false;
		}
		if (c.isSecurity || c.isWanted)
		{
			return false;
		}
		StoreClient.ClientIntent intent = c.clientIntent;
		return intent != StoreClient.ClientIntent.INSPECTION && intent != StoreClient.ClientIntent.RENT && intent != StoreClient.ClientIntent.LOAN_SHARK;
	}

	/// Before the timer closes the shop: the waiting visitors to book again, and the one at the counter if their
	/// visit was cut before the player answered them.
	internal static List<string> Waiting(PlayerStore ps)
	{
		List<string> list = new List<string>();
		StoreClientInstance current = ps?.currentClientInstance;
		if (current != null && current != choseWith)
		{
			StoreClient blueprint = current.GetClientBlueprint();
			if (Rebookable(blueprint))
			{
				list.Add(blueprint.identifier);
			}
		}
		List<StoreClient> stack = ps?.storeClientManager?.clientStack;
		if (stack != null)
		{
			foreach (StoreClient c in stack)
			{
				if (Rebookable(c) && !list.Contains(c.identifier))
				{
					list.Add(c.identifier);
				}
			}
		}
		return list;
	}

	/// After the shop closed: each one comes the next morning, unless the game already has them booked.
	internal static void BookTomorrow(PlayerStore ps, List<string> ids)
	{
		if (ps == null || ids == null || ids.Count == 0)
		{
			return;
		}
		List<string> future = ps.futurStoreClientIdQueue ?? new List<string>();
		List<string> names = new List<string>();
		foreach (string id in ids)
		{
			if (future.Contains(id))
			{
				Log.Info("versus: " + id + " was waiting at bedtime and is already booked to come back");
				continue;
			}
			try
			{
				ps.QueueFuturClient(id, 1);
			}
			catch (Exception ex)
			{
				Log.Error("versus: booking " + id + " for tomorrow threw: " + ex);
				continue;
			}
			if (!(ps.futurStoreClientIdQueue?.Contains(id) ?? false))
			{
				Log.Warn("versus: " + id + " was waiting at bedtime; the game did not book them");
				continue;
			}
			Booked++;
			LastBooked = id;
			names.Add(StoreClientListDict.GetClientDisplayName(id) ?? id);
			Log.Info("versus: " + id + " was waiting at bedtime: booked for tomorrow morning");
		}
		if (names.Count > 0)
		{
			ProbablyTogether.UI.Notices.Show(Lang.Trf("Bedtime came before {0} reached your counter. They come back tomorrow.", string.Join(", ", names.Distinct())), "versus");
		}
	}

	internal static void Chose()
	{
		choseWith = PlayerStore.Instance?.currentClientInstance;
	}
}

[HarmonyPatch(typeof(DialogUIManager), "SelectChoice")]
internal static class VersusVisitorsChoicePatch
{
	private static void Postfix()
	{
		if (Net.Versus)
		{
			VersusVisitors.Chose();
		}
	}
}
