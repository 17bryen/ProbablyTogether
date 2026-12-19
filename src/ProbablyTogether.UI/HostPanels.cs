using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Components;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ProbablyTogether.UI;

/// Host setup screen (password, port, LAN address) and new-shop rules screen.
/// Both reuse the game's difficulty-screen prefab, with its plates and options hidden and rows built from the game's own pieces.
internal static partial class HostPanels
{
	internal const string SetupWindow = "bellun_probably_together.host_setup";

	internal const string RulesWindow = "bellun_probably_together.host_rules";

	internal const string VersusWindow = "bellun_probably_together.host_versus";

	private const float Left = 58f;

	private const float Width = 974f;

	private sealed class Check
	{
		public bool On;

		public GameObject Mark;
	}

	private sealed class Panel
	{
		public CustomUIWindow Window;

		public NewGameDifficultyFrame Frame;

		public RectTransform Body;

		public readonly Dictionary<string, TMP_InputField> Inputs = new Dictionary<string, TMP_InputField>(StringComparer.Ordinal);

		public readonly Dictionary<string, Check> Checks = new Dictionary<string, Check>(StringComparer.Ordinal);

		public readonly Dictionary<string, Picker> Pickers = new Dictionary<string, Picker>(StringComparer.Ordinal);

		public TextMeshProUGUI Note;
	}

	private static Panel setup;

	private static Panel rules;

	private static Panel versus;

	internal static string LastProblem = "";

	internal static bool SetupOpen => setup != null && setup.Window != null && setup.Window.IsAlive;

	internal static bool RulesOpen => rules != null && rules.Window != null && rules.Window.IsAlive;

	internal static bool VersusOpen => versus != null && versus.Window != null && versus.Window.IsAlive;

	private static Panel Open(string id, string title, Action onContinue, string layer = "menu")
	{
		CustomUIManager instance = CustomUIManager.Instance;
		if ((Object)(object)instance == (Object)null || (Object)(object)instance.newGameDifficultyPrefab == (Object)null)
		{
			throw new InvalidOperationException("the game's new game panel is not available");
		}
		CustomUIWindow window = instance.CreateWindow(id, null, layer, instance.newGameDifficultyPrefab).SetCloseOnEscape().GetWindow();
		NewGameDifficultyFrame frame = (window.root != null) ? window.root.GetComponent<NewGameDifficultyFrame>() : null;
		if ((Object)(object)frame == (Object)null)
		{
			window.Close();
			throw new InvalidOperationException("the game's new game panel has no frame");
		}
		Panel panel = new Panel
		{
			Window = window,
			Frame = frame
		};
		frame.headerTitle.text = title;
		// Hide the difficulty screen's own contents.
		foreach (Component item in new Component[4] { frame.platesHost, frame.prevButton, frame.nextButton, frame.optionsHost })
		{
			if ((Object)(object)item != (Object)null)
			{
				item.gameObject.SetActive(false);
			}
		}
		// Keep the prefab's rule over the Continue button; drop the one that closed the plates.
		try
		{
			List<RectTransform> list = new List<RectTransform>();
			foreach (Transform item2 in frame.panel)
			{
				RectTransform rectTransform = item2 as RectTransform;
				if ((Object)(object)rectTransform != (Object)null && item2.gameObject.activeSelf && (Object)(object)item2.GetComponent<Image>() != (Object)null && rectTransform.rect.height <= 3f && rectTransform.rect.width > 500f)
				{
					list.Add(rectTransform);
				}
			}
			foreach (RectTransform item3 in list.OrderBy((RectTransform r) => r.position.y).Skip(1))
			{
				item3.gameObject.SetActive(false);
			}
		}
		catch
		{
		}
		panel.Body = NewGameUIElements.NewRect(frame.panel, "bellun_probably_together_body", 0f, 0f, 1110f, 958f);
		frame.backButton.onClick.AddListener(NewGameUIElements.PlayClick);
		frame.continueButton.onClick.RemoveAllListeners();
		frame.continueButton.onClick.AddListener(delegate
		{
			NewGameUIElements.PlayClick();
			onContinue();
		});
		frame.continueLabel.text = LocHelper.GetLocalizedMainMenu("new_continue");
		frame.continueButton.interactable = true;
		NewGameUIElements.RefreshContinueLook(frame, hovered: false);
		panel.Note = NewGameUIElements.NewText(frame, panel.Body, "note", Left, 800f, Width, 60f, FontLoader.FontRole.Noto_Sans, 20f, NewGameStyle.WARNING_DANGER, TextAlignmentOptions.Center, wrap: true);
		panel.Note.text = "";
		return panel;
	}

	private static TextMeshProUGUI Label(Panel p, string name, float y, string text, float size = 22f, bool dim = false, float height = 30f, bool wrap = false, float x = Left, float width = Width)
	{
		TextMeshProUGUI textMeshProUGUI = NewGameUIElements.NewText(p.Frame, p.Body, name, x, y, width, height, FontLoader.FontRole.Noto_Sans, size, dim ? NewGameStyle.DESCRIPTION : NewGameStyle.START_WITH, wrap ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft, wrap);
		textMeshProUGUI.text = text;
		return textMeshProUGUI;
	}

	private static void Rule(Panel p, string name, float y)
	{
		NewGameUIElements.NewImage(p.Body, name, Left, y, Width, 2f, null, NewGameStyle.SEPARATOR);
	}

	private static TMP_InputField Input(Panel p, string id, float x, float y, float width, string value, int limit, bool password = false)
	{
		Image image = NewGameUIElements.NewImage(p.Body, id + "_frame", x, y, width, 46f, p.Frame.frame2Square, NewGameStyle.DIFF_CHECKBOX_BORDER);
		image.type = Image.Type.Sliced;
		TMP_InputField tMP_InputField = NewGameUIElements.NewInputField(p.Frame, p.Body, id, x + 14f, y, width - 28f, 46f, FontLoader.FontRole.Noto_Sans, 22f, NewGameStyle.TITLE, limit);
		if (password)
		{
			tMP_InputField.contentType = TMP_InputField.ContentType.Password;
		}
		tMP_InputField.text = value ?? "";
		tMP_InputField.ForceLabelUpdate();
		p.Inputs[id] = tMP_InputField;
		return tMP_InputField;
	}

	/// Copies the difficulty screen's "Endless Mode" checkbox.
	private static void Checkbox(Panel p, string id, float y, string text, bool on)
	{
		NewGameCheckbox endless = p.Frame.endless;
		Check check = new Check
		{
			On = on
		};
		p.Checks[id] = check;
		if (endless == null || (Object)(object)endless.root == (Object)null)
		{
			// No checkbox to copy in this build: show the state as text.
			Label(p, id, y, (on ? "[x] " : "[ ] ") + text);
			return;
		}
		GameObject gameObject = Object.Instantiate(endless.root.gameObject, p.Body);
		gameObject.name = "bellun_probably_together_" + id;
		gameObject.SetActive(true);
		Image[] componentsInChildren = endless.root.GetComponentsInChildren<Image>(includeInactive: true);
		Image[] componentsInChildren2 = gameObject.GetComponentsInChildren<Image>(includeInactive: true);
		int num = Array.IndexOf(componentsInChildren, endless.mark);
		int num2 = Array.IndexOf(componentsInChildren, endless.border);
		Image image = (num >= 0 && num < componentsInChildren2.Length) ? componentsInChildren2[num] : null;
		Image image2 = (num2 >= 0 && num2 < componentsInChildren2.Length) ? componentsInChildren2[num2] : null;
		TextMeshProUGUI componentInChildren = gameObject.GetComponentInChildren<TextMeshProUGUI>(includeInactive: true);
		Button button = gameObject.GetComponentInChildren<Button>(includeInactive: true);
		CanvasGroup component = gameObject.GetComponent<CanvasGroup>();
		foreach (LocalizeStringEvent componentsInChild in gameObject.GetComponentsInChildren<LocalizeStringEvent>(includeInactive: true))
		{
			componentsInChild.enabled = false;
		}
		WildNetworkUI.SetRect((RectTransform)gameObject.transform, Left, y, Width, 32f);
		if ((Object)(object)componentInChildren != (Object)null)
		{
			componentInChildren.text = text;
			componentInChildren.enableWordWrapping = false;
			WildNetworkUI.SetRect(componentInChildren.rectTransform, 44f, 0f, Width - 44f, 32f);
		}
		if ((Object)(object)image2 != (Object)null)
		{
			image2.color = NewGameStyle.DIFF_CHECKBOX_BORDER;
		}
		if ((Object)(object)component != (Object)null)
		{
			component.alpha = 1f;
		}
		check.Mark = ((Object)(object)image != (Object)null) ? image.gameObject : null;
		if (check.Mark != null)
		{
			check.Mark.SetActive(on);
		}
		if ((Object)(object)button != (Object)null)
		{
			button.interactable = true;
			button.onClick.RemoveAllListeners();
			button.onClick.AddListener(delegate
			{
				NewGameUIElements.PlayClick();
				check.On = !check.On;
				if (check.Mark != null)
				{
					check.Mark.SetActive(check.On);
				}
			});
		}
	}

	private static string Text(Panel p, string id)
	{
		TMP_InputField value;
		return (p != null && p.Inputs.TryGetValue(id, out value) && (Object)(object)value != (Object)null) ? (value.text ?? "") : "";
	}

	private static void Note(Panel p, string text)
	{
		if (p != null && (Object)(object)p.Note != (Object)null)
		{
			p.Note.text = text ?? "";
		}
		if (!string.IsNullOrEmpty(text))
		{
			Log.Info("host: " + text);
		}
	}

	internal static bool PortFree(int port)
	{
		try
		{
			TcpListener tcpListener = new TcpListener(IPAddress.Any, port);
			tcpListener.Start();
			tcpListener.Stop();
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static string LanAddress()
	{
		try
		{
			foreach (IPAddress address in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
			{
				if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address))
				{
					continue;
				}
				byte[] addressBytes = address.GetAddressBytes();
				if (addressBytes[0] == 10 || (addressBytes[0] == 172 && addressBytes[1] >= 16 && addressBytes[1] <= 31) || (addressBytes[0] == 192 && addressBytes[1] == 168))
				{
					return address.ToString();
				}
			}
		}
		catch
		{
		}
		return null;
	}

	/// A select over a few options, drawn with the game's field plates; its list opens below it.
	internal sealed class Picker
	{
		public int Index;

		public TextMeshProUGUI Text;

		public RectTransform List;

		public readonly List<TextMeshProUGUI> Options = new List<TextMeshProUGUI>();

		public string[] Labels = new string[0];

		public void Set(int index)
		{
			Index = Mathf.Clamp(index, 0, Labels.Length - 1);
			Text.text = Labels[Index];
			for (int i = 0; i < Options.Count; i++)
			{
				Options[i].color = (i == Index) ? NewGameStyle.BUTTON_HOVER : NewGameStyle.START_WITH;
			}
		}

		public void Open(bool open)
		{
			if ((Object)(object)List != (Object)null)
			{
				List.gameObject.SetActive(open);
				if (open)
				{
					List.SetAsLastSibling();
				}
			}
		}
	}

	private const float ChoiceRow = 36f;

	private static Image FieldPlate(Panel p, RectTransform parent, string name, float x, float y, float w, float h)
	{
		Image image = NewGameUIElements.NewImage(parent, name + "_bg", x, y, w, h, null, NewGameStyle.DIFF_CHECKBOX_BG, raycast: true);
		Image image2 = NewGameUIElements.NewImage(parent, name + "_border", x, y, w, h, p.Frame.frame2Square, NewGameStyle.DIFF_CHECKBOX_BORDER);
		image2.type = Image.Type.Sliced;
		return image;
	}

	private static Picker Select(Panel p, string id, float x, float y, float width, string[] labels, int index)
	{
		Picker choice = new Picker
		{
			Labels = labels
		};
		p.Pickers[id] = choice;
		RectTransform rectTransform = NewGameUIElements.NewRect(p.Body, "bellun_probably_together_" + id, x, y, width, ChoiceRow);
		Image image = FieldPlate(p, rectTransform, "field", 0f, 0f, width, ChoiceRow);
		choice.Text = NewGameUIElements.NewText(p.Frame, rectTransform, "text", 12f, 0f, width - 44f, ChoiceRow, FontLoader.FontRole.Noto_Sans, 20f, NewGameStyle.START_WITH, TextAlignmentOptions.MidlineLeft, wrap: false);
		choice.Text.raycastTarget = false;
		// The game's "next" arrow, turned to point down.
		Image image2 = NewGameUIElements.NewImage(rectTransform, "arrow", width - 28f, 10f, 16f, 16f, p.Frame.arrowNextNormal, NewGameStyle.BULLET);
		image2.rectTransform.pivot = new Vector2(0.5f, 0.5f);
		image2.rectTransform.anchoredPosition += new Vector2(8f, -8f);
		image2.rectTransform.localEulerAngles = new Vector3(0f, 0f, -90f);
		Button button = image.gameObject.AddComponent<Button>();
		button.targetGraphic = image;
		button.onClick.AddListener(delegate
		{
			NewGameUIElements.PlayClick();
			choice.Open(!choice.List.gameObject.activeSelf);
		});
		choice.List = NewGameUIElements.NewRect(p.Body, "bellun_probably_together_" + id + "_list", x, y + ChoiceRow + 2f, width, (float)labels.Length * ChoiceRow);
		for (int i = 0; i < labels.Length; i++)
		{
			int pick = i;
			Image image3 = FieldPlate(p, choice.List, "option" + i, 0f, (float)i * ChoiceRow, width, ChoiceRow);
			TextMeshProUGUI textMeshProUGUI = NewGameUIElements.NewText(p.Frame, choice.List, "option" + i + "_text", 12f, (float)i * ChoiceRow, width - 24f, ChoiceRow, FontLoader.FontRole.Noto_Sans, 20f, NewGameStyle.START_WITH, TextAlignmentOptions.MidlineLeft, wrap: false);
			textMeshProUGUI.text = labels[i];
			textMeshProUGUI.raycastTarget = false;
			choice.Options.Add(textMeshProUGUI);
			Button button2 = image3.gameObject.AddComponent<Button>();
			button2.targetGraphic = image3;
			ColorBlock colors = button2.colors;
			colors.highlightedColor = new Color(1.6f, 1.6f, 1.6f, 1f);
			colors.colorMultiplier = 2f;
			button2.colors = colors;
			button2.onClick.AddListener(delegate
			{
				NewGameUIElements.PlayClick();
				choice.Set(pick);
				choice.Open(open: false);
			});
		}
		choice.Open(open: false);
		choice.Set(index);
		return choice;
	}

	internal static void OpenSetup(string password, int port, Action<string, int> onContinue)
	{
		Close(ref setup);
		Panel p = Open(SetupWindow, Lang.Tr("Host a shop"), delegate
		{
			SetupContinue(onContinue);
		});
		setup = p;
		// Read-only: the server listens on every address; this is the one LAN friends type in.
		string text = LanAddress();
		Label(p, "iplabel", 132f, Lang.Tr("IP Address"));
		TMP_InputField tMP_InputField = Input(p, "ip", Left, 168f, Width, text ?? Lang.Tr("(no local network address found)"), 64);
		tMP_InputField.readOnly = true;
		tMP_InputField.textComponent.color = NewGameStyle.DESCRIPTION;
		Label(p, "pwlabel", 240f, Lang.Tr("Password"));
		Label(p, "pwhint", 240f, Lang.Tr("Leave it empty and anyone with the address can join."), 18f, dim: true, 30f, wrap: false, Left + 150f, Width - 150f);
		Input(p, "password", Left, 276f, Width, password, 128, password: true);
		Label(p, "portlabel", 350f, Lang.Tr("Port"));
		Input(p, "port", Left, 386f, 200f, port.ToString(CultureInfo.InvariantCulture), 5);
		Label(p, "porthint", 386f, Lang.Tr("Port forward this port (TCP) on your router"), 18f, dim: true, 46f, wrap: false, Left + 224f, Width - 224f);
		p.Window.Show();
	}

	internal static void SetupContinue(Action<string, int> onContinue)
	{
		if (!SetupOpen)
		{
			return;
		}
		string arg = Text(setup, "password");
		if (!int.TryParse(Text(setup, "port").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) || result < 1024 || result > 65535)
		{
			Note(setup, Lang.Tr("The port must be a number from 1024 to 65535."));
			return;
		}
		if (!PortFree(result))
		{
			Note(setup, Lang.Trf("Port {0} is already in use on this PC.", result.ToString(CultureInfo.InvariantCulture)));
			return;
		}
		Note(setup, "");
		onContinue(arg, result);
	}

	internal sealed class Rules
	{
		public string Name = "";

		public int Players = 4;

		public bool OwnTrades = true;

		public bool SoloTrips;

		public double CustomersPerPlayer = 2.0;

		public int RentPercentPerPlayer = 50;
	}

	internal static void OpenRules(Rules r, Action<Rules> onContinue)
	{
		Close(ref rules);
		Panel p = Open(RulesWindow, Lang.Tr("New shop"), delegate
		{
			RulesContinue(onContinue);
		});
		rules = p;
		Label(p, "namelabel", 132f, Lang.Tr("Shop name"));
		Input(p, "name", Left, 168f, Width, r.Name, 40);
		Label(p, "maxlabel", 240f, Lang.Tr("Players"));
		Input(p, "max", Left, 276f, 120f, r.Players.ToString(CultureInfo.InvariantCulture), 1);
		Label(p, "maxhint", 276f, Lang.Tr("1 to 4, you included."), 18f, dim: true, 46f, wrap: false, Left + 144f, Width - 144f);
		Rule(p, "rule1", 350f);
		Checkbox(p, "own", 372f, Lang.Tr("Uniquely Qualified"), r.OwnTrades);
		Label(p, "ownhint", 406f, Lang.Tr("Every player has a storage bay, a trade and perks of their own."), 18f, dim: true, 28f, wrap: false, Left + 44f, Width - 44f);
		Checkbox(p, "solo", 450f, Lang.Tr("Solo Trips"), r.SoloTrips);
		Label(p, "solohint", 484f, Lang.Tr("Everyone goes out at night on their own: one trip per player each night."), 18f, dim: true, 28f, wrap: false, Left + 44f, Width - 44f);
		Rule(p, "rule2", 534f);
		Label(p, "custlabel", 556f, Lang.Tr("Extra customers a day for each added player"));
		Input(p, "custper", Left, 592f, 120f, r.CustomersPerPlayer.ToString("0.##", CultureInfo.InvariantCulture), 4);
		Label(p, "custhint", 592f, Lang.Tr("0 to 6."), 18f, dim: true, 46f, wrap: false, Left + 144f, Width - 144f);
		Label(p, "rentlabel", 664f, Lang.Tr("Rent increase for each added player (%)"));
		Input(p, "rentper", Left, 700f, 120f, r.RentPercentPerPlayer.ToString(CultureInfo.InvariantCulture), 3);
		Label(p, "renthint", 700f, Lang.Tr("0 to 500."), 18f, dim: true, 46f, wrap: false, Left + 144f, Width - 144f);
		p.Window.Show();
	}

	internal static void RulesContinue(Action<Rules> onContinue)
	{
		if (!RulesOpen)
		{
			return;
		}
		Rules rules = new Rules
		{
			Name = Text(HostPanels.rules, "name").Trim(),
			OwnTrades = HostPanels.rules.Checks["own"].On,
			SoloTrips = HostPanels.rules.Checks["solo"].On
		};
		if (rules.Name.Length == 0)
		{
			Note(HostPanels.rules, Lang.Tr("Give the shop a name."));
			return;
		}
		if (!int.TryParse(Text(HostPanels.rules, "max").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out rules.Players) || rules.Players < 1 || rules.Players > 4)
		{
			Note(HostPanels.rules, Lang.Tr("Players must be 1 to 4."));
			return;
		}
		if (!double.TryParse(Text(HostPanels.rules, "custper").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out rules.CustomersPerPlayer) || rules.CustomersPerPlayer < 0.0 || rules.CustomersPerPlayer > 6.0)
		{
			Note(HostPanels.rules, Lang.Tr("Extra customers per player must be a number from 0 to 6."));
			return;
		}
		if (!int.TryParse(Text(HostPanels.rules, "rentper").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out rules.RentPercentPerPlayer) || rules.RentPercentPerPlayer < 0 || rules.RentPercentPerPlayer > 500)
		{
			Note(HostPanels.rules, Lang.Tr("The rent increase per player must be a whole number from 0 to 500."));
			return;
		}
		Note(HostPanels.rules, "");
		onContinue(rules);
	}

	internal static void RulesNote(string text)
	{
		Note(rules, text);
	}

	internal sealed class VersusRules
	{
		public string Name = "";

		public int Players = 4;

		public int Days = 14;

		public int BedSeconds = 120;

		public int MinDayMinutes = 5;

		/// One of VictoryModes: how the run is won.
		public string Mode = "buyout";
	}

	/// The ways a versus run is won, in the order the select shows them.
	internal static readonly string[] VictoryModes = new string[2] { "buyout", "days" };

	private static string[] VictoryLabels => new string[2]
	{
		Lang.Tr("Buyout race: the first shop owned outright"),
		Lang.Tr("Best score on the last day")
	};

	/// A versus run: every player runs a shop of their own; the richest after the last day wins.
	internal static void OpenVersus(VersusRules r, Action<VersusRules> onContinue)
	{
		Close(ref versus);
		Panel p = Open(VersusWindow, Lang.Tr("New Rival Shops run"), delegate
		{
			VersusContinue(onContinue);
		});
		versus = p;
		Label(p, "about", 112f, Lang.Tr("Every player runs a shop of their own and races the others."), 18f, dim: true, 28f, wrap: false);
		Label(p, "namelabel", 160f, Lang.Tr("Run name"));
		Input(p, "name", Left, 196f, Width, r.Name, 40);
		Label(p, "maxlabel", 268f, Lang.Tr("Players"));
		Input(p, "max", Left, 304f, 120f, r.Players.ToString(CultureInfo.InvariantCulture), 1);
		Label(p, "maxhint", 304f, Lang.Tr("1 to 4, you included."), 18f, dim: true, 46f, wrap: false, Left + 144f, Width - 144f);
		Rule(p, "rule1", 378f);
		Label(p, "victorylabel", 392f, Lang.Tr("Victory"));
		Label(p, "victoryhint", 428f, Lang.Tr("A buyout is settled at that day's bedtime; the last day ends any run."), 18f, dim: true, 36f, wrap: false, Left + 584f, Width - 584f);
		Select(p, "victory", Left, 428f, 560f, VictoryLabels, Math.Max(0, Array.IndexOf(VictoryModes, r.Mode)));
		Label(p, "dayslabel", 470f, Lang.Tr("Last day"));
		Input(p, "days", Left, 506f, 120f, r.Days.ToString(CultureInfo.InvariantCulture), 3);
		Label(p, "dayshint", 506f, Lang.Tr("1 to 365. The run ends at that day's bedtime at the latest."), 18f, dim: true, 46f, wrap: false, Left + 144f, Width - 144f);
		Label(p, "bedlabel", 578f, Lang.Tr("Bedtime timer (seconds)"), 22f, dim: false, 30f, wrap: false, Left, 540f);
		Input(p, "bed", Left, 614f, 120f, r.BedSeconds.ToString(CultureInfo.InvariantCulture), 3);
		Label(p, "bedhint", 614f, Lang.Tr("5 to 600, from the first shop in bed."), 18f, dim: true, 46f, wrap: false, Left + 144f, 396f);
		Label(p, "mindaylabel", 578f, Lang.Tr("Shortest day (minutes)"), 22f, dim: false, 30f, wrap: false, Left + 560f, 414f);
		Input(p, "minday", Left + 560f, 614f, 120f, r.MinDayMinutes.ToString(CultureInfo.InvariantCulture), 2);
		Label(p, "mindayhint", 614f, Lang.Tr("0 to 60, from the morning."), 18f, dim: true, 46f, wrap: false, Left + 704f, 270f);
		Label(p, "nexthint", 700f, Lang.Tr("Next: your own trade, perks and the difficulty everyone plays on."), 18f, dim: true, 28f, wrap: false);
		p.Window.Show();
	}

	internal static void VersusContinue(Action<VersusRules> onContinue)
	{
		if (!VersusOpen)
		{
			return;
		}
		VersusRules versusRules = new VersusRules
		{
			Name = Text(versus, "name").Trim(),
			Mode = versus.Pickers.TryGetValue("victory", out var value) ? VictoryModes[value.Index] : "buyout"
		};
		if (versusRules.Name.Length == 0)
		{
			Note(versus, Lang.Tr("Give the run a name."));
			return;
		}
		if (!int.TryParse(Text(versus, "max").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out versusRules.Players) || versusRules.Players < 1 || versusRules.Players > 4)
		{
			Note(versus, Lang.Tr("Players must be 1 to 4."));
			return;
		}
		if (!int.TryParse(Text(versus, "days").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out versusRules.Days) || versusRules.Days < 1 || versusRules.Days > 365)
		{
			Note(versus, Lang.Tr("Days must be a whole number from 1 to 365."));
			return;
		}
		if (!int.TryParse(Text(versus, "bed").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out versusRules.BedSeconds) || versusRules.BedSeconds < 5 || versusRules.BedSeconds > 600)
		{
			Note(versus, Lang.Tr("The bedtime timer must be a whole number of seconds from 5 to 600."));
			return;
		}
		if (!int.TryParse(Text(versus, "minday").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out versusRules.MinDayMinutes) || versusRules.MinDayMinutes < 0 || versusRules.MinDayMinutes > 60)
		{
			Note(versus, Lang.Tr("The shortest day must be a whole number of minutes from 0 to 60."));
			return;
		}
		Note(versus, "");
		onContinue(versusRules);
	}

	internal static void VersusNote(string text)
	{
		Note(versus, text);
	}

	internal static void CloseVersus()
	{
		Close(ref versus);
	}

	private static void Close(ref Panel p)
	{
		Panel panel = p;
		p = null;
		try
		{
			if (panel != null && panel.Window != null && panel.Window.IsAlive)
			{
				panel.Window.Close();
			}
		}
		catch
		{
		}
	}

	internal static void CloseSetup()
	{
		Close(ref setup);
	}

	internal static void CloseRules()
	{
		Close(ref rules);
	}

	internal static void SetField(string id, string value)
	{
		foreach (Panel item in new Panel[3] { setup, rules, versus })
		{
			if (item != null && item.Inputs.TryGetValue(id, out var value2) && (Object)(object)value2 != (Object)null)
			{
				value2.text = value;
			}
		}
	}
}
