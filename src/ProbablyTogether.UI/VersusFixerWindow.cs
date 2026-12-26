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

/// Versus: the fixer's window, built from the game's own Joe Wild network prefab and laid out the way that window is:
/// a tab per rival, a card per faction with its services as a chain of slots, the info panel and its button to hire.
internal static class VersusFixerWindow
{
	private sealed class SlotView
	{
		public FixerService Service;

		public Image Icon;

		public Image Border;

		public Image Padlock;

		public RectTransform Tag;

		public Image TagImage;

		public TextMeshProUGUI TagText;
	}

	internal const string WindowId = "bellun_probably_together_fixer";

	private static CustomUIWindow window;

	private static WildNetworkFrame frame;

	private static readonly List<SlotView> slots = new List<SlotView>();

	private static readonly List<KeyValuePair<Button, TextMeshProUGUI>> tabViews = new List<KeyValuePair<Button, TextMeshProUGUI>>();

	private static List<VsRow> rivals = new List<VsRow>();

	private static int target = -1;

	private static string selectedId;

	private static string hoveredId;

	// A district service picked: the tab bar shows the kinds of goods instead of the rivals.
	private static bool categoryTabs;

	private static string category = VersusEffectsTrading.Categories[0].id;

	internal static int Opened;

	internal static string Category => category;

	internal static bool IsOpen => window != null && window.IsAlive && window.IsVisible;

	internal static int Target => target;

	internal static string Selected => selectedId;

	internal static void Open()
	{
		if (IsOpen)
		{
			Refresh();
			return;
		}
		CustomUIManager instance = CustomUIManager.Instance;
		if ((Object)(object)instance == (Object)null || (Object)(object)instance.networkUIPrefab == (Object)null || Game.Store == null)
		{
			Log.Warn("versus: the fixer's window has no network prefab or shop to open on");
			return;
		}
		try
		{
			window = instance.CreateWindow(WindowId, null, "rear", instance.networkUIPrefab).OnClose(OnClosed).GetWindow();
			frame = ((window.root != null) ? window.root.GetComponent<WildNetworkFrame>() : null);
			if ((Object)(object)frame == (Object)null)
			{
				window.Close();
				window = null;
				Log.Warn("versus: the network prefab has no frame");
				return;
			}
			window.SetTitle(VersusFixerPhone.Name);
			frame.useButton.onClick.RemoveAllListeners();
			frame.useButton.onClick.AddListener(OnHire);
			selectedId = null;
			hoveredId = null;
			categoryTabs = false;
			BuildTabs();
			ShowInfo(null);
			RefreshStats();
			window.Show();
			Opened++;
			Log.Info("versus: the fixer's window is open (" + rivals.Count + " rival(s))");
		}
		catch (Exception ex)
		{
			Log.Error("versus: the fixer's window did not open: " + ex);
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
		window = null;
		frame = null;
		slots.Clear();
		tabViews.Clear();
		if ((Object)(object)EmporiumAudioPlayer.Instance != (Object)null)
		{
			EmporiumAudioPlayer.Instance.audioButton1.Play();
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
			RefreshTabs();
			ShowInfo(selectedId);
			RefreshStats();
		}
		catch (Exception e)
		{
			UiErrors.Report("fixer window", e);
		}
	}

	private static VsRow TargetRow => rivals.FirstOrDefault((VsRow r) => r.player == target);

	// ---- Tabs: one per rival

	private static void BuildTabs()
	{
		rivals = Versus.Board.Where((VsRow r) => r.player != Net.LocalPlayer).OrderBy((VsRow r) => r.player).ToList();
		VsRow vsRow = rivals.FirstOrDefault((VsRow r) => VersusFixer.TargetRefusal(r) == null) ?? rivals.FirstOrDefault();
		target = vsRow?.player ?? (-1);
		BuildTabBar();
		BuildGrid();
		RefreshTabs();
	}

	/// The part of the tab bar left of the window's edge.
	private const float VisibleTabWidth = 1170f;

	/// The rivals' tabs, or the kinds of goods while a district service is picked.
	private static void BuildTabBar()
	{
		Clear(frame.tabBar);
		tabViews.Clear();
		int num0 = categoryTabs ? VersusEffectsTrading.Categories.Count : rivals.Count;
		float num1 = 268f;
		if (categoryTabs)
		{
			float width = frame.tabBar.rect.width;
			num1 = Mathf.Min(268f, Mathf.Min((width > 0f) ? width : VisibleTabWidth, VisibleTabWidth) / (float)Mathf.Max(1, num0));
		}
		float num = 0f;
		for (int i = 0; i < num0; i++)
		{
			int player = categoryTabs ? (-1) : rivals[i].player;
			string id = categoryTabs ? VersusEffectsTrading.Categories[i].id : null;
			RectTransform rectTransform = NewRect(frame.tabBar, "tab_" + i, num, 0f, num1 - 12f, 42f);
			Image image = rectTransform.gameObject.AddComponent<Image>();
			WildNetworkUI.ApplySprite(image, frame.tabNormal, Color.white);
			image.raycastTarget = true;
			Button button = rectTransform.gameObject.AddComponent<Button>();
			button.targetGraphic = image;
			button.transition = Selectable.Transition.SpriteSwap;
			SpriteState spriteState = button.spriteState;
			spriteState.highlightedSprite = frame.tabHover;
			spriteState.pressedSprite = frame.tabActive;
			spriteState.selectedSprite = frame.tabNormal;
			spriteState.disabledSprite = frame.tabActive;
			button.spriteState = spriteState;
			button.onClick.AddListener(delegate
			{
				if (id != null)
				{
					SelectCategory(id);
				}
				else
				{
					SelectTarget(player);
				}
			});
			TextMeshProUGUI textMeshProUGUI = NewText(rectTransform, "label", 0f, 0f, num1 - 12f, 42f, FontLoader.FontRole.Lubrifont, 22f, WildNetworkStyle.TAB_TEXT, TextAlignmentOptions.Center, wrap: false);
			textMeshProUGUI.fontStyle = FontStyles.UpperCase;
			textMeshProUGUI.text = categoryTabs ? Lang.Tr(VersusEffectsTrading.Categories[i].label) : Kit.Plain(rivals[i].name);
			WildNetworkUI.AutoSize(textMeshProUGUI, 12f);
			tabViews.Add(new KeyValuePair<Button, TextMeshProUGUI>(button, textMeshProUGUI));
			num += num1;
		}
	}

	private static void SelectCategory(string id)
	{
		category = id;
		if ((Object)(object)EmporiumAudioPlayer.Instance != (Object)null)
		{
			EmporiumAudioPlayer.Instance.audioLampClick.Play();
		}
		Refresh();
	}

	private static void SelectTarget(int player)
	{
		target = player;
		if ((Object)(object)EmporiumAudioPlayer.Instance != (Object)null)
		{
			EmporiumAudioPlayer.Instance.audioLampClick.Play();
		}
		Refresh();
	}

	private static void RefreshTabs()
	{
		if (categoryTabs)
		{
			for (int j = 0; j < tabViews.Count && j < VersusEffectsTrading.Categories.Count; j++)
			{
				tabViews[j].Key.interactable = VersusEffectsTrading.Categories[j].id != category;
				tabViews[j].Value.color = WildNetworkStyle.TAB_TEXT;
			}
			return;
		}
		for (int i = 0; i < tabViews.Count && i < rivals.Count; i++)
		{
			bool flag = rivals[i].player == target;
			bool flag2 = VersusFixer.TargetRefusal(Versus.Row(rivals[i].player) ?? rivals[i]) == null;
			tabViews[i].Key.interactable = !flag;
			tabViews[i].Value.color = flag2 ? WildNetworkStyle.TAB_TEXT : WildNetworkStyle.WithAlpha(WildNetworkStyle.TAB_TEXT, 0.4f);
		}
	}

	// ---- Grid: a card per faction

	private static void BuildGrid()
	{
		Clear(frame.gridContent);
		slots.Clear();
		hoveredId = null;
		float num = 0f;
		int num2 = 0;
		float num3 = 0f;
		foreach (string faction in VersusFixer.Factions)
		{
			List<FixerService> list = VersusFixer.Services.Where((FixerService s) => s.faction == faction).ToList();
			if (list.Count == 0)
			{
				continue;
			}
			if (num2 == 3)
			{
				num += num3 + 16f;
				num2 = 0;
				num3 = 0f;
			}
			num3 = Mathf.Max(num3, BuildCard(faction, list, (float)num2 * 378f, num));
			num2++;
		}
		num += num3;
		frame.gridContent.sizeDelta = new Vector2(frame.gridContent.sizeDelta.x, Mathf.Max(0f, num));
		if ((Object)(object)frame.scroll != (Object)null)
		{
			frame.scroll.verticalNormalizedPosition = 1f;
		}
	}

	private static float BuildCard(string faction, List<FixerService> services, float x, float y)
	{
		int num = services.Max((FixerService s) => s.row) + 1;
		float num2 = WildNetworkStyle.CardHeight(num);
		RectTransform parent = NewRect(frame.gridContent, "card_" + faction, x, y, 362f, num2);
		NewImage(parent, "frame", 0f, 0f, 362f, num2, frame.cardPlate, Color.white);
		NewImage(parent, "header", 0f, 0f, 362f, 42f, frame.cardHeaderPlate, Color.white);
		TextMeshProUGUI textMeshProUGUI = NewText(parent, "title", 0f, 0f, 362f, 42f, FontLoader.FontRole.Lubrifont, 24f, WildNetworkStyle.CARD_TITLE, TextAlignmentOptions.Center, wrap: false);
		textMeshProUGUI.fontStyle = FontStyles.UpperCase;
		textMeshProUGUI.text = VersusFixer.FactionName(faction);
		WildNetworkUI.AutoSize(textMeshProUGUI, 12f);
		bool[,] array = new bool[num, 3];
		foreach (FixerService service in services)
		{
			float num3 = 31f + (float)service.column * 108f;
			float num4 = 74f + (float)service.row * 116f;
			array[service.row, service.column] = true;
			if (services.Any((FixerService s) => s.row == service.row && s.column == service.column + 1))
			{
				NewImage(parent, "connector", num3 + 84f, num4 + 40f, 24f, 4f, frame.connector, Color.white);
			}
			BuildSlot(parent, service, num3, num4);
		}
		for (int i = 0; i < num; i++)
		{
			for (int j = 0; j < 3; j++)
			{
				if (!array[i, j])
				{
					BuildEmptySlot(parent, 31f + (float)j * 108f, 74f + (float)i * 116f);
				}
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

	private static void BuildSlot(RectTransform parent, FixerService service, float x, float y)
	{
		RectTransform rectTransform = NewRect(parent, "slot_" + service.id, x, y, 84f, 84f);
		NewImage(rectTransform, "frame", 0f, 0f, 84f, 84f, frame.slotFrame, Color.white).raycastTarget = true;
		NewImage(rectTransform, "icon_bg", 6f, 6f, 72f, 72f, null, WildNetworkStyle.SLOT_ICON_BG);
		Image image = NewImage(rectTransform, "icon", 6f, 6f, 72f, 72f, Icon(service), Color.white);
		image.preserveAspect = true;
		NewImage(rectTransform, "inset", 4f, 4f, 76f, 76f, frame.slotInset, Color.white);
		Image border = NewImage(rectTransform, "border", 0f, 0f, 84f, 84f, frame.slotBorderNormal, Color.white);
		Image image2 = NewImage(rectTransform, "padlock", 26f, 26f, 32f, 32f, frame.padlock, Color.white);
		image2.preserveAspect = true;
		image2.gameObject.SetActive(false);
		RectTransform rectTransform2 = NewRect(rectTransform, "price", 14f, 72f, 56f, 22f);
		Image image3 = rectTransform2.gameObject.AddComponent<Image>();
		WildNetworkUI.ApplySprite(image3, frame.priceTagNormal, Color.white);
		image3.raycastTarget = false;
		TextMeshProUGUI textMeshProUGUI = NewText(rectTransform2, "cost", 0f, 0f, 56f, 22f, FontLoader.FontRole.Noto_Sans, 20f, WildNetworkStyle.PRICE_TAG_NORMAL_TEXT, TextAlignmentOptions.Center, wrap: false);
		Stretch(textMeshProUGUI.rectTransform);
		WildNetworkSlot wildNetworkSlot = rectTransform.gameObject.AddComponent<WildNetworkSlot>();
		wildNetworkSlot.id = service.id;
		wildNetworkSlot.onClick = OnSlotClicked;
		wildNetworkSlot.onHover = OnSlotHover;
		SlotView slotView = new SlotView
		{
			Service = service,
			Icon = image,
			Border = border,
			Padlock = image2,
			Tag = rectTransform2,
			TagImage = image3,
			TagText = textMeshProUGUI
		};
		slots.Add(slotView);
		RefreshSlot(slotView);
	}

	private static Sprite Icon(FixerService service)
	{
		Sprite sprite = null;
		try
		{
			sprite = CustomUIManager.Instance.GetSprite(service.icon);
		}
		catch
		{
		}
		return sprite ?? frame.FindIcon(service.icon) ?? frame.FindIcon("CRIMINEL_NETWORK") ?? frame.FindIcon("BUY_REFERAL");
	}

	private static void RefreshSlot(SlotView view)
	{
		if (view == null || (Object)(object)view.Icon == (Object)null)
		{
			return;
		}
		FixerService service = view.Service;
		bool flag = VersusFixer.Standing(service.faction) >= service.standing;
		bool flag2 = VersusFixer.LocalRefusal(service, TargetRow) == null;
		view.Icon.color = new Color(1f, 1f, 1f, flag ? 1f : 0.5f);
		view.Padlock.gameObject.SetActive(!flag);
		view.TagImage.sprite = (flag2 ? frame.priceTagNormal : frame.priceTagUnavailable);
		view.TagText.color = (flag2 ? WildNetworkStyle.PRICE_TAG_NORMAL_TEXT : WildNetworkStyle.PRICE_TAG_UNAVAILABLE_TEXT);
		view.TagText.text = service.price.ToString(CultureInfo.InvariantCulture);
		float num = Mathf.Max(56f, view.TagText.preferredWidth + 12f);
		view.Tag.sizeDelta = new Vector2(num, 22f);
		view.Tag.anchoredPosition = new Vector2((84f - num) * 0.5f, -72f);
		bool flag3 = service.id == selectedId || service.id == hoveredId;
		view.Border.sprite = (flag3 ? frame.slotBorderHover : frame.slotBorderNormal);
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
		selectedId = id;
		Refresh();
	}

	internal static void Select(string id)
	{
		selectedId = id;
		Refresh();
	}

	// ---- Info panel

	private static void ShowInfo(string id)
	{
		FixerService fixerService = VersusFixer.Find(id);
		if (fixerService == null)
		{
			frame.infoTitle.text = (rivals.Count == 0) ? Lang.Tr("No rivals yet") : Lang.Tr("Pick a job");
			frame.infoSubtitle.text = "";
			frame.infoDescription.text = (rivals.Count == 0) ? Lang.Tr("Nobody else has a shop in this run yet.") : Lang.Tr("Pick a rival above and a job below. A job is done that night or the next day.");
			Line(frame.infoCooldown, "", WildNetworkStyle.INFO_COOLDOWN);
			Line(frame.infoMessage, (rivals.Count > 0) ? (VersusFixer.TargetRefusal(Versus.Row(target)) ?? "") : "", WildNetworkStyle.INFO_WARNING);
			frame.useButton.gameObject.SetActive(false);
			return;
		}
		frame.infoTitle.text = Lang.Tr(fixerService.title);
		frame.infoSubtitle.text = VersusFixer.FactionName(fixerService.faction) + " - " + ((fixerService.standing <= -100) ? Lang.Tr("any standing") : Lang.Trf("standing {0}+", fixerService.standing.ToString(CultureInfo.InvariantCulture)));
		frame.infoDescription.text = Lang.Tr(fixerService.effect);
		if (fixerService.district)
		{
			TradeCategory tradeCategory = VersusEffectsTrading.Category(category);
			frame.infoDescription.text += "\n\n" + Lang.Tr("It hits the whole district. Hire, then tell the Back Channel which goods.");
		}
		string text = VersusFixer.LocalRefusal(fixerService, Versus.Row(target));
		bool flag = text != null && text.StartsWith(Lang.Tr("Available again"), StringComparison.Ordinal);
		Line(frame.infoCooldown, flag ? text : "", WildNetworkStyle.INFO_COOLDOWN);
		Line(frame.infoMessage, flag ? "" : (text ?? ""), WildNetworkStyle.INFO_WARNING);
		frame.useButton.gameObject.SetActive(true);
		bool flag2 = text == null;
		frame.useButton.interactable = flag2;
		frame.useLabel.text = Lang.Tr("Hire");
		frame.usePrice.text = LocHelper.GetLocalizedUI("network_ui_cost", fixerService.price);
		frame.useInnerBorder.color = (flag2 ? WildNetworkStyle.BUTTON_INNER : WildNetworkStyle.BUTTON_INNER_UNAVAILABLE);
		frame.useLabel.color = (flag2 ? WildNetworkStyle.BUTTON_TEXT : WildNetworkStyle.WithAlpha(WildNetworkStyle.BUTTON_TEXT, 0.3f));
		frame.usePrice.color = (flag2 ? WildNetworkStyle.BUTTON_TEXT : WildNetworkStyle.BUTTON_TEXT_UNAVAILABLE);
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
		frame.fundsLabel.text = (LocHelper.GetLocalizedUI("network_ui_available_credit", "") ?? "").TrimEnd(' ', ':', ' ');
		frame.fundsValue.text = (Game.Store?.playerCash ?? 0).ToString(CultureInfo.InvariantCulture);
		FixerService fixerService = VersusFixer.Find(selectedId);
		if (fixerService != null)
		{
			frame.favorLabel.text = Lang.Trf("{0} standing", VersusFixer.FactionName(fixerService.faction));
			frame.favorValue.text = VersusFixer.Standing(fixerService.faction).ToString(CultureInfo.InvariantCulture);
		}
		else
		{
			frame.favorLabel.text = Lang.Tr("Target");
			frame.favorValue.text = Kit.Plain(TargetRow?.name ?? "-");
		}
	}

	private static void OnHire()
	{
		FixerService fixerService = VersusFixer.Find(selectedId);
		if (fixerService == null || (!fixerService.district && target < 0))
		{
			return;
		}
		if (fixerService.district)
		{
			string id = selectedId;
			Close();
			VersusFixerPhone.AskGoods(id);
			return;
		}
		string text = VersusFixer.Hire(selectedId, target);
		if (text == null && (Object)(object)EmporiumAudioPlayer.Instance != (Object)null)
		{
			EmporiumAudioPlayer.Instance.PlayRegister();
		}
		Refresh();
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
