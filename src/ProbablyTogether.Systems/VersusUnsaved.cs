using System;

namespace ProbablyTogether.Systems;

/// Versus: goods the mod puts in a shop count as delivered only once the game has written a save holding them. Until
/// then each system keeps them as placed-but-unsaved in its run-folder file; a load of the game puts them back to wait,
/// because the save it loads was written before they were placed. The commit is written just before the game's save,
/// so a crash can lose such a delivery but never deliver it twice.
internal static class VersusUnsaved
{
	/// The game's loads of a shop this session; each system compares it with the last it handled.
	internal static int Loads { get; private set; }

	/// Saves written with placed goods committed.
	internal static int Commits { get; private set; }

	internal static void GameLoaded()
	{
		Loads++;
		Log.Info("versus: the game loads a shop (load " + Loads + "); goods placed since its last save go back to wait");
	}

	/// PlayerStore.WriteSlotFile is about to write the slot.
	internal static void SaveStarting()
	{
		Guard("requests", VersusRequests.SaveStarting);
		Guard("parcels", VersusParcels.SaveStarting);
		Guard("loot", VersusEffects.SaveStarting);
		Commits++;
	}

	/// The write threw: the slot keeps what it had, so the goods are placed-but-unsaved again.
	internal static void SaveFailed()
	{
		Guard("requests", VersusRequests.SaveFailed);
		Guard("parcels", VersusParcels.SaveFailed);
		Guard("loot", VersusEffects.SaveFailed);
	}

	internal static void SaveDone()
	{
		Guard("requests", VersusRequests.SaveDone);
		Guard("parcels", VersusParcels.SaveDone);
		Guard("loot", VersusEffects.SaveDone);
	}

	private static void Guard(string what, Action a)
	{
		try
		{
			a();
		}
		catch (Exception ex)
		{
			Log.Error("versus: keeping the " + what + " placed in a shop at the game's save threw: " + ex);
		}
	}
}
