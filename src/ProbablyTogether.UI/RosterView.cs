using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ProbablyTogether.UI;

internal static class RosterView
{
	private const string OpacityKey = "bellun_probably_together.panelOpacity";

	private const string CollapsedKey = "bellun_probably_together.rosterCollapsed";

	private static readonly List<RectTransform> plates = new List<RectTransform>();

	private static float opacity = 0.88f;

	private static bool collapsed;

	private static bool loaded;

	private static bool optionsAdded;

	internal static float Opacity
	{
		get
		{
			Load();
			return opacity;
		}
		set
		{
			opacity = Mathf.Clamp01(value);
			Save(OpacityKey, opacity);
			plates.RemoveAll((RectTransform p) => (Object)(object)p == (Object)null);
			plates.ForEach(Apply);
		}
	}

	internal static bool Collapsed
	{
		get
		{
			Load();
			return collapsed;
		}
		set
		{
			collapsed = value;
			Save(CollapsedKey, value);
			Presence.RosterChanged();
		}
	}

	internal static void Track(RectTransform plate)
	{
		plates.Add(plate);
		Apply(plate);
	}

	private static void Apply(RectTransform plate)
	{
		float a = Opacity;
		((Graphic)((Component)plate).GetComponent<Image>()).color = new Color(Kit.Border.r, Kit.Border.g, Kit.Border.b, (a > 0f) ? Mathf.Min(1f, a + 0.04f) : 0f);
		((Graphic)((Component)((Transform)plate).Find("plate")).GetComponent<Image>()).color = new Color(Kit.PlateColor.r, Kit.PlateColor.g, Kit.PlateColor.b, a);
	}

	internal static void Tick()
	{
		if (optionsAdded || !Ui.AtMenu)
		{
			return;
		}
		optionsAdded = true;
		try
		{
			ModHelper.AddGameOptionSection("bellun_probably_together", "panels", (Func<string>)(() => Lang.Tr("Co-op player list")));
			ModHelper.AddGameOptionSlider("bellun_probably_together", "panels", "panel_opacity", (Func<string>)(() => Lang.Tr("Panel background")), (Func<float>)(() => Opacity), (Action<float>)delegate(float v)
			{
				Opacity = v;
			}, 0f, 1f, false, (Func<string>)(() => Lang.Tr("How solid the player list and ready bar boxes are. At 0 only the text shows.")), (Func<float, string>)((float v) => Mathf.RoundToInt(v * 100f) + "%"));
		}
		catch (Exception ex)
		{
			Log.Warn("ui: panel option rows not added: " + ex.Message);
		}
	}

	private static void Load()
	{
		if (loaded)
		{
			return;
		}
		loaded = true;
		try
		{
			opacity = ES3.KeyExists(OpacityKey) ? ES3.Load<float>(OpacityKey) : opacity;
			collapsed = ES3.KeyExists(CollapsedKey) && ES3.Load<bool>(CollapsedKey);
		}
		catch (Exception ex)
		{
			Log.Warn("ui: panel settings not loaded: " + ex.Message);
		}
	}

	private static void Save<T>(string key, T value)
	{
		try
		{
			ES3.Save<T>(key, value);
		}
		catch (Exception ex)
		{
			Log.Warn("ui: panel setting not saved: " + ex.Message);
		}
	}
}
