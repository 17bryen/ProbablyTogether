using HarmonyLib;

namespace ProbablyTogether.Systems;

/// Versus: the end-of-day button asks the host for bedtime; the night runs when the host calls it (Versus.NightTick).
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

/// Versus: every save the game writes goes to the host's copy.
[HarmonyPatch(typeof(PlayerStore), "WriteSlotFile")]
internal static class VersusSavedPatch
{
	private static void Postfix(PlayerStore __instance)
	{
		if (Net.Versus && !Snapshot.Capturing && __instance != null)
		{
			Versus.OnSlotWritten(__instance.saveSlotId);
		}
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
		instance.skipIntro = true;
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

