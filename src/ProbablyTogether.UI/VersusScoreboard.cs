using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ProbablyTogether.Systems;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ProbablyTogether.UI;

/// Versus: a Scoreboard tab on the game's calendar screen (AdvCalendarUIManager), the one the night report opens on,
/// next to its Calendar, Nightly report and Status tabs. One row per shop, ranked as Versus.Board is.
///
/// Where each piece sits (every number is one of the constants below):
///
///   [Calendar] [Nightly report] [Status] [Scoreboard]      TabButton(): a copy of the game's Status button, one
///                                                          tab step to its right (TabNudge moves it)
///   +-- Section(): the Status section's own rect ----------------------------------------------------+
///   |  SectionPad                                                                                    |
///   |  Run name                                                                  BuildHeader():TitleSize |
///   |  Day 2 of 14 - victory mode (buyout price)                                 BuildHeader():SubSize   |
///   |  HeaderGap                                                                                     |
///   |  #  Player  Cash  Trade  Perks ....  Yesterday  Today  Score  Mark         HeadRow(): HeadSize |
///   |  ------------------------------------------------------------------------- Separator()         |
///   |  1  Name    $..   ...    perks wrap  +$..       +$..   $..    owns         Row() + Cell()      |
///   |  ------------------------------------------------------------------------- Separator()         |
///   +------------------------------------------------------------------------------------------------+
///
/// Columns are Col; their widths are Col* below, and Perks takes the width left over (at least ColPerksMin). When
/// the columns are wider than the section, the whole table is scaled down to fit.
internal static class VersusScoreboard
{
	// ---- Layout

	private const float SectionPad = 16f;

	/// The section's width when the game's Status section gives none.
	private const float FallbackWidth = 900f;

	private const float HeaderGap = 8f;

	private const float RowSpacing = 0f;

	private const float CellSpacing = 8f;

	private const int RowPadV = 4;

	private const float SeparatorHeight = 1f;

	/// Tab step when the game's tab buttons give none to copy (they sit in a layout group otherwise).
	private const float TabGap = 6f;

	private static readonly Vector2 TabNudge = Vector2.zero;

	private const float ColRank = 28f;

	private const float ColName = 130f;

	private const float ColCash = 84f;

	private const float ColTrade = 120f;

	private const float ColPerksMin = 140f;

	private const float ColYesterday = 84f;

	private const float ColToday = 84f;

	private const float ColScore = 84f;

	private const float ColMark = 96f;

	// ---- Fonts (the face is the game's Noto Sans through Kit, with its CJK fallbacks)

	private const float TitleSize = 26f;

	private const FontStyles TitleStyle = FontStyles.Bold;

	private const float SubSize = 17f;

	private const float HeadSize = 14f;

	private const FontStyles HeadStyle = FontStyles.Bold;

	private const float CellSize = 16f;

	private const float PerksSize = 14f;

	private const FontStyles OwnRowStyle = FontStyles.Bold;

	private const float TabLabelSize = 0f;

	// ---- Colours (the ink is the Status section's own text colour; the rest are the game's tablet colours)

	private static readonly Color FallbackInk = TabletStyle.INK;

	private const float DimAlpha = 0.6f;

	private static readonly Color Profit = TabletStyle.GREEN;

	private static readonly Color Loss = TabletStyle.RED;

	private static readonly Color OwnedMark = TabletStyle.GREEN;

	private static readonly Color OutMark = TabletStyle.RED;

	private static readonly Color OwnRowBg = TabletStyle.ROW_SELECTED_BG;

	private static readonly Color OtherRowBg = new Color(0f, 0f, 0f, 0f);

	private static readonly Color SeparatorColor = TabletStyle.ROW_SEPARATOR;

	private const bool NameInPlayerColour = true;

	// ---- Timing

	private const float RefreshSeconds = 0.5f;

	internal const string TabName = "bellun_probably_together_scoreboard_tab";

	internal const string SectionName = "bellun_probably_together_scoreboard";

	private enum Col
	{
		Rank,
		Name,
		Cash,
		Trade,
		Perks,
		Yesterday,
		Today,
		Score,
		Mark
	}

	private sealed class RowView
	{
		public RectTransform Root;

		public Image Bg;

		public RectTransform Separator;

		public readonly Dictionary<Col, TextMeshProUGUI> Cells = new Dictionary<Col, TextMeshProUGUI>();
	}

	private static readonly Col[] Cols = (Col[])Enum.GetValues(typeof(Col));

	private static AdvCalendarUIManager screen;

	private static Button tab;

	private static RectTransform section;

	private static RectTransform content;

	private static TextMeshProUGUI title;

	private static TextMeshProUGUI sub;

	private static readonly List<RowView> rowViews = new List<RowView>();

	private static readonly List<string> rows = new List<string>();

	private static float perksWidth = ColPerksMin;

	private static Color ink = FallbackInk;

	private static float readAt = -10f;

	internal static int Opened;

	/// The header as last shown, plain text.
	internal static string Header { get; private set; } = "";

	/// Each row as last shown, plain text, ranked: "rank | name | cash | trade | perks | yesterday | today | score | mark".
	internal static IReadOnlyList<string> Rows => rows;

	internal static bool HasTab => (Object)(object)screen != (Object)null && (Object)(object)tab != (Object)null && (Object)(object)section != (Object)null;

	/// The game's calendar screen is up (the night report opens it).
	internal static bool ReportUp
	{
		get
		{
			AdvCalendarUIManager instance = AdvCalendarUIManager.Instance;
			return (Object)(object)instance != (Object)null && (Object)(object)instance.UIPanel != (Object)null && instance.UIPanel.activeSelf;
		}
	}

	internal static bool IsShown => HasTab && ReportUp && ((Component)section).gameObject.activeSelf;

	/// Opens the game's screen if it is down and switches it to the scoreboard, through the tab's own button.
	internal static bool Open()
	{
		if (!Net.Versus)
		{
			return false;
		}
		AdvCalendarUIManager instance = AdvCalendarUIManager.Instance;
		if ((Object)(object)instance == (Object)null)
		{
			return false;
		}
		if (!ReportUp)
		{
			instance.OpenUI();
		}
		if ((!HasTab || screen != instance) && !Build(instance))
		{
			return false;
		}
		tab.onClick.Invoke();
		return IsShown;
	}

	/// Back to the game's nightly report tab.
	internal static void Close()
	{
		if (IsShown)
		{
			screen.OnNightlyReportButtonClicked();
		}
	}

	internal static void OnScreenOpened(AdvCalendarUIManager m)
	{
		if (!HasTab || screen != m)
		{
			Build(m);
		}
	}

	/// The game's own reset of its tabs: ours goes off with them.
	internal static void OnSectionsReset(AdvCalendarUIManager m)
	{
		if (!HasTab || screen != m)
		{
			return;
		}
		((Component)section).gameObject.SetActive(false);
		if ((Object)(object)tab.image != (Object)null)
		{
			((Graphic)tab.image).color = m.normalColor;
		}
	}

	private static void OnTabClicked()
	{
		try
		{
			if (!HasTab)
			{
				return;
			}
			screen.OnAnySectionButtonClicked();
			if ((Object)(object)tab.image != (Object)null)
			{
				((Graphic)tab.image).color = screen.selectedColor;
			}
			((Component)section).gameObject.SetActive(true);
			Refresh();
			readAt = Time.realtimeSinceStartup;
			Opened++;
			Log.Info("versus: the scoreboard is open (" + rows.Count + " shop(s))");
		}
		catch (Exception e)
		{
			UiErrors.Report("versus scoreboard", e);
		}
	}

	[SystemTick]
	private static void Tick()
	{
		if (!Net.Versus || !IsShown || Time.realtimeSinceStartup - readAt < RefreshSeconds)
		{
			return;
		}
		readAt = Time.realtimeSinceStartup;
		try
		{
			Refresh();
		}
		catch (Exception e)
		{
			UiErrors.Report("versus scoreboard", e);
		}
	}

	// ---- Building

	private static bool Build(AdvCalendarUIManager m)
	{
		if ((Object)(object)m == (Object)null || (Object)(object)m.statusButton == (Object)null || (Object)(object)m.statusSection == (Object)null)
		{
			Log.Warn("versus: the report screen has no Status tab to put the scoreboard beside");
			return false;
		}
		Transform val = m.statusButton.transform.parent.Find(TabName);
		if ((Object)(object)val != (Object)null)
		{
			Object.Destroy((Object)(object)((Component)val).gameObject);
		}
		Transform val2 = m.statusSection.transform.parent.Find(SectionName);
		if ((Object)(object)val2 != (Object)null)
		{
			Object.Destroy((Object)(object)((Component)val2).gameObject);
		}
		rowViews.Clear();
		rows.Clear();
		screen = m;
		ink = ((Object)(object)m.currentCreditTMP != (Object)null) ? ((Graphic)m.currentCreditTMP).color : FallbackInk;
		tab = TabButton(m);
		section = Section(m);
		if ((Object)(object)tab == (Object)null || (Object)(object)section == (Object)null)
		{
			screen = null;
			return false;
		}
		Log.Info("versus: the scoreboard tab is on the report screen");
		return true;
	}

	/// A copy of the game's Status button, after it.
	private static Button TabButton(AdvCalendarUIManager m)
	{
		Button status = m.statusButton;
		Transform parent = status.transform.parent;
		GameObject go = Object.Instantiate<GameObject>(((Component)status).gameObject, parent);
		((Object)go).name = TabName;
		go.SetActive(true);
		Button button = go.GetComponent<Button>();
		if ((Object)(object)button == (Object)null)
		{
			button = go.GetComponentInChildren<Button>(true);
		}
		if ((Object)(object)button == (Object)null)
		{
			Object.Destroy((Object)(object)go);
			return null;
		}
		// A fresh event drops the copied click on the Status tab.
		button.onClick = new Button.ButtonClickedEvent();
		button.onClick.AddListener(OnTabClicked);
		foreach (MonoBehaviour mb in go.GetComponentsInChildren<MonoBehaviour>(true))
		{
			if ((Object)(object)mb != (Object)null && ((object)mb).GetType().Name == "LocalizeStringEvent")
			{
				((Behaviour)mb).enabled = false;
			}
		}
		TextMeshProUGUI label = go.GetComponentInChildren<TextMeshProUGUI>(true);
		if ((Object)(object)label != (Object)null)
		{
			((TMP_Text)label).text = Lang.Tr("Scoreboard");
			if (TabLabelSize > 0f)
			{
				((TMP_Text)label).fontSize = TabLabelSize;
			}
		}
		go.transform.SetSiblingIndex(status.transform.GetSiblingIndex() + 1);
		if ((Object)(object)((Component)parent).GetComponent<LayoutGroup>() == (Object)null)
		{
			RectTransform mine = (RectTransform)go.transform;
			RectTransform st = (RectTransform)status.transform;
			RectTransform nr = ((Object)(object)m.nightlyReportButton != (Object)null) ? (m.nightlyReportButton.transform as RectTransform) : null;
			Vector2 step = ((Object)(object)nr != (Object)null) ? (st.anchoredPosition - nr.anchoredPosition) : Vector2.zero;
			if (step.sqrMagnitude < 1f)
			{
				step = new Vector2(st.rect.width + TabGap, 0f);
			}
			mine.anchoredPosition = st.anchoredPosition + step + TabNudge;
		}
		if ((Object)(object)button.image != (Object)null)
		{
			((Graphic)button.image).color = m.normalColor;
		}
		return button;
	}

	/// A section on the Status section's own rect, hidden until the tab is clicked.
	/// The section covers the whole tablet; the table sits on its paper, below the tab buttons.
	private const float PaperLeft = 140f;

	private const float PaperRight = 100f;

	private const float PaperTop = 190f;

	private static RectTransform Section(AdvCalendarUIManager m)
	{
		RectTransform src = (RectTransform)m.statusSection.transform;
		RectTransform s = Kit.Rect(SectionName, ((Transform)src).parent);
		s.anchorMin = src.anchorMin;
		s.anchorMax = src.anchorMax;
		s.pivot = src.pivot;
		s.anchoredPosition = src.anchoredPosition;
		s.sizeDelta = src.sizeDelta;
		((Transform)s).localScale = ((Transform)src).localScale;
		((Transform)s).SetSiblingIndex(((Transform)src).GetSiblingIndex() + 1);
		float avail = s.rect.width;
		if (avail < 1f)
		{
			avail = FallbackWidth;
		}
		avail -= PaperLeft + PaperRight;
		float fixedWidth = Cols.Where((Col c) => c != Col.Perks).Sum((Col c) => Width(c)) + CellSpacing * (Cols.Length - 1);
		perksWidth = Mathf.Max(ColPerksMin, avail - 2f * SectionPad - fixedWidth);
		float needed = fixedWidth + perksWidth + 2f * SectionPad;
		content = Kit.Rect("content", (Transform)(object)s);
		content.anchorMin = new Vector2(0f, 1f);
		content.anchorMax = new Vector2(0f, 1f);
		content.pivot = new Vector2(0f, 1f);
		content.anchoredPosition = new Vector2(PaperLeft, 0f - PaperTop);
		content.sizeDelta = new Vector2(needed, 0f);
		float scale = Mathf.Min(1f, avail / needed);
		((Transform)content).localScale = new Vector3(scale, scale, 1f);
		VerticalLayoutGroup v = ((Component)content).gameObject.AddComponent<VerticalLayoutGroup>();
		((LayoutGroup)v).padding = new RectOffset((int)SectionPad, (int)SectionPad, (int)SectionPad, (int)SectionPad);
		((HorizontalOrVerticalLayoutGroup)v).spacing = RowSpacing;
		((HorizontalOrVerticalLayoutGroup)v).childControlWidth = true;
		((HorizontalOrVerticalLayoutGroup)v).childControlHeight = true;
		((HorizontalOrVerticalLayoutGroup)v).childForceExpandWidth = true;
		((HorizontalOrVerticalLayoutGroup)v).childForceExpandHeight = false;
		ContentSizeFitter f = ((Component)content).gameObject.AddComponent<ContentSizeFitter>();
		f.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
		BuildHeader((Transform)(object)content);
		HeadRow((Transform)(object)content);
		((Component)s).gameObject.SetActive(false);
		return s;
	}

	private static void BuildHeader(Transform parent)
	{
		title = Kit.Label(parent, "title", TitleSize, ink, 0f, TextAlignmentOptions.TopLeft);
		((TMP_Text)title).fontStyle = TitleStyle;
		sub = Kit.Label(parent, "sub", SubSize, Dim(ink), 0f, TextAlignmentOptions.TopLeft);
		Gap(parent, HeaderGap);
	}

	private static void HeadRow(Transform parent)
	{
		HorizontalLayoutGroup row = Kit.Row(parent, "head", CellSpacing);
		((LayoutGroup)row).padding = new RectOffset(0, 0, RowPadV, RowPadV);
		foreach (Col c in Cols)
		{
			TextMeshProUGUI t = Cell(((Component)row).transform, c, HeadSize, Dim(ink));
			((TMP_Text)t).fontStyle = HeadStyle;
			Kit.SetText(t, Heading(c));
		}
		Separator(parent);
	}

	private static RowView Row(int index)
	{
		RowView rowView = new RowView();
		HorizontalLayoutGroup row = Kit.Row((Transform)(object)content, "row" + index, CellSpacing);
		((LayoutGroup)row).padding = new RectOffset(0, 0, RowPadV, RowPadV);
		rowView.Root = (RectTransform)((Component)row).transform;
		rowView.Bg = ((Component)row).gameObject.AddComponent<Image>();
		((Graphic)rowView.Bg).color = OtherRowBg;
		((Graphic)rowView.Bg).raycastTarget = false;
		foreach (Col c in Cols)
		{
			rowView.Cells[c] = Cell((Transform)(object)rowView.Root, c, (c == Col.Perks) ? PerksSize : CellSize, ink);
		}
		rowView.Separator = Separator((Transform)(object)content);
		return rowView;
	}

	private static TextMeshProUGUI Cell(Transform parent, Col c, float size, Color color)
	{
		float width = Width(c);
		TextMeshProUGUI t = Kit.Label(parent, c.ToString(), size, color, width, Align(c));
		LayoutElement le = ((Component)t).GetComponent<LayoutElement>();
		if ((Object)(object)le != (Object)null)
		{
			le.minWidth = width;
		}
		((TMP_Text)t).enableWordWrapping = c == Col.Perks || c == Col.Name || c == Col.Trade || c == Col.Mark;
		return t;
	}

	private static RectTransform Separator(Transform parent)
	{
		Image line = Kit.Box(parent, "separator", SeparatorColor);
		LayoutElement le = ((Component)line).gameObject.AddComponent<LayoutElement>();
		le.minHeight = SeparatorHeight;
		le.preferredHeight = SeparatorHeight;
		return ((Graphic)line).rectTransform;
	}

	private static void Gap(Transform parent, float height)
	{
		RectTransform r = Kit.Rect("gap", parent);
		LayoutElement le = ((Component)r).gameObject.AddComponent<LayoutElement>();
		le.minHeight = height;
		le.preferredHeight = height;
	}

	private static float Width(Col c)
	{
		switch (c)
		{
		case Col.Rank:
			return ColRank;
		case Col.Name:
			return ColName;
		case Col.Cash:
			return ColCash;
		case Col.Trade:
			return ColTrade;
		case Col.Perks:
			return perksWidth;
		case Col.Yesterday:
			return ColYesterday;
		case Col.Today:
			return ColToday;
		case Col.Score:
			return ColScore;
		default:
			return ColMark;
		}
	}

	private static TextAlignmentOptions Align(Col c)
	{
		switch (c)
		{
		case Col.Cash:
		case Col.Yesterday:
		case Col.Today:
		case Col.Score:
			return TextAlignmentOptions.TopRight;
		default:
			return TextAlignmentOptions.TopLeft;
		}
	}

	private static string Heading(Col c)
	{
		switch (c)
		{
		case Col.Rank:
			return "#";
		case Col.Name:
			return Lang.Tr("Player");
		case Col.Cash:
			return Lang.Tr("Cash");
		case Col.Trade:
			return Lang.Tr("Trade");
		case Col.Perks:
			return Lang.Tr("Perks");
		case Col.Yesterday:
			return Lang.Tr("Yesterday");
		case Col.Today:
			return Lang.Tr("Today");
		case Col.Score:
			return Lang.Tr("Score");
		default:
			return "";
		}
	}

	private static Color Dim(Color c)
	{
		return new Color(c.r, c.g, c.b, c.a * DimAlpha);
	}

	// ---- Filling

	private static void Refresh()
	{
		VsRules rules = Versus.Rules;
		if (!HasTab || rules == null)
		{
			return;
		}
		IReadOnlyList<VsRow> board = Versus.Board;
		Kit.SetText(title, HeaderTitle(rules));
		Kit.SetText(sub, HeaderLine(rules));
		while (rowViews.Count < board.Count)
		{
			rowViews.Add(Row(rowViews.Count));
		}
		while (rowViews.Count > board.Count)
		{
			RowView rowView = rowViews[rowViews.Count - 1];
			Object.Destroy((Object)(object)((Component)rowView.Root).gameObject);
			Object.Destroy((Object)(object)((Component)rowView.Separator).gameObject);
			rowViews.RemoveAt(rowViews.Count - 1);
		}
		rows.Clear();
		for (int i = 0; i < board.Count; i++)
		{
			rows.Add(FillRow(rowViews[i], i + 1, board[i]));
		}
		Header = Kit.Plain(((TMP_Text)title).text + " | " + ((TMP_Text)sub).text);
	}

	private static string HeaderTitle(VsRules rules)
	{
		return Kit.Name(rules.name);
	}

	private static string HeaderLine(VsRules rules)
	{
		string text = Versus.Ended ? Lang.Tr("Final standings") : Lang.Trf("Day {0} of {1}", rules.lobbyDay.ToString(CultureInfo.InvariantCulture), rules.days.ToString(CultureInfo.InvariantCulture));
		string text2 = Versus.Buyout ? Lang.Trf("Buyout race: the first shop bought out wins (today {0})", Money(Versus.BuyPrice())) : Lang.Trf("Best score after day {0} wins", rules.days.ToString(CultureInfo.InvariantCulture));
		return text + "  -  " + text2;
	}

	/// Sets the row's cells and returns its plain text.
	private static string FillRow(RowView v, int rank, VsRow r)
	{
		bool own = r.player == Net.LocalPlayer;
		((Graphic)v.Bg).color = own ? OwnRowBg : OtherRowBg;
		string name = Kit.Name(r.name);
		Dictionary<Col, string> texts = new Dictionary<Col, string>
		{
			[Col.Rank] = rank.ToString(CultureInfo.InvariantCulture),
			[Col.Name] = NameInPlayerColour ? ("<color=#" + Kit.Hex(Kit.PlayerColor(r.player)) + ">" + name + "</color>") : name,
			[Col.Cash] = Money(r.cash),
			[Col.Trade] = TradeName(r.spec),
			[Col.Perks] = PerkText(r),
			[Col.Yesterday] = Signed(r.pnlYesterday),
			[Col.Today] = Signed(r.pnlToday),
			[Col.Score] = Money(r.Worth),
			[Col.Mark] = MarkText(r)
		};
		List<string> list = new List<string>();
		foreach (Col c in Cols)
		{
			TextMeshProUGUI t = v.Cells[c];
			Kit.SetText(t, texts[c]);
			((Graphic)t).color = CellColor(c, r);
			((TMP_Text)t).fontStyle = own ? OwnRowStyle : FontStyles.Normal;
			list.Add(Kit.Plain(texts[c]));
		}
		return string.Join(" | ", list);
	}

	private static Color CellColor(Col c, VsRow r)
	{
		switch (c)
		{
		case Col.Yesterday:
			return PnlColor(r.pnlYesterday);
		case Col.Today:
			return PnlColor(r.pnlToday);
		case Col.Mark:
			return r.owned ? OwnedMark : ((r.retired || r.state == "over") ? OutMark : Dim(ink));
		case Col.Perks:
			return Dim(ink);
		default:
			return ink;
		}
	}

	private static Color PnlColor(int v)
	{
		if (v > 0)
		{
			return Profit;
		}
		return (v < 0) ? Loss : ink;
	}

	private static string MarkText(VsRow r)
	{
		List<string> list = new List<string>();
		if (r.owned)
		{
			list.Add(Lang.Tr("owns the shop"));
		}
		if (r.retired)
		{
			list.Add(Lang.Tr("out"));
		}
		else if (r.state == "over")
		{
			list.Add(Lang.Tr("run over"));
		}
		if (r.state == "offline")
		{
			list.Add(Lang.Tr("offline"));
		}
		return string.Join(", ", list);
	}

	private static string PerkText(VsRow r)
	{
		List<string> list = PerkNames(r);
		return (list.Count > 0) ? string.Join(", ", list) : Lang.Tr("none");
	}

	// ---- Names and money, also for the rig

	internal static List<string> PerkNames(VsRow r)
	{
		return (r.perks ?? new List<string>()).Where((string id) => !string.IsNullOrEmpty(id)).Select((string id) => Kit.Plain(Perks.NameOfPerk(id) ?? id)).ToList();
	}

	internal static string TradeName(string spec)
	{
		if (string.IsNullOrEmpty(spec))
		{
			return "?";
		}
		try
		{
			StartingScenario startingScenario = Enum.TryParse<NewGameData.StartType>(spec, out NewGameData.StartType result) ? StartingScenario.GetByStartType(result) : StartingScenario.Get(spec);
			string text = startingScenario?.GetTitle();
			if (!string.IsNullOrEmpty(text))
			{
				return Kit.Plain(text);
			}
		}
		catch
		{
		}
		string text2 = spec.Replace('_', ' ').ToLowerInvariant();
		return char.ToUpperInvariant(text2[0]) + text2.Substring(1);
	}

	internal static string Money(int v)
	{
		return ((v < 0) ? "-$" : "$") + Math.Abs(v).ToString("N0", CultureInfo.InvariantCulture);
	}

	internal static string Signed(int v)
	{
		return ((v > 0) ? "+" : "") + Money(v);
	}
}

[HarmonyPatch]
internal static class VersusScoreboardOpenPatch
{
	private static MethodBase Target()
	{
		return AccessTools.Method(typeof(AdvCalendarUIManager), "OpenUI", Type.EmptyTypes, (Type[])null);
	}

	private static bool Prepare()
	{
		return UiPatchTargets.Found(Target(), "AdvCalendarUIManager.OpenUI()");
	}

	private static MethodBase TargetMethod()
	{
		return Target();
	}

	private static void Postfix(AdvCalendarUIManager __instance)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusScoreboard.OnScreenOpened(__instance);
		}
		catch (Exception e)
		{
			UiErrors.Report("versus scoreboard", e);
		}
	}
}

[HarmonyPatch]
internal static class VersusScoreboardSectionsPatch
{
	private static MethodBase Target()
	{
		return AccessTools.Method(typeof(AdvCalendarUIManager), "OnAnySectionButtonClicked", Type.EmptyTypes, (Type[])null);
	}

	private static bool Prepare()
	{
		return UiPatchTargets.Found(Target(), "AdvCalendarUIManager.OnAnySectionButtonClicked()");
	}

	private static MethodBase TargetMethod()
	{
		return Target();
	}

	private static void Postfix(AdvCalendarUIManager __instance)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusScoreboard.OnSectionsReset(__instance);
		}
		catch (Exception e)
		{
			UiErrors.Report("versus scoreboard", e);
		}
	}
}
