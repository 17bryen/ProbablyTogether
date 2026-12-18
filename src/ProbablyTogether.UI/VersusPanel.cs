using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyTogether.Systems;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;
using UnityEngine.UI;

namespace ProbablyTogether.UI;

/// Versus: the bedtime bar over the player's own shop.
internal static class VersusPanel
{
	internal const string RootName = "bellun_probably_together_versus";

	private static RectTransform root;

	private static RectTransform bedPlate;

	private static TextMeshProUGUI bedTitle;

	private static TextMeshProUGUI bedNames;

	private static TextMeshProUGUI bedButtonLabel;

	private static Button bedButton;

	private static float readAt;

	internal static string BedText { get; private set; } = "";

	internal static bool Visible => (Object)(object)root != (Object)null && ((Component)root).gameObject.activeSelf;

	private static bool Build()
	{
		if ((Object)(object)root != (Object)null)
		{
			return true;
		}
		CustomUIManager instance = CustomUIManager.Instance;
		RectTransform rectTransform = ((Object)(object)instance != (Object)null) ? instance.GetLayerRoot("overlay") : null;
		if ((Object)(object)rectTransform == (Object)null)
		{
			return false;
		}
		Transform val = ((Transform)rectTransform).Find(RootName);
		if ((Object)(object)val != (Object)null)
		{
			Object.Destroy((Object)(object)((Component)val).gameObject);
		}
		root = Kit.Rect(RootName, (Transform)(object)rectTransform);
		Kit.Stretch(root);
		bedPlate = Kit.Plate((Transform)(object)root, "bed", out var content2, 0.92f, 10, 3f, raycast: true);
		Kit.Pin(bedPlate, new Vector2(0.5f, 1f), new Vector2(0f, -16f));
		bedTitle = Kit.Label((Transform)(object)content2, "title", 18f, Kit.Text, 0f, (TextAlignmentOptions)4097);
		bedNames = Kit.Label((Transform)(object)content2, "names", 15f, Kit.Dim, 460f, (TextAlignmentOptions)4097);
		bedButton = Kit.TextButton((Transform)(object)content2, "button", Lang.Tr("Go to bed"), 16f, delegate
		{
			Versus.PressBed(!Versus.LocalReady);
		}, out bedButtonLabel);
		((Object)((Component)bedButton).gameObject).name = "bellun_probably_together_versus_bed";
		((Component)root).gameObject.SetActive(false);
		return true;
	}

	[SystemTick]
	private static void Tick()
	{
		if (Ui.Headless)
		{
			return;
		}
		bool flag = Net.Versus && Versus.Rules != null && Versus.ShopUp && Game.ShopLoaded && !VersusFixerWindow.IsOpen && !VersusRequestWindow.IsOpen;
		if (!flag)
		{
			if ((Object)(object)root != (Object)null && ((Component)root).gameObject.activeSelf)
			{
				((Component)root).gameObject.SetActive(false);
			}
			return;
		}
		if (Time.realtimeSinceStartup - readAt < 0.25f)
		{
			return;
		}
		readAt = Time.realtimeSinceStartup;
		try
		{
			if (!Build())
			{
				return;
			}
			if (!((Component)root).gameObject.activeSelf)
			{
				((Component)root).gameObject.SetActive(true);
			}
			((Transform)root).SetAsLastSibling();
			Refresh();
		}
		catch (Exception e)
		{
			UiErrors.Report("versus panel", e);
		}
	}

	private static void Refresh()
	{
		IReadOnlyList<VsRow> board = Versus.Board;
		bool flag = !Versus.Ended && board.Any((VsRow r) => r.ready) || Versus.LocalReady || IsClosed();
		if (((Component)bedPlate).gameObject.activeSelf != flag)
		{
			((Component)bedPlate).gameObject.SetActive(flag);
		}
		if (flag)
		{
			List<VsRow> list2 = board.Where((VsRow r) => r.state != "offline" && r.state != "over" && r.state != "starting" && r.state != "loading").ToList();
			int secondsLeft = Versus.SecondsLeft;
			string text5 = ((secondsLeft >= 0) ? ("  " + Lang.Trf("{0} left", (secondsLeft / 60).ToString(CultureInfo.InvariantCulture) + ":" + (secondsLeft % 60).ToString("00", CultureInfo.InvariantCulture))) : "");
			Kit.SetText(bedTitle, Lang.Trf("Bedtime: {0}/{1} shops ready", list2.Count((VsRow r) => r.ready).ToString(CultureInfo.InvariantCulture), list2.Count.ToString(CultureInfo.InvariantCulture)) + text5);
			Kit.SetText(bedNames, string.Join("   ", list2.Select((VsRow r) => "<color=#" + Kit.Hex(Kit.PlayerColor(r.player)) + ">" + Kit.Name(r.name) + "</color> " + (r.ready ? ("<color=#" + Kit.Hex(Kit.Good) + ">" + Lang.Tr("ready") + "</color>") : ("<color=#" + Kit.Hex(Kit.Dim) + ">" + Lang.Tr("not yet") + "</color>")))));
			Kit.SetText(bedButtonLabel, Lang.Tr(Versus.LocalReady ? "Not yet" : "Go to bed"));
			((Selectable)bedButton).interactable = Versus.LocalReady || IsClosed();
			BedText = Kit.Plain(((TMP_Text)bedTitle).text + " | " + ((TMP_Text)bedNames).text);
		}
	}

	private static bool IsClosed()
	{
		PlayerStore store = Game.Store;
		return store != null && (int)store.storeState == 0 && !Versus.Ended;
	}




}
