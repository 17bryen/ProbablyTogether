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
/// requests' window is: a card of the goods on the counter (a click puts one in the parcel or takes it out), a card for
/// the asking price of the last one clicked, a card listing the parcel; the info panel shows the fee and the button to
/// send. Closing it without sending leaves the courier waiting at the counter with his question.
internal static class VersusParcelWindow
{
	private sealed class SlotView
	{
		public GameItem Item;

		public Image Border;

		public TextMeshProUGUI Price;
	}

	internal const string WindowId = "bellun_probably_together_parcel";

	private const int MaxShown = 12;

	private const int PercentStep = 5;

	private static CustomUIWindow window;

	private static WildNetworkFrame frame;

	private static readonly List<SlotView> slots = new List<SlotView>();

	private static readonly Dictionary<string, GameItem> byId = new Dictionary<string, GameItem>(StringComparer.Ordinal);

	private static readonly List<GameItem> picks = new List<GameItem>();

	private static readonly Dictionary<GameItem, int> percents = new Dictionary<GameItem, int>();

	private static TextMeshProUGUI priceLabel;

	private static TextMeshProUGUI priceText;

	private static string parcelId;

	private static string recipient = "";

	private static GameItem focused;

	private static string hoveredId;

	private static bool sent;

	internal static int Opened;

	internal static bool IsOpen => window != null && window.IsAlive && window.IsVisible;

	internal static string Parcel => parcelId;

	internal static IReadOnlyList<GameItem> Picks => picks;

	internal static int PriceOf(GameItem item)
	{
		if (item == null)
		{
			return 0;
		}
		int value = VersusParcels.ValueOf(item);
		int num = percents.TryGetValue(item, out var value2) ? value2 : 100;
		int price = (int)Math.Round((double)value * (double)num / 100.0, MidpointRounding.AwayFromZero);
		return Mathf.Clamp(price, VersusParcels.MinPrice(value), VersusParcels.MaxPrice(value));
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
			percents.Clear();
			focused = null;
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
		priceLabel = null;
		priceText = null;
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
			RefreshPrice();
			ShowInfo();
			RefreshStats();
		}
		catch (Exception e)
		{
			UiErrors.Report("parcel window", e);
		}
	}

	// ---- What a bot sets, as the window's buttons do

	/// Puts a piece in the parcel or takes it out; the last one clicked takes the price buttons.
	internal static void Toggle(GameItem item)
	{
		if (item == null)
		{
			return;
		}
		if (picks.Contains(item))
		{
			picks.Remove(item);
			focused = picks.LastOrDefault();
		}
		else if (picks.Count < VersusParcels.MaxItems)
		{
			picks.Add(item);
			focused = item;
		}
		Refresh();
	}

	internal static void SetPercent(GameItem item, int value)
	{
		if (item != null)
		{
			percents[item] = Mathf.Clamp(value, VersusParcels.MinPricePercent, VersusParcels.MaxPricePercent);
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
		List<GameItem> list = VersusParcels.CounterGoods().Take(MaxShown).ToList();
		picks.RemoveAll((GameItem i) => !list.Contains(i));
		float num = BuildGoods(list, 0f, 0f);
		num = Mathf.Max(num, BuildPrice(378f, 0f));
		num = Mathf.Max(num, BuildList(756f, 0f));
		frame.gridContent.sizeDelta = new Vector2(frame.gridContent.sizeDelta.x, Mathf.Max(0f, num));
		if ((Object)(object)frame.scroll != (Object)null)
		{
			frame.scroll.verticalNormalizedPosition = 1f;
		}
		RefreshPrice();
		ShowInfo();
		RefreshStats();
	}

	private static RectTransform Card(string name, string title, float x, float y, float height)
	{
		RectTransform rectTransform = NewRect(frame.gridContent, "card_" + name, x, y, 362f, height);
		NewImage(rectTransform, "frame", 0f, 0f, 362f, height, frame.cardPlate, Color.white);
		NewImage(rectTransform, "header", 0f, 0f, 362f, 42f, frame.cardHeaderPlate, Color.white);
		TextMeshProUGUI textMeshProUGUI = NewText(rectTransform, "title", 0f, 0f, 362f, 42f, FontLoader.FontRole.Lubrifont, 24f, WildNetworkStyle.CARD_TITLE, TextAlignmentOptions.Center, wrap: false);
		textMeshProUGUI.fontStyle = FontStyles.UpperCase;
		textMeshProUGUI.text = title;
		WildNetworkUI.AutoSize(textMeshProUGUI, 12f);
		return rectTransform;
	}

	private static float BuildGoods(List<GameItem> goods, float x, float y)
	{
		int num = Math.Max(1, (goods.Count + 2) / 3);
		float num2 = WildNetworkStyle.CardHeight(num);
		RectTransform parent = Card("goods", Lang.Tr("On your counter"), x, y, num2);
		for (int i = 0; i < num * 3; i++)
		{
			float x2 = 31f + (float)(i % 3) * 108f;
			float y2 = 74f + (float)(i / 3) * 116f;
			if (i < goods.Count)
			{
				BuildSlot(parent, goods[i], "g" + i.ToString(CultureInfo.InvariantCulture), x2, y2);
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

	private static void BuildSlot(RectTransform parent, GameItem item, string id, float x, float y)
	{
		byId[id] = item;
		RectTransform rectTransform = NewRect(parent, "slot_" + id, x, y, 84f, 84f);
		NewImage(rectTransform, "frame", 0f, 0f, 84f, 84f, frame.slotFrame, Color.white).raycastTarget = true;
		NewImage(rectTransform, "icon_bg", 6f, 6f, 72f, 72f, null, WildNetworkStyle.SLOT_ICON_BG);
		Image image = NewImage(rectTransform, "icon", 10f, 10f, 64f, 64f, VersusRequests.KindOf(item.identifier)?.Icon, Color.white);
		image.preserveAspect = true;
		NewImage(rectTransform, "inset", 4f, 4f, 76f, 76f, frame.slotInset, Color.white);
		Image border = NewImage(rectTransform, "border", 0f, 0f, 84f, 84f, frame.slotBorderNormal, Color.white);
		RectTransform rectTransform2 = NewRect(rectTransform, "price", 14f, 72f, 56f, 22f);
		Image image2 = rectTransform2.gameObject.AddComponent<Image>();
		WildNetworkUI.ApplySprite(image2, frame.priceTagNormal, Color.white);
		image2.raycastTarget = false;
		TextMeshProUGUI textMeshProUGUI = NewText(rectTransform2, "value", 0f, 0f, 56f, 22f, FontLoader.FontRole.Noto_Sans, 20f, WildNetworkStyle.PRICE_TAG_NORMAL_TEXT, TextAlignmentOptions.Center, wrap: false);
		Stretch(textMeshProUGUI.rectTransform);
		WildNetworkSlot wildNetworkSlot = rectTransform.gameObject.AddComponent<WildNetworkSlot>();
		wildNetworkSlot.id = id;
		wildNetworkSlot.onClick = OnSlotClicked;
		wildNetworkSlot.onHover = OnSlotHover;
		SlotView slotView = new SlotView
		{
			Item = item,
			Border = border,
			Price = textMeshProUGUI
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
		bool flag = picks.Contains(view.Item);
		bool flag2 = flag || byId.FirstOrDefault((KeyValuePair<string, GameItem> p) => p.Key == hoveredId).Value == view.Item;
		view.Border.sprite = (flag2 ? frame.slotBorderHover : frame.slotBorderNormal);
		view.Price.text = (flag ? PriceOf(view.Item) : VersusParcels.ValueOf(view.Item)).ToString(CultureInfo.InvariantCulture);
		view.Price.color = flag ? WildNetworkStyle.PRICE_TAG_NORMAL_TEXT : WildNetworkStyle.PRICE_TAG_UNAVAILABLE_TEXT;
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
			Toggle(value);
		}
	}

	/// The asking price of the last piece clicked, with the game's slot plates as its minus and plus buttons.
	private static float BuildPrice(float x, float y)
	{
		float num = WildNetworkStyle.CardHeight(1);
		RectTransform parent = Card("price", Lang.Tr("Asking price"), x, y, num);
		priceLabel = NewText(parent, "price_label", 20f, 66f, 322f, 24f, FontLoader.FontRole.Noto_Sans, 18f, WildNetworkStyle.INFO_SUBTITLE, TextAlignmentOptions.Center, wrap: false);
		StepButton(parent, "price_less", 31f, 92f, "-", delegate
		{
			Step(-PercentStep);
		});
		StepButton(parent, "price_more", 283f, 92f, "+", delegate
		{
			Step(PercentStep);
		});
		priceText = NewText(parent, "price_value", 81f, 92f, 200f, 44f, FontLoader.FontRole.Noto_Sans, 22f, WildNetworkStyle.INFO_STAT_VALUE, TextAlignmentOptions.Center, wrap: false);
		WildNetworkUI.AutoSize(priceText, 12f);
		return num;
	}

	private static void Step(int by)
	{
		if (focused != null)
		{
			SetPercent(focused, (percents.TryGetValue(focused, out var value) ? value : 100) + by);
		}
	}

	private static void StepButton(RectTransform parent, string name, float x, float y, string label, Action onClick)
	{
		RectTransform rectTransform = NewRect(parent, name, x, y, 48f, 44f);
		Image image = NewImage(rectTransform, "frame", 0f, 0f, 48f, 44f, frame.slotFrame, Color.white);
		image.raycastTarget = true;
		NewImage(rectTransform, "inset", 3f, 3f, 42f, 38f, frame.slotInset, Color.white);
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
		TextMeshProUGUI textMeshProUGUI = NewText(rectTransform, "label", 0f, 0f, 48f, 44f, FontLoader.FontRole.Lubrifont, 28f, WildNetworkStyle.CARD_TITLE, TextAlignmentOptions.Center, wrap: false);
		textMeshProUGUI.text = label;
	}

	private static void RefreshPrice()
	{
		if ((Object)(object)priceLabel != (Object)null)
		{
			priceLabel.text = (focused == null) ? Lang.Tr("Click a piece to put it in") : focused.GetDisplayName();
		}
		if ((Object)(object)priceText != (Object)null)
		{
			priceText.text = (focused == null) ? "-" : Lang.Trf("{0} ({1}%)", PriceOf(focused).ToString(CultureInfo.InvariantCulture), (percents.TryGetValue(focused, out var value) ? value : 100).ToString(CultureInfo.InvariantCulture));
		}
	}

	/// The parcel so far, as plain lines.
	private static float BuildList(float x, float y)
	{
		int num = VersusParcels.MaxItems;
		float num2 = 62f + (float)num * 40f + 20f;
		RectTransform parent = Card("parcel", Lang.Tr("In the parcel"), x, y, num2);
		for (int i = 0; i < num; i++)
		{
			TextMeshProUGUI textMeshProUGUI = NewText(parent, "line" + i, 20f, 58f + (float)i * 40f, 322f, 36f, FontLoader.FontRole.Noto_Sans, 18f, WildNetworkStyle.INFO_DESC, TextAlignmentOptions.TopLeft, wrap: true);
			textMeshProUGUI.text = "";
			lines[i] = textMeshProUGUI;
		}
		return num2;
	}

	private static readonly TextMeshProUGUI[] lines = new TextMeshProUGUI[VersusParcels.MaxItems];

	private static void RefreshLines()
	{
		for (int i = 0; i < lines.Length; i++)
		{
			if ((Object)(object)lines[i] == (Object)null)
			{
				continue;
			}
			if (i < picks.Count)
			{
				lines[i].text = Lang.Trf("{0}: {1}", picks[i].GetDisplayName(), PriceOf(picks[i]).ToString(CultureInfo.InvariantCulture));
			}
			else
			{
				lines[i].text = (i == 0) ? Lang.Tr("Nothing yet.") : "";
			}
		}
	}

	// ---- Info panel

	private static string Refusal()
	{
		if (picks.Count == 0)
		{
			return (slots.Count == 0) ? Lang.Tr("Your counter is empty. Close this, put your goods on the counter, and tell the courier.") : Lang.Tr("Pick the goods that go.");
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
		RefreshLines();
		frame.infoTitle.text = Lang.Trf("Parcel for {0}", Kit.Plain(recipient));
		frame.infoSubtitle.text = Lang.Trf("{0} of {1} pieces, asking {2} in all", picks.Count.ToString(CultureInfo.InvariantCulture), VersusParcels.MaxItems.ToString(CultureInfo.InvariantCulture), Total.ToString(CultureInfo.InvariantCulture));
		frame.infoDescription.text = Lang.Trf("Click the goods that go, then set each asking price ({0}% to {1}% of its value). {2}'s courier offers them at their next opening; you are paid for what they buy, and the rest is back on your counter the day after. Stolen goods stay hot. Close this to change your counter; the courier waits.", VersusParcels.MinPricePercent.ToString(CultureInfo.InvariantCulture), VersusParcels.MaxPricePercent.ToString(CultureInfo.InvariantCulture), Kit.Plain(recipient));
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
