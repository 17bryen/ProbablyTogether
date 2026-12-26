using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace ProbablyTogether.Bots;

/// --br-timescale=N (lab only): the game's own clock runs N times faster. The mod's timing is real time and is unchanged.
[HarmonyPatch(typeof(EmporiumOption), "ApplyFpsCap")]
internal static class BotTimeScale
{
	private static float scale;

	private static bool Prepare()
	{
		if (scale == 0f)
		{
			scale = -1f;
			string text = Args.Get("--br-timescale");
			if (text != null && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) && result > 1f && result <= 20f)
			{
				scale = result;
			}
		}
		return scale > 0f;
	}

	/// The game clock's factor on a bot copy, else 1.
	internal static float Factor => (BotRunner.Enabled && Prepare()) ? scale : 1f;

	private static void Postfix()
	{
		if (BotRunner.Enabled && Time.timeScale != scale)
		{
			Time.timeScale = scale;
			Log.Info("lab time scale x" + scale.ToString(CultureInfo.InvariantCulture) + " (--br-timescale)");
		}
	}
}
