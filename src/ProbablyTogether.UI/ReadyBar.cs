using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;
using UnityEngine.UI;

namespace ProbablyTogether.UI;

public static class ReadyBar
{
	public sealed class View
	{
		public bool Active;

		public IList<int> Ready = new List<int>();

		public int Needed;

		public float SecondsLeft = -1f;

		public bool Held;

		public bool LocalReady;

		public bool CanPress = true;

		public string Note;
	}

	private static Func<View> read;

	private static Action<bool> press;

	private static View current;

	private static float readAt;

	private static RectTransform section;

	private static TextMeshProUGUI title;

	private static TextMeshProUGUI squares;

	private static TextMeshProUGUI note;

	private static TextMeshProUGUI buttonLabel;

	private static Button button;

	public static bool Bound => read != null;

	public static string BoundBy => read?.Method.DeclaringType?.FullName ?? "";

	public static bool Visible
	{
		get
		{
			if (current == null || !current.Active)
			{
				return false;
			}
			if (Net.Versus)
			{
				return VersusPanel.Up;
			}
			return Bound && Ui.ShopOnline;
		}
	}

	public static View Current => current;

	public static string Text
	{
		get
		{
			if (!((Object)(object)title != (Object)null))
			{
				return "";
			}
			return ((TMP_Text)title).text;
		}
	}

	public static void Bind(Func<View> readView, Action<bool> onPress)
	{
		read = readView;
		press = onPress;
		Refresh();
		Log.Info("ui: ready indicator bound to " + (readView?.Method.DeclaringType?.Name ?? "nothing"));
	}

	internal static KeyValuePair<Func<View>, Action<bool>> Saved()
	{
		return new KeyValuePair<Func<View>, Action<bool>>(read, press);
	}

	internal static void Restore(KeyValuePair<Func<View>, Action<bool>> b)
	{
		read = b.Key;
		press = b.Value;
		Refresh();
		Log.Info("ui: ready indicator binding restored (" + ((BoundBy.Length > 0) ? BoundBy : "nothing") + ")");
	}

	public static bool IsReady(int player)
	{
		if (current != null && current.Active && current.Ready != null)
		{
			return current.Ready.Contains(player);
		}
		return false;
	}

	/// Tells the bound day-night what the player chose. The list's own button goes through the sleeping bag menu
	/// (BedMenu); the game's End Day button there is what makes the player ready.
	public static void Press(bool ready)
	{
		if (press == null)
		{
			Log.Warn("ui: ready pressed but day-night has not bound the indicator");
			return;
		}
		try
		{
			press(ready);
		}
		catch (Exception ex)
		{
			Log.Error("ui: ready press: " + ex);
		}
		readAt = -10f;
	}

	public static void Refresh()
	{
		readAt = -10f;
	}

	/// The bedtime part sits at the bottom of the player list: a line, the count and timer with the ready button, a note.
	internal static void OnOverlayBuilt()
	{
		section = Kit.Rect("ready", Presence.RosterContent);
		VerticalLayoutGroup obj = ((Component)section).gameObject.AddComponent<VerticalLayoutGroup>();
		((HorizontalOrVerticalLayoutGroup)obj).spacing = 2f;
		((LayoutGroup)obj).padding = new RectOffset(0, 0, 4, 0);
		((HorizontalOrVerticalLayoutGroup)obj).childControlWidth = true;
		((HorizontalOrVerticalLayoutGroup)obj).childControlHeight = true;
		((HorizontalOrVerticalLayoutGroup)obj).childForceExpandWidth = true;
		((HorizontalOrVerticalLayoutGroup)obj).childForceExpandHeight = false;
		Image line = Kit.Box((Transform)(object)section, "line", new Color(Kit.Border.r, Kit.Border.g, Kit.Border.b, 0.35f));
		((Component)line).gameObject.AddComponent<LayoutElement>().preferredHeight = 1f;
		HorizontalLayoutGroup row = Kit.Row((Transform)(object)section, "row", 8f);
		((LayoutGroup)row).childAlignment = (TextAnchor)3;
		title = Kit.Label(((Component)row).transform, "title", 14f, Kit.Text, 0f, (TextAlignmentOptions)4097);
		squares = Kit.Label(((Component)row).transform, "squares", 14f, Kit.Dim, 0f, (TextAlignmentOptions)4097);
		((Component)title).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
		button = Kit.TextButton(((Component)row).transform, "button", Lang.Tr("I'm ready"), 14f, BedMenu.Toggle, out buttonLabel);
		((Object)((Component)button).gameObject).name = "bellun_probably_together_ready_button";
		note = Kit.Label((Transform)(object)section, "note", 13f, Kit.Warn, 340f, (TextAlignmentOptions)4097);
		((Component)section).gameObject.SetActive(false);
	}

	internal static bool SectionShown
	{
		get
		{
			if ((Object)(object)section != (Object)null)
			{
				return ((Component)section).gameObject.activeSelf;
			}
			return false;
		}
	}

	internal static void Tick()
	{
		float realtimeSinceStartup = Time.realtimeSinceStartup;
		bool versus = Net.Versus;
		if (versus ? !VersusPanel.Up : (read == null || !Ui.ShopOnline))
		{
			current = null;
			Show(false);
			return;
		}
		if (realtimeSinceStartup - readAt < 0.25f)
		{
			return;
		}
		readAt = realtimeSinceStartup;
		bool before = SectionShown;
		try
		{
			current = versus ? VersusPanel.View() : read();
		}
		catch (Exception e)
		{
			UiErrors.Report("ready view", e);
			current = null;
		}
		bool flag = Visible && !NewRun.Visible;
		Show(flag);
		if (flag != before)
		{
			Presence.RosterChanged();
		}
		if (!flag || (Object)(object)section == (Object)null)
		{
			return;
		}
		int num = ((current.Needed > 0) ? current.Needed : Net.Players.Count);
		int num2 = current.Ready?.Count ?? 0;
		string text = ((current.SecondsLeft >= 0f) ? ("  " + (current.Held ? ("<color=#" + Kit.Hex(Kit.Bad) + ">" + Countdown(current.SecondsLeft) + "</color>") : Countdown(current.SecondsLeft))) : "");
		string format = (versus ? "Bedtime: {0}/{1} shops ready" : "Ready for the night: {0}/{1}");
		Kit.SetText(title, Lang.Trf(format, num2.ToString(CultureInfo.InvariantCulture), num.ToString(CultureInfo.InvariantCulture)) + text);
		Kit.SetText(squares, "<color=#" + Kit.Hex(Kit.Good) + ">" + new string('■', num2) + "</color><color=#" + Kit.Hex(Kit.Dim) + ">" + new string('■', Mathf.Max(0, num - num2)) + "</color>");
		((Component)squares).gameObject.SetActive(!versus);
		Kit.SetText(note, Kit.Safe(Lang.Tr(current.Note ?? "")));
		((Component)note).gameObject.SetActive(!string.IsNullOrEmpty(current.Note));
		Kit.SetText(buttonLabel, Lang.Tr(current.LocalReady ? (versus ? "Not yet" : "Not ready") : (versus ? "Go to bed" : "I'm ready")));
		((Selectable)button).interactable = current.CanPress || current.LocalReady;
	}

	private static void Show(bool on)
	{
		if ((Object)(object)section != (Object)null && ((Component)section).gameObject.activeSelf != on)
		{
			((Component)section).gameObject.SetActive(on);
		}
	}

	private static string Countdown(float s)
	{
		int num = Mathf.Max(0, Mathf.CeilToInt(s));
		return Lang.Trf("{0} left", (num / 60).ToString(CultureInfo.InvariantCulture) + ":" + (num % 60).ToString("00", CultureInfo.InvariantCulture));
	}
}
