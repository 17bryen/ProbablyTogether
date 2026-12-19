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

	private const string XKey = "bellun_probably_together.rosterX";

	private const string YKey = "bellun_probably_together.rosterY";

	internal static readonly Vector2 DefaultOffset = new Vector2(-16f, -16f);

	private static Vector2 offset = DefaultOffset;

	private static bool dragging;

	private static Vector2 grabLocal;

	private static Vector2 grabOffset;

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

	/// Where the player list sits: its top-right corner from the screen's top-right corner.
	internal static Vector2 Offset
	{
		get
		{
			Load();
			return offset;
		}
		set
		{
			offset = value;
			Save(XKey, value.x);
			Save(YKey, value.y);
		}
	}

	internal static bool Dragging => dragging;

	/// Drags the list by its header (not by the header's buttons) and keeps it inside the screen.
	/// corner is the list's anchor under the stretched overlay root; plate is the list itself.
	internal static void DragTick(RectTransform corner, RectTransform plate, RectTransform handle, RectTransform skip)
	{
		if ((Object)(object)corner == (Object)null || (Object)(object)plate == (Object)null || (Object)(object)handle == (Object)null || !((Component)plate).gameObject.activeInHierarchy)
		{
			dragging = false;
			return;
		}
		RectTransform area = ((Transform)corner).parent as RectTransform;
		if ((Object)(object)area == (Object)null)
		{
			return;
		}
		Camera cam = CanvasCamera(area);
		Vector2 mouse = Input.mousePosition;
		if (!dragging && Input.GetMouseButtonDown(0) && RectTransformUtility.RectangleContainsScreenPoint(handle, mouse, cam) && ((Object)(object)skip == (Object)null || !RectTransformUtility.RectangleContainsScreenPoint(skip, mouse, cam)) && RectTransformUtility.ScreenPointToLocalPointInRectangle(area, mouse, cam, out grabLocal))
		{
			dragging = true;
			grabOffset = Clamp(Offset, area, plate);
		}
		Vector2 want = Offset;
		if (dragging)
		{
			if (!Input.GetMouseButton(0))
			{
				dragging = false;
				Offset = Clamp(corner.anchoredPosition, area, plate);
				Log.Info("ui: player list moved to " + Offset.x.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + ", " + Offset.y.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " from the top-right corner");
				want = Offset;
			}
			else if (RectTransformUtility.ScreenPointToLocalPointInRectangle(area, mouse, cam, out var local))
			{
				want = grabOffset + (local - grabLocal);
			}
			else
			{
				want = corner.anchoredPosition;
			}
		}
		Vector2 vector = Clamp(want, area, plate);
		if ((corner.anchoredPosition - vector).sqrMagnitude > 0.01f)
		{
			corner.anchoredPosition = vector;
		}
	}

	private static Vector2 Clamp(Vector2 at, RectTransform area, RectTransform plate)
	{
		Rect rect = area.rect;
		Vector2 size = plate.rect.size;
		float min = Mathf.Min(0f, size.x - rect.width);
		float min2 = Mathf.Min(0f, size.y - rect.height);
		return new Vector2(Mathf.Clamp(at.x, min, 0f), Mathf.Clamp(at.y, min2, 0f));
	}

	internal static Camera CanvasCamera(RectTransform rt)
	{
		Canvas componentInParent = ((Component)rt).GetComponentInParent<Canvas>();
		if ((Object)(object)componentInParent == (Object)null || (int)componentInParent.renderMode == 0)
		{
			return null;
		}
		return componentInParent.worldCamera;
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
			if (ES3.KeyExists(XKey) && ES3.KeyExists(YKey))
			{
				offset = new Vector2(ES3.Load<float>(XKey), ES3.Load<float>(YKey));
			}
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
