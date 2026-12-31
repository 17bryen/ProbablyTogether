using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyTogether.Systems;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Components;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ProbablyTogether.UI;

/// Versus: the parcel courier's window at the sender's counter, built from the game's own Joe Wild network prefab as the
/// requests' window is. All the goods laid out go in the parcel at their market value, as far as it holds them. The left
/// card shows them, the same goods in one slot with their count; the right card sets the price and the number of the one
/// selected; the info panel shows the fee and the button to send. Closing it without sending leaves the courier waiting
/// at the counter with his question.
internal static class VersusParcelWindow
{
	/// Goods that are the same to a buyer, priced together.
	private sealed class Kind
	{
		public readonly List<GameItem> Items = new List<GameItem>();

		/// The asking price of one piece; 0 while the box holds none.
		public int Price;

		public int Picked => Items.Count(picks.Contains);
	}

	private sealed class SlotView
	{
		public Kind Kind;

		public Image Border;

		public Image Icon;

		public TextMeshProUGUI Price;

		public TextMeshProUGUI Count;

		public GameObject CountPlate;
	}

	/// The right card: the selected kind.
	private sealed class PanelView
	{
		public GameObject Root;

		public TextMeshProUGUI Nothing;

		public Kind Kind;

		public Image Icon;

		public TextMeshProUGUI Name;

		public TextMeshProUGUI Worth;

		public TMP_InputField Price;

		public TextMeshProUGUI Going;

		public readonly List<TextMeshProUGUI> Quick = new List<TextMeshProUGUI>();
	}

	internal const string WindowId = "bellun_probably_together_parcel";

	private const int MaxShown = 12;

	/// The price buttons, in percent over or under its market value.
	internal static readonly int[] QuickPercents = new int[9] { -25, -20, -15, -10, 0, 10, 15, 20, 25 };

	private static CustomUIWindow window;

	private static WildNetworkFrame frame;

	private static readonly List<SlotView> slots = new List<SlotView>();

	private static PanelView panel;

	private static Kind selected;

	private static readonly List<Kind> kinds = new List<Kind>();

	private static readonly Dictionary<string, Kind> byId = new Dictionary<string, Kind>(StringComparer.Ordinal);

	private static readonly List<GameItem> picks = new List<GameItem>();

	private static string parcelId;

	private static string recipient = "";

	private static string hoveredId;

	private static bool sent;

	internal static int Opened;

	internal static bool IsOpen => window != null && window.IsAlive && window.IsVisible;

	internal static string Parcel => parcelId;

	internal static IReadOnlyList<GameItem> Picks => picks;

	/// How many slots the goods take (for bots).
	internal static int Kinds => kinds.Count;

	private static Kind KindOf(GameItem item)
	{
		return kinds.FirstOrDefault((Kind k) => k.Items.Contains(item));
	}

	internal static int PriceOf(GameItem item)
	{
		return KindOf(item)?.Price ?? 0;
	}

	/// How many pieces the item's slot counts (for bots).
	internal static int CountOf(GameItem item)
	{
		return KindOf(item)?.Items.Count ?? 0;
	}

	internal static int Total => picks.Sum(PriceOf);

	internal static int Fee => VersusParcels.Fee(Total);

	internal static void Open(string id, string to)
	{
		if (IsOpen)
		{
			Refresh();
			return;
		}
		CustomUIManager instance = CustomUIManager.Instance;
		if ((Object)(object)instance == (Object)null || (Object)(object)instance.networkUIPrefab == (Object)null || Game.Store == null)
		{
			Log.Warn("versus: the parcel window has no network prefab or shop to open on");
			return;
		}
		try
		{
			parcelId = id;
			recipient = to ?? "";
			sent = false;
			picks.Clear();
			kinds.Clear();
			hoveredId = null;
			window = instance.CreateWindow(WindowId, null, "rear", instance.networkUIPrefab).OnClose(OnClosed).GetWindow();
			frame = ((window.root != null) ? window.root.GetComponent<WildNetworkFrame>() : null);
			if ((Object)(object)frame == (Object)null)
			{
				window.Close();
				window = null;
				Log.Warn("versus: the network prefab has no frame");
				return;
			}
			window.SetTitle(Lang.Tr("Parcel service"));
			frame.useButton.onClick.RemoveAllListeners();
			frame.useButton.onClick.AddListener(OnSend);
			BuildTabs();
			Build();
			window.Show();
			Opened++;
			Log.Info("versus: the parcel window is open for " + id + " to " + recipient + " (" + slots.Count + " piece(s) on our counter)");
		}
		catch (Exception ex)
		{
			Log.Error("versus: the parcel window did not open: " + ex);
			Close();
		}
	}

	internal static void Close()
	{
		try
		{
			if (window != null && window.IsAlive)
			{
				window.Close();
				return;
			}
		}
		catch
		{
		}
		OnClosed();
	}

	private static void OnClosed()
	{
		string text = parcelId;
		bool flag = sent;
		window = null;
		frame = null;
		slots.Clear();
		byId.Clear();
		panel = null;
		selected = null;
		parcelId = null;
		if ((Object)(object)EmporiumAudioPlayer.Instance != (Object)null)
		{
			EmporiumAudioPlayer.Instance.audioButton1.Play();
		}
		if (!flag && text != null)
		{
			VersusParcels.AskAgain(text);
		}
	}

	internal static void Refresh()
	{
		if (!IsOpen)
		{
			return;
		}
		try
		{
			foreach (SlotView slot in slots)
			{
				RefreshSlot(slot);
			}
			ShowInfo();
			RefreshStats();
		}
		catch (Exception e)
		{
			UiErrors.Report("parcel window", e);
		}
	}

	// ---- What a bot sets, as the window's buttons do

	/// Puts a piece in the parcel or takes it out.
	internal static void Toggle(GameItem item)
	{
		if (item == null)
		{
			return;
		}
		if (picks.Contains(item))
		{
			picks.Remove(item);
		}
		else if (picks.Count < VersusParcels.MaxItems)
		{
			picks.Add(item);
		}
		Refresh();
	}

	/// A click on the item's slot.
	internal static void Select(GameItem item)
	{
		selected = KindOf(item) ?? selected;
		Refresh();
	}

	/// What the price box of the item's kind is given.
	internal static void SetPrice(GameItem item, string text)
	{
		SetPrice(KindOf(item), text);
	}

	/// A price button of the item's kind.
	internal static void QuickPrice(GameItem item, int percent)
	{
		QuickPrice(KindOf(item), percent);
	}

	private static void QuickPrice(Kind kind, int percent)
	{
		if (kind != null)
		{
			kind.Price = QuickPriceOf(kind, percent);
			Refresh();
		}
	}

	private static int QuickPriceOf(Kind kind, int percent)
	{
		double num = (double)VersusParcels.ValueOf(kind.Items[0]) * (double)(100 + percent) / 100.0;
		return Mathf.Clamp((int)Math.Round(num, MidpointRounding.AwayFromZero), VersusParcels.MinPrice, VersusParcels.MaxPrice);
	}

	private static void SetPrice(Kind kind, string text)
	{
		if (kind != null)
		{
			kind.Price = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? Mathf.Clamp(value, 0, VersusParcels.MaxPrice) : 0;
			Refresh();
		}
	}

	/// The Send button: null when the courier took the parcel.
	internal static string Confirm()
	{
		string text = VersusParcels.HandOver(parcelId, picks.Select((GameItem i) => new KeyValuePair<GameItem, int>(i, PriceOf(i))).ToList());
		if (text != null)
		{
			Refresh();
			return text;
		}
		sent = true;
		if ((Object)(object)EmporiumAudioPlayer.Instance != (Object)null)
		{
			EmporiumAudioPlayer.Instance.PlayRegister();
		}
		Close();
		return null;
	}

	private static void OnSend()
	{
		if (picks.Count > 0)
		{
			Confirm();
		}
	}

	// ---- Tabs: the rival the parcel goes to

	private static void BuildTabs()
	{
		Clear(frame.tabBar);
		RectTransform rectTransform = NewRect(frame.tabBar, "tab_0", 0f, 0f, 256f, 42f);
		Image image = rectTransform.gameObject.AddComponent<Image>();
		WildNetworkUI.ApplySprite(image, frame.tabActive, Color.white);
		image.raycastTarget = false;
		TextMeshProUGUI textMeshProUGUI = NewText(rectTransform, "label", 0f, 0f, 256f, 42f, FontLoader.FontRole.Lubrifont, 22f, WildNetworkStyle.TAB_TEXT, TextAlignmentOptions.Center, wrap: false);
		textMeshProUGUI.fontStyle = FontStyles.UpperCase;
		textMeshProUGUI.text = Lang.Trf("To {0}", Kit.Plain(recipient));
		WildNetworkUI.AutoSize(textMeshProUGUI, 12f);
	}

	// ---- The grid

	private static void Build()
	{
		Clear(frame.gridContent);
		slots.Clear();
		byId.Clear();
		kinds.Clear();
		foreach (IGrouping<string, GameItem> item in VersusParcels.CounterGoods().GroupBy(VersusParcels.KindKey).Take(MaxShown))
		{
			Kind kind = new Kind
			{
				Price = VersusParcels.ValueOf(item.First())
			};
			kind.Items.AddRange(item);
			kinds.Add(kind);
		}
		picks.Clear();
		picks.AddRange(kinds.SelectMany((Kind k) => k.Items).Take(VersusParcels.MaxItems));
		selected = kinds.FirstOrDefault();
		float num = BuildGoods(0f, 0f);
		num = Mathf.Max(num, BuildPanel(378f, 0f));
		frame.gridContent.sizeDelta = new Vector2(frame.gridContent.sizeDelta.x, Mathf.Max(0f, num));
		if ((Object)(object)frame.scroll != (Object)null)
		{
			frame.scroll.verticalNormalizedPosition = 1f;
		}
		ShowInfo();
		RefreshStats();
	}

	private static RectTransform Card(string name, string title, float x, float y, float width, float height)
	{
		RectTransform rectTransform = NewRect(frame.gridContent, "card_" + name, x, y, width, height);
		NewImage(rectTransform, "frame", 0f, 0f, width, height, frame.cardPlate, Color.white);
		NewImage(rectTransform, "header", 0f, 0f, width, 42f, frame.cardHeaderPlate, Color.white);
		TextMeshProUGUI textMeshProUGUI = NewText(rectTransform, "title", 0f, 0f, width, 42f, FontLoader.FontRole.Lubrifont, 24f, WildNetworkStyle.CARD_TITLE, TextAlignmentOptions.Center, wrap: false);
		textMeshProUGUI.fontStyle = FontStyles.UpperCase;
		textMeshProUGUI.text = title;
		WildNetworkUI.AutoSize(textMeshProUGUI, 12f);
		return rectTransform;
	}

	private static float BuildGoods(float x, float y)
	{
		int num = Math.Max(1, (kinds.Count + 2) / 3);
		float num2 = WildNetworkStyle.CardHeight(num);
		RectTransform parent = Card("goods", Lang.Tr("On your counter"), x, y, 362f, num2);
		for (int i = 0; i < num * 3; i++)
		{
			float x2 = 31f + (float)(i % 3) * 108f;
			float y2 = 74f + (float)(i / 3) * 116f;
			if (i < kinds.Count)
			{
				BuildSlot(parent, kinds[i], "g" + i.ToString(CultureInfo.InvariantCulture), x2, y2);
			}
			else
			{
				BuildEmptySlot(parent, x2, y2);
			}
		}
		return num2;
	}

	private static void BuildEmptySlot(RectTransform parent, float x, float y)
	{
		RectTransform rectTransform = NewRect(parent, "slot_empty", x, y, 84f, 84f);
		NewImage(rectTransform, "frame", 0f, 0f, 84f, 84f, frame.slotFrame, Color.white);
		NewImage(rectTransform, "inset", 4f, 4f, 76f, 76f, frame.slotInset, Color.white);
		CanvasGroup canvasGroup = rectTransform.gameObject.AddComponent<CanvasGroup>();
		canvasGroup.alpha = WildNetworkStyle.SLOT_EMPTY_ALPHA.a;
		canvasGroup.blocksRaycasts = false;
		canvasGroup.interactable = false;
	}

	private static void BuildSlot(RectTransform parent, Kind kind, string id, float x, float y)
	{
		byId[id] = kind;
		RectTransform rectTransform = NewRect(parent, "slot_" + id, x, y, 84f, 84f);
		NewImage(rectTransform, "frame", 0f, 0f, 84f, 84f, frame.slotFrame, Color.white).raycastTarget = true;
		NewImage(rectTransform, "icon_bg", 6f, 6f, 72f, 72f, null, WildNetworkStyle.SLOT_ICON_BG);
		Image image = NewImage(rectTransform, "icon", 10f, 10f, 64f, 64f, VersusRequests.KindOf(kind.Items[0].identifier)?.Icon, Color.white);
		image.preserveAspect = true;
		NewImage(rectTransform, "inset", 4f, 4f, 76f, 76f, frame.slotInset, Color.white);
		Image border = NewImage(rectTransform, "border", 0f, 0f, 84f, 84f, frame.slotBorderNormal, Color.white);
		RectTransform rectTransform2 = NewRect(rectTransform, "price", 14f, 72f, 56f, 22f);
		Image image2 = rectTransform2.gameObject.AddComponent<Image>();
		WildNetworkUI.ApplySprite(image2, frame.priceTagNormal, Color.white);
		image2.raycastTarget = false;
		TextMeshProUGUI textMeshProUGUI = NewText(rectTransform2, "value", 0f, 0f, 56f, 22f, FontLoader.FontRole.Noto_Sans, 20f, WildNetworkStyle.PRICE_TAG_NORMAL_TEXT, TextAlignmentOptions.Center, wrap: false);
		Stretch(textMeshProUGUI.rectTransform);
		Image image3 = NewImage(rectTransform, "count_plate", 40f, 6f, 38f, 22f, null, WildNetworkStyle.WithAlpha(WildNetworkStyle.SLOT_ICON_BG, 0.85f));
		TextMeshProUGUI textMeshProUGUI2 = NewText(image3.transform, "count", 0f, 0f, 38f, 22f, FontLoader.FontRole.Noto_Sans, 18f, WildNetworkStyle.INFO_STAT_VALUE, TextAlignmentOptions.Center, wrap: false);
		textMeshProUGUI2.fontStyle = FontStyles.Bold;
		WildNetworkSlot wildNetworkSlot = rectTransform.gameObject.AddComponent<WildNetworkSlot>();
		wildNetworkSlot.id = id;
		wildNetworkSlot.onClick = OnSlotClicked;
		wildNetworkSlot.onHover = OnSlotHover;
		SlotView slotView = new SlotView
		{
			Kind = kind,
			Border = border,
			Icon = image,
			Price = textMeshProUGUI,
			Count = textMeshProUGUI2,
			CountPlate = image3.gameObject
		};
		slots.Add(slotView);
		RefreshSlot(slotView);
	}

	private static void RefreshSlot(SlotView view)
	{
		if (view == null || (Object)(object)view.Border == (Object)null)
		{
			return;
		}
		int picked = view.Kind.Picked;
		int count = view.Kind.Items.Count;
		bool flag2 = view.Kind == selected || (hoveredId != null && byId.TryGetValue(hoveredId, out var value) && value == view.Kind);
		view.Border.sprite = (flag2 ? frame.slotBorderHover : frame.slotBorderNormal);
		view.Price.text = view.Kind.Price.ToString(CultureInfo.InvariantCulture);
		view.Count.text = (picked < count) ? (picked.ToString(CultureInfo.InvariantCulture) + "/" + count.ToString(CultureInfo.InvariantCulture)) : ("x" + count.ToString(CultureInfo.InvariantCulture));
		// Goods left out of the parcel are dimmed.
		view.Icon.color = WildNetworkStyle.WithAlpha(Color.white, (picked > 0) ? 1f : 0.3f);
		view.CountPlate.SetActive(count > 1);
	}

	private static void OnSlotHover(string id, bool entering)
	{
		if (entering)
		{
			hoveredId = id;
		}
		else if (hoveredId == id)
		{
			hoveredId = null;
		}
		foreach (SlotView slot in slots)
		{
			RefreshSlot(slot);
		}
	}

	private static void OnSlotClicked(string id)
	{
		if ((Object)(object)EmporiumAudioPlayer.Instance != (Object)null)
		{
			EmporiumAudioPlayer.Instance.audioLampClick.Play();
		}
		if (byId.TryGetValue(id, out var value))
		{
			selected = value;
			Refresh();
		}
	}

	private static void AddOne(Kind kind)
	{
		GameItem gameItem = kind?.Items.FirstOrDefault((GameItem i) => !picks.Contains(i));
		if (gameItem != null && picks.Count < VersusParcels.MaxItems)
		{
			picks.Add(gameItem);
		}
		Refresh();
	}

	private static void RemoveOne(Kind kind)
	{
		if (kind != null)
		{
			picks.Remove(picks.LastOrDefault(kind.Items.Contains));
			Refresh();
		}
	}

	/// The selected kind: its price for one, typed or by a button that shows what it comes to, and how many go.
	private static float BuildPanel(float x, float y)
	{
		RectTransform parent = Card("price", Lang.Tr("Asking price"), x, y, 740f, 396f);
		PanelView view = new PanelView
		{
			Nothing = NewText(parent, "nothing", 30f, 62f, 680f, 44f, FontLoader.FontRole.Noto_Sans, 20f, WildNetworkStyle.INFO_DESC, TextAlignmentOptions.MidlineLeft, wrap: false)
		};
		view.Nothing.text = Lang.Tr("Nothing laid out.");
		RectTransform rectTransform = NewRect(parent, "selected", 30f, 64f, 680f, 310f);
		view.Root = rectTransform.gameObject;
		NewImage(rectTransform, "icon_frame", 0f, 0f, 84f, 84f, frame.slotFrame, Color.white);
		NewImage(rectTransform, "icon_bg", 6f, 6f, 72f, 72f, null, WildNetworkStyle.SLOT_ICON_BG);
		view.Icon = NewImage(rectTransform, "icon", 10f, 10f, 64f, 64f, null, Color.white);
		view.Icon.preserveAspect = true;
		view.Name = NewText(rectTransform, "name", 104f, 6f, 576f, 40f, FontLoader.FontRole.Noto_Sans, 26f, WildNetworkStyle.INFO_STAT_VALUE, TextAlignmentOptions.MidlineLeft, wrap: false);
		WildNetworkUI.AutoSize(view.Name, 14f);
		view.Worth = NewText(rectTransform, "worth", 104f, 46f, 576f, 30f, FontLoader.FontRole.Noto_Sans, 20f, WildNetworkStyle.INFO_SUBTITLE, TextAlignmentOptions.MidlineLeft, wrap: false);
		NewText(rectTransform, "price_label", 0f, 108f, 300f, 28f, FontLoader.FontRole.Noto_Sans, 18f, WildNetworkStyle.INFO_DESC, TextAlignmentOptions.MidlineLeft, wrap: false).text = Lang.Tr("Price for one");
		view.Price = NewInput(rectTransform, "price", 0f, 140f, 300f, 56f);
		view.Price.onValueChanged.AddListener(delegate(string v)
		{
			SetPrice(view.Kind, v);
		});
		NewText(rectTransform, "going_label", 392f, 108f, 288f, 28f, FontLoader.FontRole.Noto_Sans, 18f, WildNetworkStyle.INFO_DESC, TextAlignmentOptions.Center, wrap: false).text = Lang.Tr("In the parcel");
		SmallButton(rectTransform, "less", 392f, 140f, 56f, 56f, 32f, "-", delegate
		{
			RemoveOne(view.Kind);
		});
		view.Going = NewText(rectTransform, "going", 448f, 140f, 176f, 56f, FontLoader.FontRole.Noto_Sans, 22f, WildNetworkStyle.INFO_STAT_VALUE, TextAlignmentOptions.Center, wrap: false);
		SmallButton(rectTransform, "more", 624f, 140f, 56f, 56f, 32f, "+", delegate
		{
			AddOne(view.Kind);
		});
		for (int i = 0; i < QuickPercents.Length; i++)
		{
			int percent = QuickPercents[i];
			view.Quick.Add(SmallButton(rectTransform, "quick" + i.ToString(CultureInfo.InvariantCulture), (float)i * 76f, 232f, 72f, 70f, 22f, "", delegate
			{
				QuickPrice(view.Kind, percent);
			}));
		}
		panel = view;
		return 396f;
	}

	private static void RefreshPanel()
	{
		bool moved = panel.Kind != selected;
		Kind kind = selected;
		panel.Kind = kind;
		panel.Root.SetActive(kind != null);
		panel.Nothing.gameObject.SetActive(kind == null);
		if (kind == null)
		{
			return;
		}
		GameItem gameItem = kind.Items[0];
		if (moved)
		{
			WildNetworkUI.ApplySprite(panel.Icon, VersusRequests.KindOf(gameItem.identifier)?.Icon, Color.white);
		}
		panel.Name.text = gameItem.GetDisplayName();
		panel.Worth.text = Lang.Trf("Market value {0}", VersusParcels.ValueOf(gameItem).ToString(CultureInfo.InvariantCulture));
		panel.Going.text = Lang.Trf("{0} of {1}", kind.Picked.ToString(CultureInfo.InvariantCulture), kind.Items.Count.ToString(CultureInfo.InvariantCulture));
		for (int i = 0; i < panel.Quick.Count; i++)
		{
			int percent = QuickPercents[i];
			int price = QuickPriceOf(kind, percent);
			string label = (percent == 0) ? Lang.Tr("Base") : (((percent > 0) ? "+" : "") + percent.ToString(CultureInfo.InvariantCulture) + "%");
			panel.Quick[i].text = label + "\n<size=80%>" + price.ToString(CultureInfo.InvariantCulture) + "</size>";
			panel.Quick[i].color = (kind.Price == price) ? WildNetworkStyle.INFO_COOLDOWN : WildNetworkStyle.CARD_TITLE;
		}
		// What is being typed stays as typed.
		if (moved || !panel.Price.isFocused)
		{
			panel.Price.SetTextWithoutNotify((kind.Price > 0) ? kind.Price.ToString(CultureInfo.InvariantCulture) : "");
		}
	}

	private static TextMeshProUGUI SmallButton(RectTransform parent, string name, float x, float y, float width, float height, float size, string label, Action onClick)
	{
		RectTransform rectTransform = NewRect(parent, name, x, y, width, height);
		Image image = NewImage(rectTransform, "frame", 0f, 0f, width, height, frame.slotFrame, Color.white);
		image.raycastTarget = true;
		NewImage(rectTransform, "inset", 3f, 3f, width - 6f, height - 6f, frame.slotInset, Color.white);
		Button button = rectTransform.gameObject.AddComponent<Button>();
		button.targetGraphic = image;
		ColorBlock colors = button.colors;
		colors.highlightedColor = new Color(1.4f, 1.4f, 1.2f, 1f);
		colors.colorMultiplier = 1.5f;
		button.colors = colors;
		button.onClick.AddListener(delegate
		{
			if ((Object)(object)EmporiumAudioPlayer.Instance != (Object)null)
			{
				EmporiumAudioPlayer.Instance.audioLampClick.Play();
			}
			onClick();
		});
		TextMeshProUGUI textMeshProUGUI = NewText(rectTransform, "label", 0f, 0f, width, height, FontLoader.FontRole.Lubrifont, size, WildNetworkStyle.CARD_TITLE, TextAlignmentOptions.Center, wrap: false);
		textMeshProUGUI.text = label;
		return textMeshProUGUI;
	}

	/// The game's own input field on a bordered plate, digits only, as the requests' window makes its search box.
	private static TMP_InputField NewInput(Transform parent, string name, float x, float y, float width, float height)
	{
		GameObject gameObject = new GameObject(name, typeof(RectTransform));
		gameObject.SetActive(false);
		gameObject.transform.SetParent(parent, false);
		WildNetworkUI.SetRect(gameObject.transform as RectTransform, x, y, width, height);
		Image image = gameObject.AddComponent<Image>();
		WildNetworkUI.ApplySprite(image, ((Object)(object)frame.frame2Square != (Object)null) ? frame.frame2Square : frame.slotFrame, WildNetworkStyle.BUTTON_BORDER_COLOR);
		image.raycastTarget = true;
		NewImage(gameObject.transform, "fill", 2f, 2f, width - 4f, height - 4f, null, WildNetworkStyle.SLOT_ICON_BG);
		RectTransform rectTransform = NewRect(gameObject.transform, "TextArea", 12f, 0f, width - 24f, height);
		rectTransform.gameObject.AddComponent<RectMask2D>();
		TextMeshProUGUI textMeshProUGUI = NewText(rectTransform, "Placeholder", 0f, 0f, width - 24f, height, FontLoader.FontRole.Noto_Sans, 20f, WildNetworkStyle.INFO_SUBTITLE, TextAlignmentOptions.MidlineLeft, wrap: false);
		textMeshProUGUI.text = Lang.Tr("Price");
		TextMeshProUGUI textMeshProUGUI2 = NewText(rectTransform, "Text", 0f, 0f, width - 24f, height, FontLoader.FontRole.Noto_Sans, 20f, WildNetworkStyle.INFO_STAT_VALUE, TextAlignmentOptions.MidlineLeft, wrap: false);
		TMP_InputField tMP_InputField = gameObject.AddComponent<TMP_InputField>();
		tMP_InputField.targetGraphic = image;
		tMP_InputField.textViewport = rectTransform;
		tMP_InputField.textComponent = textMeshProUGUI2;
		tMP_InputField.placeholder = textMeshProUGUI;
		tMP_InputField.fontAsset = textMeshProUGUI2.font;
		tMP_InputField.pointSize = 20f;
		tMP_InputField.lineType = TMP_InputField.LineType.SingleLine;
		tMP_InputField.characterLimit = VersusParcels.MaxPrice.ToString(CultureInfo.InvariantCulture).Length;
		tMP_InputField.onValidateInput = (string _, int _, char c) => (c >= '0' && c <= '9') ? c : '\0';
		tMP_InputField.onFocusSelectAll = true;
		tMP_InputField.customCaretColor = true;
		tMP_InputField.caretColor = WildNetworkStyle.INFO_STAT_VALUE;
		tMP_InputField.selectionColor = WildNetworkStyle.WithAlpha(WildNetworkStyle.INFO_COOLDOWN, 0.35f);
		tMP_InputField.transition = Selectable.Transition.None;
		gameObject.AddComponent<TMPInputFieldLocalizer>().fontRole = FontLoader.FontRole.Noto_Sans;
		gameObject.SetActive(true);
		return tMP_InputField;
	}

	// ---- Info panel

	private static string Refusal()
	{
		if (picks.Count == 0)
		{
			return (slots.Count == 0) ? Lang.Tr("Nothing here can go. Close this, lay out your goods, and tell the courier.") : Lang.Tr("Pick the goods that go.");
		}
		GameItem gameItem = picks.FirstOrDefault((GameItem i) => PriceOf(i) < VersusParcels.MinPrice);
		if (gameItem != null)
		{
			return Lang.Trf("Type an asking price for {0}.", gameItem.GetDisplayName());
		}
		PlayerStore store = Game.Store;
		if (store == null || store.playerCash < Fee)
		{
			return Lang.Trf("The courier's cut is {0}; you have {1}.", Fee.ToString(CultureInfo.InvariantCulture), (store?.playerCash ?? 0).ToString(CultureInfo.InvariantCulture));
		}
		return null;
	}

	private static void ShowInfo()
	{
		RefreshPanel();
		frame.infoTitle.text = Lang.Trf("Parcel for {0}", Kit.Plain(recipient));
		frame.infoSubtitle.text = Lang.Trf("{0} of {1} pieces, asking {2} in all", picks.Count.ToString(CultureInfo.InvariantCulture), VersusParcels.MaxItems.ToString(CultureInfo.InvariantCulture), Total.ToString(CultureInfo.InvariantCulture));
		frame.infoDescription.text = Lang.Trf("Everything you laid out goes at its market value, up to {1} pieces. Click an item to change its price or leave some out. {0}'s courier offers them at their next opening, as labelled; you are paid for what they buy, and the rest is back on your counter the day after. Stolen goods stay hot. Close this to change your goods; the courier waits.", Kit.Plain(recipient), VersusParcels.MaxItems.ToString(CultureInfo.InvariantCulture));
		string text = Refusal();
		Line(frame.infoCooldown, Lang.Trf("Courier's cut: {0} ({1}% of the asking total, at least {2})", Fee.ToString(CultureInfo.InvariantCulture), VersusParcels.FeePercent.ToString(CultureInfo.InvariantCulture), VersusParcels.MinFee.ToString(CultureInfo.InvariantCulture)), WildNetworkStyle.INFO_COOLDOWN);
		Line(frame.infoMessage, text ?? "", WildNetworkStyle.INFO_WARNING);
		frame.useButton.gameObject.SetActive(true);
		bool flag = text == null;
		frame.useButton.interactable = flag;
		frame.useLabel.text = Lang.Tr("Send");
		frame.usePrice.text = LocHelper.GetLocalizedUI("network_ui_cost", Fee);
		frame.useInnerBorder.color = (flag ? WildNetworkStyle.BUTTON_INNER : WildNetworkStyle.BUTTON_INNER_UNAVAILABLE);
		frame.useLabel.color = (flag ? WildNetworkStyle.BUTTON_TEXT : WildNetworkStyle.WithAlpha(WildNetworkStyle.BUTTON_TEXT, 0.3f));
		frame.usePrice.color = (flag ? WildNetworkStyle.BUTTON_TEXT : WildNetworkStyle.BUTTON_TEXT_UNAVAILABLE);
	}

	private static void Line(TextMeshProUGUI text, string value, Color color)
	{
		if ((Object)(object)text != (Object)null)
		{
			text.text = value;
			text.color = color;
			text.gameObject.SetActive(!string.IsNullOrEmpty(value));
		}
	}

	private static void RefreshStats()
	{
		frame.fundsLabel.text = (LocHelper.GetLocalizedUI("network_ui_available_credit", "") ?? "").TrimEnd(' ', ':', ' ');
		frame.fundsValue.text = (Game.Store?.playerCash ?? 0).ToString(CultureInfo.InvariantCulture);
		frame.favorLabel.text = Lang.Tr("Asking total");
		frame.favorValue.text = Total.ToString(CultureInfo.InvariantCulture);
	}

	// ---- The network window's own way of making its parts

	private static void Clear(RectTransform container)
	{
		if ((Object)(object)container != (Object)null)
		{
			for (int num = container.childCount - 1; num >= 0; num--)
			{
				Object.Destroy(container.GetChild(num).gameObject);
			}
		}
	}

	private static RectTransform NewRect(Transform parent, string name, float x, float y, float width, float height)
	{
		GameObject gameObject = new GameObject(name, typeof(RectTransform));
		gameObject.transform.SetParent(parent, false);
		RectTransform rectTransform = gameObject.transform as RectTransform;
		WildNetworkUI.SetRect(rectTransform, x, y, width, height);
		return rectTransform;
	}

	private static void Stretch(RectTransform rect)
	{
		rect.anchorMin = Vector2.zero;
		rect.anchorMax = Vector2.one;
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.offsetMin = Vector2.zero;
		rect.offsetMax = Vector2.zero;
	}

	private static Image NewImage(Transform parent, string name, float x, float y, float width, float height, Sprite sprite, Color color)
	{
		Image image = NewRect(parent, name, x, y, width, height).gameObject.AddComponent<Image>();
		WildNetworkUI.ApplySprite(image, sprite, color);
		image.raycastTarget = false;
		return image;
	}

	private static TextMeshProUGUI NewText(Transform parent, string name, float x, float y, float width, float height, FontLoader.FontRole role, float size, Color color, TextAlignmentOptions alignment, bool wrap)
	{
		GameObject gameObject = new GameObject(name, typeof(RectTransform));
		gameObject.SetActive(false);
		gameObject.transform.SetParent(parent, false);
		WildNetworkUI.SetRect(gameObject.transform as RectTransform, x, y, width, height);
		TextMeshProUGUI textMeshProUGUI = gameObject.AddComponent<TextMeshProUGUI>();
		textMeshProUGUI.font = (role == FontLoader.FontRole.Lubrifont) ? frame.fontLubrifont : frame.fontNotoMedium;
		textMeshProUGUI.fontSize = size;
		textMeshProUGUI.color = color;
		textMeshProUGUI.alignment = alignment;
		textMeshProUGUI.enableWordWrapping = wrap;
		textMeshProUGUI.enableAutoSizing = false;
		textMeshProUGUI.overflowMode = TextOverflowModes.Overflow;
		textMeshProUGUI.raycastTarget = false;
		gameObject.AddComponent<LocalizeStringEvent>();
		TMPLocalizer tMPLocalizer = gameObject.AddComponent<TMPLocalizer>();
		tMPLocalizer.ChangeFontOnly = true;
		tMPLocalizer.fontRole = role;
		gameObject.SetActive(true);
		return textMeshProUGUI;
	}
}
