using System;
using ProbablyTogether.Systems;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProbablyTogether.UI;

/// Versus: when a player's run ends early, stop with the score kept, or start again with the same trade and perks.
internal static class VersusRunEndPanel
{
	internal const string RootName = "bellun_probably_together_versus_runend";

	private static RectTransform root;

	private static float readAt;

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
		TextMeshProUGUI t = Kit.Label((Transform)(object)content, "title", 22f, Kit.Text, 0f, (TextAlignmentOptions)4097);
		Kit.SetText(t, Lang.Tr("Your run is over, but the race goes on."));
		TextMeshProUGUI t2 = Kit.Label((Transform)(object)content, "text", 16f, Kit.Dim, 520f, (TextAlignmentOptions)4097);
		Kit.SetText(t2, Lang.Tr("Stop here and your score stays on the board as it is. Or start a new shop with the same trade and perks on the day the race is on: the days you played are lost and your rivals keep their lead."));
		Kit.TextButton((Transform)(object)content, "out", Lang.Tr("Stop here"), 18f, delegate
		{
			Versus.ChooseOut();
		}, out var _);
		Kit.TextButton((Transform)(object)content, "reset", Lang.Tr("Start again"), 18f, delegate
		{
			Versus.ChooseReset();
		}, out var _);
		((Component)root).gameObject.SetActive(false);
		return true;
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
