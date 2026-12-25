using System;
using ProbablyTogether.Systems;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProbablyTogether.UI;

/// Versus: when a player's run ends early, a new shop opens with the same trade and perks either way: the score is
/// frozen (out of the race, playing for fun) or counted again from the new shop (racing again).
internal static class VersusRunEndPanel
{
	internal const string RootName = "bellun_probably_together_versus_runend";

	private static RectTransform root;

	private static float readAt;

	private static TextMeshProUGUI title;

	private static TextMeshProUGUI text;

	private static TextMeshProUGUI outLabel;

	private static TextMeshProUGUI resetLabel;

	private static bool shownStopped;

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
		root = Kit.Rect(RootName, (Transform)(object)rectTransform);
		Kit.Stretch(root);
		RectTransform rectTransform2 = Kit.Plate((Transform)(object)root, "plate", out var content, 0.96f, 16, 8f, raycast: true);
		Kit.Pin(rectTransform2, new Vector2(0.5f, 0.5f), Vector2.zero);
		title = Kit.Label((Transform)(object)content, "title", 22f, Kit.Text, 0f, (TextAlignmentOptions)4097);
		text = Kit.Label((Transform)(object)content, "text", 16f, Kit.Dim, 520f, (TextAlignmentOptions)4097);
		Kit.TextButton((Transform)(object)content, "out", Lang.Tr("Freeze score"), 18f, delegate
		{
			Versus.ChooseOut();
		}, out outLabel);
		Kit.TextButton((Transform)(object)content, "reset", Lang.Tr("Start over"), 18f, delegate
		{
			Versus.ChooseReset();
		}, out resetLabel);
		Fill(stopped: false);
		((Component)root).gameObject.SetActive(false);
		return true;
	}

	private static void Fill(bool stopped)
	{
		shownStopped = stopped;
		if (stopped)
		{
			Kit.SetText(title, Lang.Tr("This shop is finished, but your friends play on."));
			Kit.SetText(text, Lang.Tr("A new shop opens with the same trade and perks. Keep your score frozen, or start over and race again."));
		}
		else
		{
			Kit.SetText(title, Lang.Tr("Your run is over, but the race goes on."));
			Kit.SetText(text, Lang.Tr("A new shop opens with the same trade and perks on the day the race is on. Freeze your score where it is and play on for fun, or start over and race again: the days you played are lost and your rivals keep their lead."));
		}
		if ((Object)(object)outLabel != (Object)null)
		{
			Kit.SetText(outLabel, Lang.Tr("Freeze score"));
		}
		if ((Object)(object)resetLabel != (Object)null)
		{
			Kit.SetText(resetLabel, Lang.Tr("Start over"));
		}
	}

	[SystemTick]
	private static void Tick()
	{
		if (Ui.Headless || Time.realtimeSinceStartup - readAt < 0.25f)
		{
			return;
		}
		readAt = Time.realtimeSinceStartup;
		try
		{
			bool flag = Net.Versus && Versus.AwaitingChoice;
			if (!flag)
			{
				if ((Object)(object)root != (Object)null && ((Component)root).gameObject.activeSelf)
				{
					((Component)root).gameObject.SetActive(false);
				}
				return;
			}
			if (Build())
			{
				if (Versus.Stopped != shownStopped)
				{
					Fill(Versus.Stopped);
				}
				if (!((Component)root).gameObject.activeSelf)
				{
					((Component)root).gameObject.SetActive(true);
				}
				((Transform)root).SetAsLastSibling();
			}
		}
		catch (Exception e)
		{
			UiErrors.Report("versus run end panel", e);
		}
	}
}
