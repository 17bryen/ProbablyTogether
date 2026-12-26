using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using ProbablyTogether.Systems;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ProbablyTogether.UI;

/// Rival Shops: the run's end screen. When the host ends the run (Versus.OnEnd), every copy shows the game's own
/// game-over panel with one of two endings this mod registers with the game (ModHelper.AddEnding): a victory for the
/// shop on top of the final board, a defeat for every other one. The panel's button opens the game's run summary,
/// which names the ending in its header and gets one more tab here, Rival Shops, with the final standings.
/// Both endings let the player keep playing: after the run, each shop's days end on their own.
internal static class VersusEndScreen
{
	internal const string ModId = "bellun_probably_together";

	internal const string WonId = "bellun_probably_together_versus_won";

	internal const string LostId = "bellun_probably_together_versus_lost";

	private static bool registered;

	private static bool pending;

	private static float readAt;

	/// The ending this copy showed for the run ("" none yet).
	internal static string Shown { get; private set; } = "";

	internal static bool Won { get; private set; }

	/// This shop's place on the final board (1 = first) and the number of shops.
	internal static int Place { get; private set; }

	internal static int Count { get; private set; }

	/// The run summary's Rival Shops tab was added, with this many rows.
	internal static int StandingsRows { get; private set; } = -1;

	/// The summary's Continue button was renamed Keep Playing.
	internal static bool KeepPlayingNamed { get; private set; }

	private static string winnerName = "";

	private static bool boughtOut;

	internal static bool IsOurs(string endingId)
	{
		return endingId == WonId || endingId == LostId;
	}

	/// The run is over: the end screen comes as soon as this copy's shop is up.
	internal static void Pend()
	{
		IReadOnlyList<VsRow> board = Versus.Board;
		Count = board.Count;
		Place = 0;
		for (int i = 0; i < board.Count; i++)
		{
			if (board[i].player == Net.LocalPlayer)
			{
				Place = i + 1;
				break;
			}
		}
		Won = Place == 1;
		winnerName = (board.Count > 0) ? Kit.Name(board[0].name) : "";
		boughtOut = Versus.Buyout && board.Count > 0 && board[0].owned;
		Shown = "";
		StandingsRows = -1;
		KeepPlayingNamed = false;
		pending = Place > 0 && !Ui.Headless;
		Log.Info("versus: end screen: " + (Place > 0 ? ((Won ? "victory" : "defeat") + ", place " + Place + " of " + Count) : "no shop of ours on the board") + (boughtOut ? " (bought out)" : ""));
	}

	private static void Register()
	{
		if (registered)
		{
			return;
		}
		ModHelper.AddEnding(ModId, WonId, WonTitle, WonText, victory: true);
		ModHelper.AddEnding(ModId, LostId, LostTitle, LostText, victory: true);
		registered = true;
	}

	private static string WonTitle()
	{
		return boughtOut ? Lang.Tr("The Deed Is Yours") : Lang.Tr("Last Shop Standing");
	}

	private static string WonText()
	{
		return boughtOut ? Lang.Tr("You bought out your shop before any rival could. Down on the lower levels, every counter knows whose name is on the deed now.") : Lang.Tr("Your shop eclipsed every rival on the lower levels. Their customers came to your counter, and one by one their shutters came down.");
	}

	private static string LostTitle()
	{
		return boughtOut ? Lang.Tr("Outbought") : Lang.Tr("Pushed Out");
	}

	private static string LostText()
	{
		string text = boughtOut ? Lang.Trf("{0} bought out their shop first. The lower levels answer to them now, and your counter is just another stall.", winnerName) : Lang.Trf("{0}'s shop eclipsed yours on the lower levels. Your customers drifted to their counter, and the trade went with them.", winnerName);
		return text + " " + Lang.Trf("Final standing: {0} of {1}.", Place.ToString(CultureInfo.InvariantCulture), Count.ToString(CultureInfo.InvariantCulture));
	}

	[SystemTick]
	private static void Tick()
	{
		if (!pending || Time.realtimeSinceStartup - readAt < 0.25f)
		{
			return;
		}
		readAt = Time.realtimeSinceStartup;
		if (!Net.Versus || !Versus.Ended)
		{
			pending = false;
			return;
		}
		if (!Game.ShopLoaded || !PlayerStore.HasInstance || (Object)(object)GameOverUIManager.Instance == (Object)null || StoreStation.Instance == null)
		{
			if (Log.Allow("versus|endscreen", 5000L, out var _))
			{
				Log.Info("versus: the end screen waits (shop loaded " + Game.ShopLoaded + ", store " + PlayerStore.HasInstance + ", game-over panel " + ((Object)(object)GameOverUIManager.Instance != (Object)null) + ", station " + (StoreStation.Instance != null) + ")");
			}
			return;
		}
		pending = false;
		try
		{
			Register();
			// A shop whose own run ended early has the game's game-over up: this ending takes its place.
			RunSummaryUI.Close();
			string text = Won ? WonId : LostId;
			PlayerStore.Instance.ExecuteGameOver(text);
			Shown = text;
			Log.Info("versus: the run's end screen is up (" + (Won ? "victory" : "defeat") + ")");
		}
		catch (Exception e)
		{
			UiErrors.Report("versus end screen", e);
		}
	}

	// ---- The run summary's Rival Shops tab

	private static readonly Color Cream = NewGameStyle.Hex("d1c8a5");

	private static readonly Color Grey = NewGameStyle.Hex("a8aea5");

	private static readonly Color Gold = NewGameStyle.Hex("e0d09b");

	private static readonly Color Green = NewGameStyle.PERK_POSITIVE;

	private const float ColRank = 60f;

	private const float ColMark = 260f;

	private const float ColScore = 200f;

	private const float RowSize = 22f;

	private const float HeadSize = 16f;

	/// After the game built its summary for one of our endings: one more tab, second in the row, and its page.
	internal static void AddStandingsTab()
	{
		List<CustomUIElement> tabs = AccessTools.Field(typeof(RunSummaryUI), "tabs").GetValue(null) as List<CustomUIElement>;
		List<GameObject> pages = AccessTools.Field(typeof(RunSummaryUI), "pages").GetValue(null) as List<GameObject>;
		List<Sprite> sprites = AccessTools.Field(typeof(RunSummaryUI), "tabNormalSprites").GetValue(null) as List<Sprite>;
		MethodInfo select = AccessTools.Method(typeof(RunSummaryUI), "SelectPage", (Type[])null, (Type[])null);
		MethodInfo addPage = AccessTools.Method(typeof(RunSummaryUI), "AddPage", (Type[])null, (Type[])null);
		CustomUIManager instance = CustomUIManager.Instance;
		if (tabs == null || pages == null || sprites == null || select == null || addPage == null || (Object)(object)instance == (Object)null || tabs.Count == 0 || pages.Count != tabs.Count || tabs[0]?.root == null || (Object)(object)pages[0] == (Object)null)
		{
			Log.Warn("versus: the run summary has no tabs to add the standings to");
			return;
		}
		RectTransform row = tabs[0].root.transform.parent as RectTransform;
		RectTransform host = pages[0].transform.parent as RectTransform;
		CustomUIBuilder b = instance.BuildInto(row, useMetaPrefabs: true, "run_summary_versus");
		if (b == null || (Object)(object)host == (Object)null)
		{
			return;
		}
		int index = pages.Count;
		b.AddButton(Lang.Tr("Rival Shops"), delegate
		{
			select.Invoke(null, new object[1] { index });
		});
		CustomUIElement last = b.Last;
		tabs.Add(last);
		sprites.Add((last.button != null && last.button.image != null) ? last.button.image.sprite : null);
		last.root.transform.SetSiblingIndex(tabs[0].root.transform.GetSiblingIndex() + 1);
		addPage.Invoke(null, new object[4]
		{
			instance,
			b,
			host,
			new Action<CustomUIBuilder>(FillStandings)
		});
		if (pages.Count > index && (Object)(object)pages[index] != (Object)null)
		{
			pages[index].SetActive(false);
		}
	}

	/// The summary's Continue (the game's own word) keeps the shop going after the run: it says so.
	internal static void NameKeepPlaying()
	{
		GameObject gameObject = AccessTools.Field(typeof(RunSummaryUI), "root").GetValue(null) as GameObject;
		if ((Object)(object)gameObject == (Object)null)
		{
			return;
		}
		string text = LocHelper.GetLocalizedMainMenu("new_continue");
		foreach (Button componentsInChild in gameObject.GetComponentsInChildren<Button>(true))
		{
			TextMeshProUGUI componentInChildren = ((Component)componentsInChild).GetComponentInChildren<TextMeshProUGUI>(true);
			if ((Object)(object)componentInChildren != (Object)null && ((TMP_Text)componentInChildren).text == text)
			{
				((TMP_Text)componentInChildren).text = Lang.Tr("Keep Playing");
				KeepPlayingNamed = true;
			}
		}
	}

	private static void FillStandings(CustomUIBuilder b)
	{
		IReadOnlyList<VsRow> board = Versus.Board;
		b.BeginColumn(10f);
		ExpandWidth(b.CurrentContainer);
		Label(b, Lang.Tr("Final standings"), 22f, Cream, bold: true);
		string line = boughtOut ? Lang.Trf("{0} bought out their shop first.", winnerName) : Lang.Trf("{0}'s shop led the lower levels after day {1}.", winnerName, (Versus.Rules?.lobbyDay ?? 0).ToString(CultureInfo.InvariantCulture));
		Label(b, line, 18f, Grey);
		b.End();
		b.BeginPanel(1200f, -1f, TextAnchor.UpperLeft, 18f, 10f);
		ExpandWidth(b.CurrentContainer);
		LayoutGroup component = b.CurrentContainer.GetComponent<LayoutGroup>();
		if (component != null)
		{
			component.padding = new RectOffset(24, 24, 18, 18);
		}
		Row(b, "#", Lang.Tr("Shop"), "", Lang.Tr("Score"), HeadSize, Grey, Grey, bold: false);
		b.AddSeparator();
		int num = 0;
		for (int i = 0; i < board.Count; i++)
		{
			VsRow r = board[i];
			bool own = r.player == Net.LocalPlayer;
			string mark = r.owned ? Lang.Tr("owns the shop") : (r.retired ? Lang.Tr("out") : "");
			Row(b, (i + 1).ToString(CultureInfo.InvariantCulture), Kit.Name(r.name), mark, VersusScoreboard.Money(r.Worth), RowSize, own ? Gold : Cream, r.owned ? Green : Grey, own);
			num++;
		}
		b.End();
		StandingsRows = num;
	}

	private static void Row(CustomUIBuilder b, string rank, string name, string mark, string score, float size, Color ink, Color markInk, bool bold)
	{
		b.BeginRow(16f, TextAnchor.MiddleLeft);
		Label(b, rank, size, ink, bold).SetFixedWidth(ColRank);
		Label(b, name, size, ink, bold).SetFlexible(1f, 0f);
		Label(b, mark, size * 0.8f, markInk).SetFixedWidth(ColMark);
		CustomUIElement customUIElement = Label(b, score, size, ink, bold);
		customUIElement.SetFixedWidth(ColScore);
		if (customUIElement.text != null)
		{
			((TMP_Text)customUIElement.text).alignment = TextAlignmentOptions.Right;
		}
		b.End();
	}

	private static CustomUIElement Label(CustomUIBuilder b, string text, float size, Color color, bool bold = false)
	{
		b.AddLabel(text ?? "");
		CustomUIElement last = b.Last;
		TextMeshProUGUI text2 = last.text;
		if (text2 != null)
		{
			((TMP_Text)text2).enableAutoSizing = false;
			((TMP_Text)text2).fontSize = size;
			((Graphic)text2).color = color;
			((TMP_Text)text2).fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
			((TMP_Text)text2).enableWordWrapping = false;
			((Graphic)text2).raycastTarget = false;
		}
		return last;
	}

	private static void ExpandWidth(RectTransform rect)
	{
		HorizontalOrVerticalLayoutGroup component = ((Component)rect).GetComponent<HorizontalOrVerticalLayoutGroup>();
		if (component != null)
		{
			component.childForceExpandWidth = true;
		}
	}
}

/// The game's run summary, built for one of the Rival Shops endings, gets the standings tab.
[HarmonyPatch]
internal static class VersusEndSummaryPatch
{
	private static MethodBase TargetMethod()
	{
		return AccessTools.Method(typeof(RunSummaryUI), "Build", (Type[])null, (Type[])null);
	}

	private static bool Prepare()
	{
		return TargetMethod() != null;
	}

	private static void Postfix(string endingId)
	{
		if (!VersusEndScreen.IsOurs(endingId))
		{
			return;
		}
		try
		{
			VersusEndScreen.AddStandingsTab();
		}
		catch (Exception e)
		{
			UiErrors.Report("versus end standings", e);
		}
		try
		{
			VersusEndScreen.NameKeepPlaying();
		}
		catch (Exception e)
		{
			UiErrors.Report("versus keep playing", e);
		}
	}
}
