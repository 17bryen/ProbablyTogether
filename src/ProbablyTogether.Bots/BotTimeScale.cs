using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace ProbablyTogether.Bots;

/// --br-timescale=N (lab only): the game's own clock runs N times faster. The mod's timing is real time and is unchanged.
/// A script can hold the clock at normal speed while a condition is true (a customer at the counter, an inspection).
[HarmonyPatch(typeof(EmporiumOption), "ApplyFpsCap")]
internal static class BotTimeScale
{
	private static float scale;

	private static readonly List<KeyValuePair<string, Func<bool>>> holds = new List<KeyValuePair<string, Func<bool>>>();

	private static string heldBy;

	internal static float Scale => (Prepare() ? scale : 1f);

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

	private static void Postfix()
	{
		if (BotRunner.Enabled && heldBy == null && Time.timeScale != scale)
		{
			Time.timeScale = scale;
			Log.Info("lab time scale x" + scale.ToString(CultureInfo.InvariantCulture) + " (--br-timescale)");
		}
	}

	internal static void HoldWhile(string reason, Func<bool> condition)
	{
		holds.Add(new KeyValuePair<string, Func<bool>>(reason, condition));
	}

	internal static void ClearHolds()
	{
		holds.Clear();
		Update();
	}

	/// Each frame: normal speed while a hold's condition is true, the lab speed otherwise. A paused game (0) is left alone.
	internal static void Update()
	{
		if (!Prepare() || !BotRunner.Enabled)
		{
			return;
		}
		string text = null;
		foreach (KeyValuePair<string, Func<bool>> hold in holds)
		{
			bool flag;
			try
			{
				flag = hold.Value();
			}
			catch (Exception)
			{
				flag = false;
			}
			if (flag)
			{
				text = hold.Key;
				break;
			}
		}
		if (text == heldBy)
		{
			return;
		}
		float num = ((text != null) ? 1f : scale);
		if (Time.timeScale == scale || Time.timeScale == 1f)
		{
			Time.timeScale = num;
		}
		Log.Info((text != null) ? ("lab time scale x1 while " + text) : ("lab time scale back to x" + scale.ToString(CultureInfo.InvariantCulture) + " (" + heldBy + " over)"));
		heldBy = text;
	}
}
