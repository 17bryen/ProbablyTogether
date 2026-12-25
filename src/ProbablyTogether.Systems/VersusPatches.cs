using System;
using HarmonyLib;

namespace ProbablyTogether.Systems;

/// Versus: the end-of-day button asks the host for bedtime and greys out; the night runs when the host calls it (Versus.NightTick).
[HarmonyPatch(typeof(EndOfDayUIManager), "OnEndDayButtonClick")]
internal static class VersusEndDayPatch
{
	private static bool Prefix()
	{
		if (!Net.Versus || Versus.NightAllowed || Versus.Ended)
		{
			return true;
		}
		Versus.PressBed(on: true);
		ProbablyTogether.UI.BedMenu.GreyEndDay();
		return false;
	}
}

/// Versus: closing the end-of-day screen takes a bedtime request back.
[HarmonyPatch(typeof(EndOfDayUIManager), "CloseUI")]
internal static class VersusEndDayClosePatch
{
	private static void Postfix()
	{
		if (Net.Versus && Versus.LocalReady && !Versus.NightAllowed)
		{
			Versus.PressBed(on: false);
		}
	}
}

/// Versus: every save the game writes goes to the host's copy. Goods placed since the last save are committed just
/// before the write (VersusUnsaved), and put back as unsaved if it throws.
[HarmonyPatch(typeof(PlayerStore), "WriteSlotFile")]
internal static class VersusSavedPatch
{
	private static bool midday;

	private static void Prefix(PlayerStore __instance, out bool __state)
	{
		__state = Net.Versus && !Snapshot.Capturing;
		midday = __instance != null && (int)__instance.storeState != 2;
		if (__state)
		{
			VersusUnsaved.SaveStarting();
		}
	}

	private static void Postfix(PlayerStore __instance)
	{
		if (Net.Versus && !Snapshot.Capturing && __instance != null)
		{
			Versus.OnSlotWritten(__instance.saveSlotId, midday);
		}
	}

	private static Exception Finalizer(Exception __exception, bool __state)
	{
		if (__state)
		{
			if (__exception != null)
			{
				VersusUnsaved.SaveFailed();
			}
			else
			{
				VersusUnsaved.SaveDone();
			}
		}
		return __exception;
	}
}

/// Versus: the buyout is priced by the lobby's day, so a late joiner or a reset does not buy cheaper.
[HarmonyPatch(typeof(PlayerStore), "GetStoreBuyPrice")]
internal static class VersusBuyPricePatch
{
	private static bool Prefix(PlayerStore __instance, bool applyDownPayment, ref int __result)
	{
		if (!Net.Versus || Versus.Rules == null)
		{
			return true;
		}
		__result = applyDownPayment ? (Versus.BuyPrice() - __instance.GetMortgageDownPayment()) : Versus.BuyPrice();
		return false;
	}
}

/// A player's own versus shop takes the host's difficulty: after the perks the game starts without its difficulty screen.
[HarmonyPatch(typeof(MainMenuUIController), "OnPerksContinue")]
internal static class VersusSkipDifficultyPatch
{
	private static bool Prefix(MainMenuUIController __instance)
	{
		if (!Net.Versus || Net.LinkHost || !Versus.Picking || Versus.Rules == null)
		{
			return true;
		}
		NewGameData instance = NewGameData.Instance;
		Difficulty difficulty = Difficulty.Get(Versus.Rules.difficulty);
		instance.difficultyId = Versus.Rules.difficulty;
		instance.hardMode = difficulty != null && difficulty.IsAtLeast("hard");
		instance.endlessMode = false;
		instance.skipIntro = Versus.SkipsIntro(instance.startType);
		Log.Info("versus: the host's difficulty (" + Versus.Rules.difficulty + "); no difficulty screen");
		__instance.OnPerkFinishedClick();
		return false;
	}
}

/// A versus run has a set number of days: the difficulty screen shows no endless mode.
[HarmonyPatch(typeof(NewGameDifficultyUI), "Open")]
internal static class VersusNoEndlessPatch
{
	private static void Postfix()
	{
		if (!Net.Versus && !ProbablyTogether.UI.HostFlow.VersusFlow)
		{
			return;
		}
		NewGameData.Instance.endlessMode = false;
		NewGameDifficultyFrame newGameDifficultyFrame = Traverse.Create(typeof(NewGameDifficultyUI)).Field("frame").GetValue<NewGameDifficultyFrame>();
		if (newGameDifficultyFrame?.endless?.root != null)
		{
			newGameDifficultyFrame.endless.root.gameObject.SetActive(false);
		}
	}
}


/// Versus: a reset's new game starts on the lobby's day (the game's own starting day).
[HarmonyPatch(typeof(PlayerStore), "StartNewGame")]
internal static class VersusStartDayPatch
{
	private static void Prefix(PlayerStore __instance)
	{
		Versus.BeforeNewGame(__instance);
		if (Net.Versus)
		{
			VersusUnsaved.GameLoaded();
		}
	}

	private static void Postfix(PlayerStore __instance)
	{
		Versus.AfterNewGame(__instance);
	}
}

/// Versus: a loaded shop gets back the day it started on.
[HarmonyPatch(typeof(PlayerStore), "LoadGame")]
internal static class VersusStartDayLoadPatch
{
	private static void Prefix()
	{
		if (Net.Versus)
		{
			VersusUnsaved.GameLoaded();
		}
	}

	private static void Postfix(PlayerStore __instance)
	{
		Versus.AfterLoadGame(__instance);
	}
}

/// Versus: a reset's first save takes the old shop's slot, so the run folder keeps one live save.
[HarmonyPatch(typeof(SaveFiles), "NextFreeSlotId")]
internal static class VersusResetSlotPatch
{
	private static bool Prefix(ref int __result)
	{
		int num = Versus.TakeResetSlot();
		if (num < 0)
		{
			return true;
		}
		__result = num;
		return false;
	}
}

/// Versus: a shop that started after day 1 gets its trade's opening visits on its own days 1, 2, 3...
/// The game's day counter is set to the shop's own day while these run.
[HarmonyPatch]
internal static class VersusShopDayVisitsPatch
{
	private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
	{
		foreach (string name in new string[3] { "HandleSkipClient", "HandleCartelClient", "HandleContentUnlockClient" })
		{
			System.Reflection.MethodInfo methodInfo = AccessTools.Method(typeof(StoreClientManager), name, System.Type.EmptyTypes, (System.Type[])null);
			if (methodInfo != null)
			{
				yield return methodInfo;
			}
		}
	}

	private static void Prefix(out int __state)
	{
		__state = -1;
		StoreStation instance = StoreStation.Instance;
		if (!Net.Versus || instance == null)
		{
			return;
		}
		int num = Versus.StartDayOf(PlayerStore.Instance);
		if (num > 1)
		{
			__state = instance.dayCounter;
			instance.dayCounter = __state - num + 1;
		}
	}

	[HarmonyPriority(Priority.First)]
	private static void Postfix(ref int __state)
	{
		Restore(ref __state);
	}

	private static void Finalizer(ref int __state)
	{
		Restore(ref __state);
	}

	private static void Restore(ref int day)
	{
		if (day >= 0 && StoreStation.Instance != null)
		{
			StoreStation.Instance.dayCounter = day;
		}
		day = -1;
	}
}

/// Rival Shops: the game's own buyout ending (its victory screen) is skipped. A Highest Score run carries on past a
/// bought-out shop; a buyout race is settled at that bedtime, where the run's own end screen comes (VersusEndScreen).
[HarmonyPatch(typeof(PlayerStore), "ExecuteGameOver")]
internal static class VersusBuyoutGoesOnPatch
{
	private static bool Prefix(string ending)
	{
		if (!Net.Versus || Versus.Rules == null || (ending != "buyout" && ending != "buyout_mortgage"))
		{
			return true;
		}
		Skipped++;
		if (Versus.Buyout && !Versus.Ended)
		{
			ProbablyTogether.UI.Notices.Show(ProbablyTogether.UI.Lang.Tr("The deed is yours. The lower levels will hear of it at bedtime."), "versus");
		}
		Log.Info("versus: the shop is owned outright; " + (Versus.Buyout ? "the race is settled at bedtime" : "the run goes on") + " (" + ending + " ending skipped)");
		return false;
	}

	internal static int Skipped;
}
