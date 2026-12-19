using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyTogether.Systems;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;
using UnityEngine.UI;

namespace ProbablyTogether.UI;

/// Rival Shops: a rival's display case, view only, as a tooltip while the cursor is on their colour square in the
/// player list. Drawn from the board (VsRow.show); the same kind of item shows once, with its count.
internal static class ShowcaseView
{
	private sealed class Cell
	{
		public GameObject Root;

		public Image Icon;

		public TextMeshProUGUI Count;
	}

	private sealed class Group
	{
		public VsShowItem Item;

		public int Count;
	}

	private const int Columns = 7;

	private const float CellSize = 36f;

	private const float CursorGap = 16f;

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
		Text = "";
		if ((Object)(object)window != (Object)null)
		{
			Object.Destroy((Object)(object)((Component)window).gameObject);
		}
		// Under the overlay's root, not the list: it floats by the cursor and takes no clicks.
		window = Kit.Plate((Transform)(object)Overlay.Root, "bellun_probably_together_case_tip", out var content, 0.96f, 8, 4f);
		title = Kit.Label((Transform)(object)content, "title", 14f, Kit.Text, 0f, (TextAlignmentOptions)4097);
		empty = Kit.Label((Transform)(object)content, "empty", 13f, Kit.Dim, 0f, (TextAlignmentOptions)4097);
		grid = Kit.Rect("grid", (Transform)(object)content);
		GridLayoutGroup obj = ((Component)grid).gameObject.AddComponent<GridLayoutGroup>();
		obj.cellSize = new Vector2(CellSize, CellSize);
		obj.spacing = new Vector2(3f, 3f);
		obj.constraint = (GridLayoutGroup.Constraint)1;
		obj.constraintCount = Columns;
		((Component)window).gameObject.SetActive(false);
	}

	internal static void Hide()
	{
		if (shown != 0)
		{
			Log.Info("ui: display case of player " + shown + " closed");
		}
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
		if ((Object)(object)window == (Object)null)
		{
			return;
		}
		int hover = Presence.CaseHover();
		VsRow vsRow = (hover != 0) ? Versus.Board.FirstOrDefault((VsRow r) => r.player == hover) : null;
		if (vsRow == null || vsRow.player == Net.LocalPlayer)
		{
			Hide();
			return;
		}
		if (shown != hover)
		{
			shown = hover;
			drawnKey = "";
			Log.Info("ui: display case of player " + shown + " opened");
		}
		if (!((Component)window).gameObject.activeSelf)
		{
			((Component)window).gameObject.SetActive(true);
			((Transform)window).SetAsLastSibling();
		}
		Place();
		List<Group> list = Grouped(vsRow.show);
		string text = vsRow.player + ":" + vsRow.name + ":" + string.Join(";", list.Select((Group g) => SpriteKey(g.Item) + "*" + g.Count));
		if (text == drawnKey)
		{
			return;
		}
		drawnKey = text;
		Kit.SetText(title, "<color=#" + Kit.Hex(Kit.PlayerColor(vsRow.player)) + ">" + Kit.Name(vsRow.name) + "</color>  <color=#" + Kit.Hex(Kit.Dim) + ">" + Lang.Tr("Display case (view only)") + "</color>");
		Kit.SetText(empty, Lang.Tr("Nothing on display."));
		((Component)empty).gameObject.SetActive(list.Count == 0);
		((Component)grid).gameObject.SetActive(list.Count > 0);
		int units = 0;
		for (int num = 0; num < list.Count; num++)
		{
			Cell cell = CellAt(num);
			Sprite sprite = SpriteOf(list[num].Item);
			cell.Icon.sprite = sprite;
			((Behaviour)cell.Icon).enabled = (Object)(object)sprite != (Object)null;
			Kit.SetText(cell.Count, (list[num].Count > 1) ? list[num].Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");
			units += list[num].Count;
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
		Text = Kit.Name(vsRow.name) + ": " + units + " item(s) on display, " + list.Count + " kind(s)";
	}

	/// One entry per kind of item (the same sprite), counting the units, in the case's order.
	private static List<Group> Grouped(List<VsShowItem> items)
	{
		List<Group> list = new List<Group>();
		Dictionary<string, Group> byKey = new Dictionary<string, Group>();
		foreach (VsShowItem item in items ?? new List<VsShowItem>())
		{
			if (item == null)
			{
				continue;
			}
			string key = SpriteKey(item);
			if (!byKey.TryGetValue(key, out var value))
			{
				value = new Group
				{
					Item = item
				};
				byKey[key] = value;
				list.Add(value);
			}
			value.Count += Math.Max(1, item.n);
		}
		return list;
	}

	private static string SpriteKey(VsShowItem item)
	{
		return (item.m ? "m:" : "") + item.a + "/" + item.s;
	}

	/// Beside the cursor, below and to the right, or flipped where the screen ends.
	private static void Place()
	{
		RectTransform root = Overlay.Root;
		if ((Object)(object)root == (Object)null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(root, Input.mousePosition, RosterView.CanvasCamera(root), out var local))
		{
			return;
		}
		Rect rect = root.rect;
		Vector2 size = window.rect.size;
		bool left = local.x + CursorGap + size.x > rect.xMax;
		bool up = local.y - CursorGap - size.y < rect.yMin;
		Vector2 pivot = new Vector2(left ? 1f : 0f, up ? 0f : 1f);
		if (window.anchorMin != root.pivot || window.anchorMax != root.pivot)
		{
			window.anchorMin = root.pivot;
			window.anchorMax = root.pivot;
		}
		if (window.pivot != pivot)
		{
			window.pivot = pivot;
		}
		Vector2 vector = local + new Vector2(left ? (0f - CursorGap) : CursorGap, up ? CursorGap : (0f - CursorGap));
		if ((window.anchoredPosition - vector).sqrMagnitude > 0.01f)
		{
			window.anchoredPosition = vector;
		}
	}

	private static Cell CellAt(int i)
	{
		while (cells.Count <= i)
		{
			Image val = Kit.Box((Transform)(object)grid, "cell_" + cells.Count, new Color(0f, 0f, 0f, 0.35f));
			Image val2 = Kit.Box(((Component)val).transform, "icon", Color.white);
			Kit.Stretch(((Graphic)val2).rectTransform, 3f);
			val2.preserveAspect = true;
			// The count in the top-right corner, over the icon.
			TextMeshProUGUI val3 = Kit.Label(((Component)val).transform, "count", 12f, Kit.Text, 0f, (TextAlignmentOptions)260);
			((TMP_Text)val3).fontStyle = (FontStyles)1;
			RectTransform rectTransform = ((TMP_Text)val3).rectTransform;
			rectTransform.anchorMin = Vector2.zero;
			rectTransform.anchorMax = Vector2.one;
			rectTransform.offsetMin = new Vector2(1f, 0f);
			rectTransform.offsetMax = new Vector2(-1f, 1f);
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
