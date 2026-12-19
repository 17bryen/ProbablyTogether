using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyTogether.Systems;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ProbablyTogether.UI;

/// Rival Shops: a rival's display case, view only, beside the player list. Drawn from the board (VsRow.show).
internal static class ShowcaseView
{
	private sealed class Cell
	{
		public GameObject Root;

		public Image Icon;

		public TextMeshProUGUI Count;
	}

	private const int Columns = 7;

	private const float CellSize = 36f;

	private static readonly Color IconTint = new Color(0.62f, 0.62f, 0.62f, 0.85f);

	private static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();

	private static readonly List<Cell> cells = new List<Cell>();

	private static RectTransform window;

	private static TextMeshProUGUI title;

	private static TextMeshProUGUI empty;

	private static RectTransform grid;

	private static int shown;

	private static string drawnKey = "";

	internal static int Shown => shown;

	internal static string Text { get; private set; } = "";

	internal static void OnOverlayBuilt()
	{
		cells.Clear();
		shown = 0;
		drawnKey = "";
		RectTransform rosterPlate = Presence.RosterPlate;
		window = Kit.Plate((Transform)(object)rosterPlate, "case_view", out var content, 0.94f, 8, 4f, raycast: true);
		((Component)window).gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
		Kit.Pin(window, new Vector2(0f, 1f), Vector2.zero);
		HorizontalLayoutGroup row = Kit.Row((Transform)(object)content, "title_row", 8f);
		((LayoutGroup)row).childAlignment = (TextAnchor)3;
		title = Kit.Label(((Component)row).transform, "title", 14f, Kit.Dim, 0f, (TextAlignmentOptions)4097);
		((Component)title).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
		Kit.TextButton(((Component)row).transform, "close", "x", 13f, Hide, out var _);
		empty = Kit.Label((Transform)(object)content, "empty", 13f, Kit.Dim, 0f, (TextAlignmentOptions)4097);
		grid = Kit.Rect("grid", (Transform)(object)content);
		GridLayoutGroup obj = ((Component)grid).gameObject.AddComponent<GridLayoutGroup>();
		obj.cellSize = new Vector2(CellSize, CellSize);
		obj.spacing = new Vector2(3f, 3f);
		obj.constraint = (GridLayoutGroup.Constraint)1;
		obj.constraintCount = Columns;
		((Component)window).gameObject.SetActive(false);
	}

	/// The small square beside a rival's name that opens their display case.
	internal static GameObject CaseButton(Transform parent, int player)
	{
		Image val = Kit.Box(parent, "case", new Color(Kit.Border.r, Kit.Border.g, Kit.Border.b, 0.45f), raycast: true);
		LayoutElement obj = ((Component)val).gameObject.AddComponent<LayoutElement>();
		obj.minWidth = 14f;
		obj.minHeight = 14f;
		obj.preferredWidth = 14f;
		obj.preferredHeight = 14f;
		Image val2 = Kit.Box(((Component)val).transform, "lid", new Color(Kit.PlateColor.r, Kit.PlateColor.g, Kit.PlateColor.b, 0.9f));
		Kit.Stretch(((Graphic)val2).rectTransform, 3f);
		Button val3 = ((Component)val).gameObject.AddComponent<Button>();
		((Selectable)val3).targetGraphic = (Graphic)(object)val;
		ColorBlock colors = ((Selectable)val3).colors;
		colors.normalColor = Color.white;
		colors.highlightedColor = new Color(1.3f, 1.3f, 1.3f, 1f);
		colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
		((Selectable)val3).colors = colors;
		((UnityEvent)val3.onClick).AddListener((UnityAction)delegate
		{
			try
			{
				Toggle(player);
			}
			catch (Exception ex)
			{
				Log.Error("ui: display case button: " + ex);
			}
		});
		((Object)((Component)val).gameObject).name = "bellun_probably_together_case_" + player;
		((Component)val).gameObject.SetActive(false);
		return ((Component)val).gameObject;
	}

	internal static void Toggle(int player)
	{
		shown = (shown == player) ? 0 : player;
		drawnKey = "";
		Log.Info("ui: display case of player " + player + (shown == 0 ? " closed" : " opened"));
		Tick();
	}

	internal static void Hide()
	{
		shown = 0;
		drawnKey = "";
		Text = "";
		if ((Object)(object)window != (Object)null && ((Component)window).gameObject.activeSelf)
		{
			((Component)window).gameObject.SetActive(false);
		}
	}

	internal static void Tick()
	{
		if (shown == 0 || (Object)(object)window == (Object)null)
		{
			if (shown == 0 && (Object)(object)window != (Object)null && ((Component)window).gameObject.activeSelf)
			{
				Hide();
			}
			return;
		}
		VsRow vsRow = Versus.Board.FirstOrDefault((VsRow r) => r.player == shown);
		if (vsRow == null || vsRow.player == Net.LocalPlayer || RosterView.Collapsed)
		{
			Hide();
			return;
		}
		if (!((Component)window).gameObject.activeSelf)
		{
			((Component)window).gameObject.SetActive(true);
		}
		Place();
		List<VsShowItem> list = vsRow.show ?? new List<VsShowItem>();
		string text = vsRow.player + ":" + vsRow.name + ":" + string.Join(";", list.Select((VsShowItem i) => (i.m ? "m:" : "") + i.a + "/" + i.s + "*" + i.n));
		if (text == drawnKey)
		{
			return;
		}
		drawnKey = text;
		Kit.SetText(title, "<color=#" + Kit.Hex(Kit.PlayerColor(vsRow.player)) + ">" + Kit.Name(vsRow.name) + "</color>  " + Lang.Tr("Display case (view only)"));
		Kit.SetText(empty, Lang.Tr("Nothing on display."));
		((Component)empty).gameObject.SetActive(list.Count == 0);
		((Component)grid).gameObject.SetActive(list.Count > 0);
		for (int num = 0; num < list.Count; num++)
		{
			Cell cell = CellAt(num);
			Sprite sprite = SpriteOf(list[num]);
			cell.Icon.sprite = sprite;
			((Behaviour)cell.Icon).enabled = (Object)(object)sprite != (Object)null;
			Kit.SetText(cell.Count, (list[num].n > 1) ? ("x" + list[num].n) : "");
			if (!cell.Root.activeSelf)
			{
				cell.Root.SetActive(true);
			}
		}
		for (int num2 = list.Count; num2 < cells.Count; num2++)
		{
			if (cells[num2].Root.activeSelf)
			{
				cells[num2].Root.SetActive(false);
			}
		}
		Text = Kit.Name(vsRow.name) + ": " + list.Count + " item(s) on display";
	}

	/// To the left of the list, or to its right when the list sits near the left edge.
	private static void Place()
	{
		RectTransform rosterPlate = Presence.RosterPlate;
		RectTransform rectTransform = ((Object)(object)Overlay.Corner != (Object)null) ? (((Transform)Overlay.Corner).parent as RectTransform) : null;
		if ((Object)(object)rosterPlate == (Object)null || (Object)(object)rectTransform == (Object)null)
		{
			return;
		}
		float num = rectTransform.rect.width + Overlay.Corner.anchoredPosition.x - rosterPlate.rect.width;
		bool flag = num >= window.rect.width + 8f;
		Vector2 vector = (flag ? new Vector2(0f, 1f) : new Vector2(1f, 1f));
		if (window.anchorMin != vector)
		{
			window.anchorMin = vector;
			window.anchorMax = vector;
			window.pivot = (flag ? new Vector2(1f, 1f) : new Vector2(0f, 1f));
		}
		Vector2 vector2 = new Vector2(flag ? (-6f) : 6f, 0f);
		if (window.anchoredPosition != vector2)
		{
			window.anchoredPosition = vector2;
		}
	}

	private static Cell CellAt(int i)
	{
		while (cells.Count <= i)
		{
			Image val = Kit.Box((Transform)(object)grid, "cell_" + cells.Count, new Color(0f, 0f, 0f, 0.35f));
			Image val2 = Kit.Box(((Component)val).transform, "icon", IconTint);
			Kit.Stretch(((Graphic)val2).rectTransform, 3f);
			val2.preserveAspect = true;
			TextMeshProUGUI val3 = Kit.Label(((Component)val).transform, "count", 11f, Kit.Dim, 0f, (TextAlignmentOptions)1028);
			RectTransform rectTransform = ((TMP_Text)val3).rectTransform;
			rectTransform.anchorMin = Vector2.zero;
			rectTransform.anchorMax = Vector2.one;
			rectTransform.offsetMin = new Vector2(1f, 0f);
			rectTransform.offsetMax = new Vector2(-2f, 0f);
			cells.Add(new Cell
			{
				Root = ((Component)val).gameObject,
				Icon = val2,
				Count = val3
			});
		}
		return cells[i];
	}

	private static Sprite SpriteOf(VsShowItem item)
	{
		if (item == null || string.IsNullOrEmpty(item.a) || string.IsNullOrEmpty(item.s))
		{
			return null;
		}
		string key = (item.m ? "m:" : "") + item.a + "/" + item.s;
		if (sprites.TryGetValue(key, out var value) && (Object)(object)value != (Object)null)
		{
			return value;
		}
		value = null;
		try
		{
			if (item.m)
			{
				foreach (LoadedMod mod in ModLoader.Mods)
				{
					if (mod?.Manifest != null && mod.Manifest.ID == item.a && mod.Sprites != null && mod.Sprites.TryGetValue(item.s, out var value2))
					{
						value = value2;
						break;
					}
				}
			}
			else
			{
				value = RenderHandler.TryLoadFromAtlas(item.a, item.s);
			}
		}
		catch (Exception ex)
		{
			if (Log.Allow("ui|case sprite", 30000L, out var skipped))
			{
				Log.Warn("ui: display case sprite " + key + " not loaded" + Log.More(skipped) + ": " + ex.Message);
			}
		}
		if ((Object)(object)value == (Object)null)
		{
			value = RenderHandler.unknownSprite;
		}
		sprites[key] = value;
		return value;
	}
}
