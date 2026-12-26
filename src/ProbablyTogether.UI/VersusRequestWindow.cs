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

/// Versus: the window to post a request to the rivals' boards, built from the game's own Joe Wild network prefab as the
/// fixer's window is: a tab to post and a tab of the open requests; a card for the terms (count, offer, days) and a
/// card per source of item kinds; the info panel shows the offer, the tax and the button to post. The terms card's two
/// buttons choose who fills it: the rivals at the player's offer, or the broker at its price, tomorrow.
internal static class VersusRequestWindow
{
	private sealed class SlotView
	{
		public VsReqKind Kind;

		public Image Border;
	}

	internal const string WindowId = "bellun_probably_together_requests";

	private const int MaxKinds = 12;

	/// Search results shown at most, six to a row.
	internal const int MaxFound = 30;

	private const int PercentStep = 5;

	private static CustomUIWindow window;

	private static WildNetworkFrame frame;

	private static readonly List<SlotView> slots = new List<SlotView>();

	private static readonly List<KeyValuePair<Button, TextMeshProUGUI>> tabViews = new List<KeyValuePair<Button, TextMeshProUGUI>>();

	private static TextMeshProUGUI countText;

	private static TextMeshProUGUI offerText;

	private static TextMeshProUGUI daysText;

	private static TextMeshProUGUI priceText;

	private static TMP_InputField searchInput;

	/// The item cards' own container, built again as the search changes; the search box stays.
	private static RectTransform kindsHost;

	/// How tall the terms and search cards are.
	private static float leftHeight;

	private static string searchText = "";

	private static int tab;

	/// The broker fills it, not the rivals.
	private static bool broker;

	private static string selectedId;

	private static string hoveredId;

	private static int count = 1;

	/// The offer as a percent of the item's value: 25 to 175.
	private static int percent = 100;

	private static int days = 3;

	/// The water grade picked for a water kind (VersusRequests.GradePurity), or VersusRequests.EmptyGrade.
	private static int grade;

	internal static int Opened;

	internal static bool IsOpen => window != null && window.IsAlive && window.IsVisible;

	internal static string Selected => selectedId;

	internal static int Count => count;

	internal static int Days => days;

	internal static int Percent => percent;

	internal static bool Broker => broker;

	/// The terms card's Broker button was built.
	internal static bool BrokerShown;

	/// The grade the request asks for: the picked one for a water kind, 0 for any other.
	internal static int Grade => IsWater(selectedId) ? grade : 0;

	internal static string SearchText => searchText;

	/// The kinds in the window's slots now.
	internal static List<string> Shown => slots.Select((SlotView s) => s.Kind.Id).ToList();

	/// Why the chosen kind cannot be posted or ordered now, or null.
	internal static string Refusal => broker ? VersusRequests.LocalBrokerRefusal(selectedId, count, Grade) : VersusRequests.LocalRefusal(selectedId, count, Offer, days, Grade);

	private static VsReqKind Kind => VersusRequests.KindOf(selectedId, Grade);

	private static bool IsWater(string id)
	{
		return VersusRequests.KindOf(id)?.Water ?? false;
	}

	internal static int Offer
	{
		get
		{
			VsReqKind kind = Kind;
			if (kind == null)
			{
				return 0;
			}
			int value = (int)Math.Round((double)VersusRequests.Base(kind, count) * (double)percent / 100.0, MidpointRounding.AwayFromZero);
			return Mathf.Clamp(value, VersusRequests.MinOffer(kind, count), VersusRequests.MaxOffer(kind, count));
		}
	}

	internal static int Tax => VersusRequests.Tax(Offer, days);

	/// The broker's price for the count now.
	internal static int BrokerPrice
	{
		get
		{
			VsReqKind kind = Kind;
			return (kind == null) ? 0 : VersusRequests.BrokerPriceNow(kind, count);
		}
	}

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
			Log.Warn("versus: the requests' window has no network prefab or shop to open on");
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
			window.SetTitle(Lang.Tr("Marketplace requests"));
			frame.useButton.onClick.RemoveAllListeners();
			frame.useButton.onClick.AddListener(OnPost);
			tab = 0;
			hoveredId = null;
			searchText = "";
			VersusRequests.WantCatalog();
			BuildTabs();
			Build();
			window.Show();
			Opened++;
			Log.Info("versus: the requests' window is open (" + slots.Count + " item kind(s), " + VersusRequests.MyOpen + " of ours open)");
		}
		catch (Exception ex)
		{
			Log.Error("versus: the requests' window did not open: " + ex);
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
		countText = null;
		offerText = null;
		daysText = null;
		priceText = null;
		searchInput = null;
		kindsHost = null;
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
			if (tab == 1)
			{
				Build();
				return;
			}
			RefreshTerms();
			foreach (SlotView slot in slots)
			{
				RefreshSlot(slot);
			}
			ShowInfo();
			RefreshStats();
		}
		catch (Exception e)
		{
			UiErrors.Report("requests window", e);
		}
	}

	// ---- What a bot sets, as the window's buttons do

	internal static void Choose(string kind)
	{
		bool flag = IsWater(selectedId);
		selectedId = kind;
		count = Mathf.Clamp(count, 1, VersusRequests.MaxCount);
		// The terms card has the grade buttons for a water kind only.
		if (IsOpen && tab == 0 && flag != IsWater(kind))
		{
			Build();
			return;
		}
		Refresh();
	}

	/// The terms card's grade buttons; the card is built again to show the pick.
	internal static void SetGrade(int value)
	{
		value = Mathf.Clamp(value, VersusRequests.EmptyGrade, VersusRequests.Grades - 1);
		if (grade == value)
		{
			return;
		}
		grade = value;
		if (IsOpen && tab == 0)
		{
			Build();
		}
	}

	internal static void SetCount(int value)
	{
		count = Mathf.Clamp(value, 1, VersusRequests.MaxCount);
		Refresh();
	}

	internal static void SetPercent(int value)
	{
		percent = Mathf.Clamp(value, 100 - VersusRequests.Spread, 100 + VersusRequests.Spread);
		Refresh();
	}

	internal static void SetDays(int value)
	{
		days = Mathf.Clamp(value, VersusRequests.MinDays, VersusRequests.MaxDays);
		Refresh();
	}

	/// Typing in the search box: the item cards show the kinds whose name holds the text, the shop's and the
	/// station's when it is empty.
	internal static void SetSearch(string value)
	{
		searchText = value ?? "";
		if ((Object)(object)searchInput != (Object)null && searchInput.text != searchText)
		{
			searchInput.SetTextWithoutNotify(searchText);
		}
		if (IsOpen && tab == 0)
		{
			BuildKindCards();
			ShowInfo();
		}
	}

	/// Every kind is listed now: a search typed before is run again.
	internal static void CatalogReady()
	{
		if (IsOpen && tab == 0 && searchText.Trim().Length > 0)
		{
			try
			{
				BuildKindCards();
				ShowInfo();
			}
			catch (Exception e)
			{
				UiErrors.Report("requests window", e);
			}
		}
	}

	/// The terms card's Rivals and Broker buttons; the card is built again for the other terms.
	internal static void SetBroker(bool value)
	{
		if (broker == value)
		{
			return;
		}
		broker = value;
		if (IsOpen && tab == 0)
		{
			Build();
		}
	}

	/// The Post or Order button: null when the request or the order went to the host.
	internal static string Confirm()
	{
		string text = broker ? VersusRequests.OrderFromBroker(selectedId, count, Grade) : VersusRequests.Post(selectedId, count, Offer, days, Grade);
		if (text == null && (Object)(object)EmporiumAudioPlayer.Instance != (Object)null)
		{
			EmporiumAudioPlayer.Instance.PlayRegister();
		}
		Refresh();
		return text;
	}

	private static void OnPost()
	{
		if (tab == 0 && selectedId != null)
		{
			Confirm();
		}
	}

	// ---- Tabs

	private static void BuildTabs()
	{
		Clear(frame.tabBar);
		tabViews.Clear();
		string[] array = new string[2]
		{
			Lang.Tr("Post a request"),
			Lang.Tr("Open requests")
		};
		for (int i = 0; i < array.Length; i++)
		{
			int which = i;
			RectTransform rectTransform = NewRect(frame.tabBar, "tab_" + i, (float)i * 268f, 0f, 256f, 42f);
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
				SelectTab(which);
			});
			TextMeshProUGUI textMeshProUGUI = NewText(rectTransform, "label", 0f, 0f, 256f, 42f, FontLoader.FontRole.Lubrifont, 22f, WildNetworkStyle.TAB_TEXT, TextAlignmentOptions.Center, wrap: false);
			textMeshProUGUI.fontStyle = FontStyles.UpperCase;
			textMeshProUGUI.text = array[i];
			WildNetworkUI.AutoSize(textMeshProUGUI, 12f);
			tabViews.Add(new KeyValuePair<Button, TextMeshProUGUI>(button, textMeshProUGUI));
		}
		RefreshTabs();
	}

	internal static void SelectTab(int which)
	{
		tab = Mathf.Clamp(which, 0, 1);
		if ((Object)(object)EmporiumAudioPlayer.Instance != (Object)null)
		{
			EmporiumAudioPlayer.Instance.audioLampClick.Play();
		}
		if (IsOpen)
		{
			Build();
		}
	}

	private static void RefreshTabs()
	{
		for (int i = 0; i < tabViews.Count; i++)
		{
			tabViews[i].Key.interactable = i != tab;
		}
	}

	// ---- The grid

	private static void Build()
	{
		Clear(frame.gridContent);
		slots.Clear();
		countText = null;
		offerText = null;
		daysText = null;
		priceText = null;
		searchInput = null;
		kindsHost = null;
		hoveredId = null;
		RefreshTabs();
		float num;
		if (tab == 0)
		{
			num = BuildTerms(0f, 0f);
			num = BuildSearch(0f, num + 16f);
			leftHeight = num;
			kindsHost = NewRect(frame.gridContent, "kinds", 0f, 0f, 1118f, 0f);
			num = Mathf.Max(num, BuildKindCards(resize: false));
			RefreshTerms();
		}
		else
		{
			List<string> lines = VersusRequests.Mine.Select((MsgVsReqEntry e) => Lang.Trf("{0} {1} for {2}, {3} day(s) left", e.count.ToString(CultureInfo.InvariantCulture), e.itemName, e.offer.ToString(CultureInfo.InvariantCulture), e.left.ToString(CultureInfo.InvariantCulture))).ToList();
			List<string> lines2 = VersusRequests.Open.Where((MsgVsReqEntry e) => e.player != Net.LocalPlayer).Select((MsgVsReqEntry e) => Lang.Trf("{0}: {1} {2} for {3}, {4} day(s) left", Kit.Plain(e.name), e.count.ToString(CultureInfo.InvariantCulture), e.itemName, e.offer.ToString(CultureInfo.InvariantCulture), e.left.ToString(CultureInfo.InvariantCulture))).ToList();
			num = BuildList(Lang.Tr("Yours"), lines, Lang.Tr("You have no open requests."), 0f, 0f);
			num = Mathf.Max(num, BuildList(Lang.Tr("Your rivals'"), lines2, Lang.Tr("No rival has an open request. Theirs are on your PC's board too."), 378f, 0f));
		}
		frame.gridContent.sizeDelta = new Vector2(frame.gridContent.sizeDelta.x, Mathf.Max(0f, num));
		if ((Object)(object)frame.scroll != (Object)null)
		{
			frame.scroll.verticalNormalizedPosition = 1f;
		}
		ShowInfo();
		RefreshStats();
	}

	private static RectTransform Card(string name, string title, float x, float y, float height)
	{
		return Card(frame.gridContent, name, title, x, y, 362f, height);
	}

	private static RectTransform Card(RectTransform parent, string name, string title, float x, float y, float width, float height)
	{
		RectTransform rectTransform = NewRect(parent, "card_" + name, x, y, width, height);
		NewImage(rectTransform, "frame", 0f, 0f, width, height, frame.cardPlate, Color.white);
		NewImage(rectTransform, "header", 0f, 0f, width, 42f, frame.cardHeaderPlate, Color.white);
		TextMeshProUGUI textMeshProUGUI = NewText(rectTransform, "title", 0f, 0f, width, 42f, FontLoader.FontRole.Lubrifont, 24f, WildNetworkStyle.CARD_TITLE, TextAlignmentOptions.Center, wrap: false);
		textMeshProUGUI.fontStyle = FontStyles.UpperCase;
		textMeshProUGUI.text = title;
		WildNetworkUI.AutoSize(textMeshProUGUI, 12f);
		return rectTransform;
	}

	/// Who fills it as two tab buttons; the water's grade as three for a water kind; count, and offer and days for the
	/// rivals, each with the game's slot plates as its minus and plus buttons; the broker's price in their place for the
	/// broker.
	/// A grade's short name for its button; the cards and the info keep the game's full name.
	private static string GradeButton(int grade)
	{
		switch (grade)
		{
		case -1:
			return Lang.Tr("Empty");
		case 0:
			return Lang.Tr("Base");
		case 1:
			return Lang.Tr("High-Quality");
		default:
			return Lang.Tr("Pure");
		}
	}

	private static float BuildTerms(float x, float y)
	{
		if (!Versus.MarketAdditions)
		{
			broker = false;
		}
		bool flag = IsWater(selectedId);
		float num2 = flag ? 78f : 0f;
		float num = (broker ? 272f : 348f) + num2;
		RectTransform parent = Card("terms", Lang.Tr("Terms"), x, y, num);
		ModeButton(parent, "rivals", 20f, 54f, Lang.Tr("Rivals"), !broker, delegate
		{
			SetBroker(value: false);
		});
		BrokerShown = Versus.MarketAdditions;
		if (Versus.MarketAdditions)
		{
			ModeButton(parent, "broker", 187f, 54f, Lang.Tr("Broker"), broker, delegate
			{
				SetBroker(value: true);
			});
		}
		if (flag)
		{
			TextMeshProUGUI textMeshProUGUI2 = NewText(parent, "grade_label", 20f, 106f, 322f, 24f, FontLoader.FontRole.Noto_Sans, 18f, WildNetworkStyle.INFO_SUBTITLE, TextAlignmentOptions.Center, wrap: false);
			textMeshProUGUI2.text = Lang.Tr("Water");
			for (int i = VersusRequests.EmptyGrade; i < VersusRequests.Grades; i++)
			{
				int which = i;
				int num3 = i - VersusRequests.EmptyGrade;
				ModeButton(parent, "grade_" + num3, 20f + (float)num3 * 82f, 132f, 74f, GradeButton(i), grade == i, delegate
				{
					SetGrade(which);
				});
			}
		}
		countText = TermRow(parent, "count", Lang.Tr("How many"), 106f + num2, delegate
		{
			SetCount(count - 1);
		}, delegate
		{
			SetCount(count + 1);
		});
		if (broker)
		{
			TextMeshProUGUI textMeshProUGUI = NewText(parent, "price_label", 20f, 182f + num2, 322f, 24f, FontLoader.FontRole.Noto_Sans, 18f, WildNetworkStyle.INFO_SUBTITLE, TextAlignmentOptions.Center, wrap: false);
			textMeshProUGUI.text = Lang.Tr("The broker's price");
			priceText = NewText(parent, "price_value", 81f, 208f + num2, 200f, 44f, FontLoader.FontRole.Noto_Sans, 22f, WildNetworkStyle.INFO_STAT_VALUE, TextAlignmentOptions.Center, wrap: false);
			WildNetworkUI.AutoSize(priceText, 12f);
			return num;
		}
		offerText = TermRow(parent, "offer", Lang.Tr("Offer"), 182f + num2, delegate
		{
			SetPercent(percent - PercentStep);
		}, delegate
		{
			SetPercent(percent + PercentStep);
		});
		daysText = TermRow(parent, "days", Lang.Tr("Days"), 258f + num2, delegate
		{
			SetDays(days - 1);
		}, delegate
		{
			SetDays(days + 1);
		});
		return num;
	}

	/// A tab plate as a button; the chosen one is pressed and off, as the window's tabs are.
	private static void ModeButton(RectTransform parent, string name, float x, float y, string label, bool chosen, Action onClick)
	{
		ModeButton(parent, name, x, y, 155f, label, chosen, onClick);
	}

	private static void ModeButton(RectTransform parent, string name, float x, float y, float width, string label, bool chosen, Action onClick)
	{
		RectTransform rectTransform = NewRect(parent, "mode_" + name, x, y, width, 40f);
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
		button.interactable = !chosen;
		button.onClick.AddListener(delegate
		{
			if ((Object)(object)EmporiumAudioPlayer.Instance != (Object)null)
			{
				EmporiumAudioPlayer.Instance.audioLampClick.Play();
			}
			onClick();
		});
		TextMeshProUGUI textMeshProUGUI = NewText(rectTransform, "label", 4f, 0f, width - 8f, 40f, FontLoader.FontRole.Lubrifont, 20f, WildNetworkStyle.TAB_TEXT, TextAlignmentOptions.Center, wrap: false);
		textMeshProUGUI.fontStyle = FontStyles.UpperCase;
		textMeshProUGUI.text = label;
		WildNetworkUI.AutoSize(textMeshProUGUI, 12f);
	}

	private static TextMeshProUGUI TermRow(RectTransform parent, string name, string label, float y, Action less, Action more)
	{
		TextMeshProUGUI textMeshProUGUI = NewText(parent, name + "_label", 20f, y, 322f, 24f, FontLoader.FontRole.Noto_Sans, 18f, WildNetworkStyle.INFO_SUBTITLE, TextAlignmentOptions.Center, wrap: false);
		textMeshProUGUI.text = label;
		StepButton(parent, name + "_less", 31f, y + 26f, "-", less);
		StepButton(parent, name + "_more", 283f, y + 26f, "+", more);
		TextMeshProUGUI textMeshProUGUI2 = NewText(parent, name + "_value", 81f, y + 26f, 200f, 44f, FontLoader.FontRole.Noto_Sans, 22f, WildNetworkStyle.INFO_STAT_VALUE, TextAlignmentOptions.Center, wrap: false);
		WildNetworkUI.AutoSize(textMeshProUGUI2, 12f);
		return textMeshProUGUI2;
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

	private static void RefreshTerms()
	{
		if ((Object)(object)countText != (Object)null)
		{
			countText.text = count.ToString(CultureInfo.InvariantCulture);
		}
		if ((Object)(object)offerText != (Object)null)
		{
			offerText.text = Lang.Trf("{0} ({1}%)", Offer.ToString(CultureInfo.InvariantCulture), percent.ToString(CultureInfo.InvariantCulture));
		}
		if ((Object)(object)daysText != (Object)null)
		{
			daysText.text = days.ToString(CultureInfo.InvariantCulture);
		}
		if ((Object)(object)priceText != (Object)null)
		{
			priceText.text = BrokerPrice.ToString(CultureInfo.InvariantCulture);
		}
	}

	/// The search card under the terms: the game's input field on a bordered plate, as its save names are edited.
	private static float BuildSearch(float x, float y)
	{
		float num = 122f;
		RectTransform parent = Card("search", Lang.Tr("Search"), x, y, num);
		searchInput = NewInput(parent, "search_input", 20f, 58f, 322f, 44f, Lang.Tr("Any item by name"));
		searchInput.SetTextWithoutNotify(searchText);
		searchInput.onValueChanged.AddListener(delegate(string v)
		{
			try
			{
				SetSearch(v);
			}
			catch (Exception e)
			{
				UiErrors.Report("requests window", e);
			}
		});
		return y + num;
	}

	/// The item cards: the shop's and the station's kinds, or what the search found, in one wide card.
	private static float BuildKindCards(bool resize = true)
	{
		Clear(kindsHost);
		slots.Clear();
		hoveredId = null;
		float num;
		if (searchText.Trim().Length == 0)
		{
			List<VsReqKind> list = VersusRequests.ShopKinds(MaxKinds);
			List<VsReqKind> list2 = VersusRequests.StationKindList(list, MaxKinds);
			if (selectedId == null || VersusRequests.KindOf(selectedId) == null)
			{
				selectedId = list.FirstOrDefault()?.Id ?? list2.FirstOrDefault()?.Id;
			}
			num = BuildKinds(Lang.Tr("In your shop"), list, 378f, 0f);
			num = Mathf.Max(num, BuildKinds(Lang.Tr("Wanted on the station"), list2, 756f, 0f));
		}
		else
		{
			List<VsReqKind> list3 = VersusRequests.Search(searchText, MaxFound);
			if (list3.Count == 0)
			{
				string text = VersusRequests.CatalogDone ? Lang.Tr("Nothing on the street goes by that name.") : Lang.Tr("Asking around...");
				num = 62f + 52f + 20f;
				RectTransform parent = Card(kindsHost, "found", Lang.Tr("Found"), 378f, 0f, 740f, num);
				TextMeshProUGUI textMeshProUGUI = NewText(parent, "line", 20f, 58f, 700f, 48f, FontLoader.FontRole.Noto_Sans, 18f, WildNetworkStyle.INFO_DESC, TextAlignmentOptions.TopLeft, wrap: true);
				textMeshProUGUI.text = text;
			}
			else
			{
				num = BuildKinds(Lang.Tr("Found"), list3, 378f, 0f, 6);
			}
		}
		if (resize)
		{
			frame.gridContent.sizeDelta = new Vector2(frame.gridContent.sizeDelta.x, Mathf.Max(0f, Mathf.Max(leftHeight, num)));
		}
		return num;
	}

	private static float BuildKinds(string title, List<VsReqKind> kinds, float x, float y, int columns = 3)
	{
		int num = Math.Max(1, (kinds.Count + columns - 1) / columns);
		float num2 = WildNetworkStyle.CardHeight(num);
		float num3 = (columns == 3) ? 362f : 740f;
		float num4 = (columns == 3) ? 108f : 118f;
		RectTransform parent = Card(kindsHost, title, title, x, y, num3, num2);
		for (int i = 0; i < num * columns; i++)
		{
			float x2 = 31f + (float)(i % columns) * num4;
			float y2 = 74f + (float)(i / columns) * 116f;
			if (i < kinds.Count)
			{
				BuildSlot(parent, kinds[i], x2, y2);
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

	/// A locked kind's icon: grey at the game's locked alpha. Its plate: dimmed.
	private static readonly Color LockedIcon = new Color(0.55f, 0.55f, 0.55f, 0.5f);

	private static readonly Color LockedPlate = new Color(0.6f, 0.6f, 0.6f, 1f);

	private static void BuildSlot(RectTransform parent, VsReqKind kind, float x, float y)
	{
		RectTransform rectTransform = NewRect(parent, "slot_" + kind.Id, x, y, 84f, 84f);
		bool flag = VersusRequests.TradeRefusal(kind.Id) == null;
		// A kind nobody's trade supplies: greyed and padlocked, as the game shows an upgrade locked for the run.
		Color color = flag ? Color.white : LockedPlate;
		NewImage(rectTransform, "frame", 0f, 0f, 84f, 84f, frame.slotFrame, color).raycastTarget = true;
		NewImage(rectTransform, "icon_bg", 6f, 6f, 72f, 72f, null, WildNetworkStyle.SLOT_ICON_BG);
		Image image = NewImage(rectTransform, "icon", 10f, 10f, 64f, 64f, kind.Icon, flag ? Color.white : LockedIcon);
		image.preserveAspect = true;
		NewImage(rectTransform, "inset", 4f, 4f, 76f, 76f, frame.slotInset, color);
		Image border = NewImage(rectTransform, "border", 0f, 0f, 84f, 84f, frame.slotBorderNormal, color);
		if (!flag && (Object)(object)frame.padlock != (Object)null)
		{
			NewImage(rectTransform, "padlock", 26f, 26f, 32f, 32f, frame.padlock, Color.white).preserveAspect = true;
		}
		RectTransform rectTransform2 = NewRect(rectTransform, "price", 14f, 72f, 56f, 22f);
		Image image2 = rectTransform2.gameObject.AddComponent<Image>();
		WildNetworkUI.ApplySprite(image2, flag ? frame.priceTagNormal : frame.priceTagUnavailable, Color.white);
		image2.raycastTarget = false;
		TextMeshProUGUI textMeshProUGUI = NewText(rectTransform2, "value", 0f, 0f, 56f, 22f, FontLoader.FontRole.Noto_Sans, 20f, flag ? WildNetworkStyle.PRICE_TAG_NORMAL_TEXT : WildNetworkStyle.PRICE_TAG_UNAVAILABLE_TEXT, TextAlignmentOptions.Center, wrap: false);
		Stretch(textMeshProUGUI.rectTransform);
		textMeshProUGUI.text = kind.Value.ToString(CultureInfo.InvariantCulture);
		float num = Mathf.Max(56f, textMeshProUGUI.preferredWidth + 12f);
		rectTransform2.sizeDelta = new Vector2(num, 22f);
		rectTransform2.anchoredPosition = new Vector2((84f - num) * 0.5f, -72f);
		WildNetworkSlot wildNetworkSlot = rectTransform.gameObject.AddComponent<WildNetworkSlot>();
		wildNetworkSlot.id = kind.Id;
		wildNetworkSlot.onClick = OnSlotClicked;
		wildNetworkSlot.onHover = OnSlotHover;
		SlotView slotView = new SlotView
		{
			Kind = kind,
			Border = border
		};
		slots.Add(slotView);
		RefreshSlot(slotView);
	}

	private static void RefreshSlot(SlotView view)
	{
		if (view != null && !((Object)(object)view.Border == (Object)null))
		{
			bool flag = view.Kind.Id == selectedId || view.Kind.Id == hoveredId;
			view.Border.sprite = (flag ? frame.slotBorderHover : frame.slotBorderNormal);
		}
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
		Choose(id);
	}

	/// A card of plain lines, for the open requests.
	private static float BuildList(string title, List<string> lines, string empty, float x, float y)
	{
		if (lines.Count == 0)
		{
			lines = new List<string> { empty };
		}
		float num = 62f + (float)lines.Count * 52f + 20f;
		RectTransform parent = Card(title, title, x, y, num);
		for (int i = 0; i < lines.Count; i++)
		{
			TextMeshProUGUI textMeshProUGUI = NewText(parent, "line" + i, 20f, 58f + (float)i * 52f, 322f, 48f, FontLoader.FontRole.Noto_Sans, 18f, WildNetworkStyle.INFO_DESC, TextAlignmentOptions.TopLeft, wrap: true);
			textMeshProUGUI.text = lines[i];
		}
		return num;
	}

	// ---- Info panel

	private static void ShowInfo()
	{
		VsReqKind kind = Kind;
		if (tab == 1 || kind == null)
		{
			frame.infoTitle.text = (tab == 1) ? Lang.Tr("Open requests") : Lang.Tr("Pick an item");
			frame.infoSubtitle.text = "";
			frame.infoDescription.text = (tab == 1) ? Lang.Tr("Fill a rival's request at your PC with the goods it asks for: the offer is paid to you and the goods go to their counter.") : (broker ? Lang.Tr("Pick what you want the broker to find, and how many.") : Lang.Tr("Pick what you want from your rivals, how many, your offer and how long it stays up."));
			Line(frame.infoCooldown, "", WildNetworkStyle.INFO_COOLDOWN);
			Line(frame.infoMessage, "", WildNetworkStyle.INFO_WARNING);
			frame.useButton.gameObject.SetActive(false);
			return;
		}
		frame.infoTitle.text = count.ToString(CultureInfo.InvariantCulture) + " " + kind.Name;
		frame.infoSubtitle.text = Lang.Trf("Worth {0} each by the game, {1} in all", kind.Value.ToString(CultureInfo.InvariantCulture), VersusRequests.Base(kind, count).ToString(CultureInfo.InvariantCulture));
		if (broker)
		{
			ShowBroker(kind);
			return;
		}
		int offer = Offer;
		int tax = Tax;
		frame.infoDescription.text = Lang.Trf("You offer {0} ({1}% of its value) for {2} day(s). The host holds the offer and pays it to the first rival who delivers; the goods come to your counter, hot ones still hot. The tax of {3} ({4}% of the offer per day, at least {5}) is not returned. If nobody delivers, the offer comes back.", offer.ToString(CultureInfo.InvariantCulture), percent.ToString(CultureInfo.InvariantCulture), days.ToString(CultureInfo.InvariantCulture), tax.ToString(CultureInfo.InvariantCulture), VersusRequests.TaxPercentPerDay.ToString(CultureInfo.InvariantCulture), VersusRequests.MinTax.ToString(CultureInfo.InvariantCulture));
		if (kind.Water && Grade == VersusRequests.EmptyGrade)
		{
			frame.infoDescription.text = Lang.Tr("Only empty ones fill it.") + " " + frame.infoDescription.text;
		}
		else if (kind.Water)
		{
			frame.infoDescription.text = Lang.Trf("Only full or almost full bottles of {0} or better, labelled as what they hold, fill it.", VersusRequests.GradeName(Grade)) + " " + frame.infoDescription.text;
		}
		string text = VersusRequests.LocalRefusal(selectedId, count, offer, days, Grade);
		Line(frame.infoCooldown, Lang.Trf("Tax {0} + offer {1}", tax.ToString(CultureInfo.InvariantCulture), offer.ToString(CultureInfo.InvariantCulture)), WildNetworkStyle.INFO_COOLDOWN);
		Line(frame.infoMessage, text ?? "", WildNetworkStyle.INFO_WARNING);
		frame.useButton.gameObject.SetActive(true);
		bool flag = text == null;
		frame.useButton.interactable = flag;
		frame.useLabel.text = Lang.Tr("Post");
		frame.usePrice.text = LocHelper.GetLocalizedUI("network_ui_cost", offer + tax);
		frame.useInnerBorder.color = (flag ? WildNetworkStyle.BUTTON_INNER : WildNetworkStyle.BUTTON_INNER_UNAVAILABLE);
		frame.useLabel.color = (flag ? WildNetworkStyle.BUTTON_TEXT : WildNetworkStyle.WithAlpha(WildNetworkStyle.BUTTON_TEXT, 0.3f));
		frame.usePrice.color = (flag ? WildNetworkStyle.BUTTON_TEXT : WildNetworkStyle.BUTTON_TEXT_UNAVAILABLE);
	}

	/// The broker's terms: the price for the count, paid now, and the goods tomorrow morning.
	private static void ShowBroker(VsReqKind kind)
	{
		int price = BrokerPrice;
		frame.infoDescription.text = Lang.Trf("The broker finds what nobody on the street will sell. Pay {0} now and the goods are on your counter tomorrow morning.", price.ToString(CultureInfo.InvariantCulture));
		if (VersusRequests.BrokerUses > 0)
		{
			frame.infoDescription.text = frame.infoDescription.text + " " + Lang.Tr("The broker's price rises with each order this week.");
		}
		string text = VersusRequests.LocalBrokerRefusal(selectedId, count, Grade);
		Line(frame.infoCooldown, Lang.Tr("Arrives tomorrow morning"), WildNetworkStyle.INFO_COOLDOWN);
		Line(frame.infoMessage, text ?? "", WildNetworkStyle.INFO_WARNING);
		frame.useButton.gameObject.SetActive(true);
		bool flag = text == null;
		frame.useButton.interactable = flag;
		frame.useLabel.text = Lang.Tr("Order");
		frame.usePrice.text = LocHelper.GetLocalizedUI("network_ui_cost", price);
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
		frame.favorLabel.text = Lang.Tr("Your open requests");
		frame.favorValue.text = VersusRequests.MyOpen.ToString(CultureInfo.InvariantCulture) + " / " + VersusRequests.MaxOpen.ToString(CultureInfo.InvariantCulture);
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

	/// The game's own input field (as NewGameUIElements makes it) on a bordered plate, with a hint while empty.
	private static TMP_InputField NewInput(Transform parent, string name, float x, float y, float width, float height, string hint)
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
		textMeshProUGUI.text = hint;
		TextMeshProUGUI textMeshProUGUI2 = NewText(rectTransform, "Text", 0f, 0f, width - 24f, height, FontLoader.FontRole.Noto_Sans, 20f, WildNetworkStyle.INFO_STAT_VALUE, TextAlignmentOptions.MidlineLeft, wrap: false);
		TMP_InputField tMP_InputField = gameObject.AddComponent<TMP_InputField>();
		tMP_InputField.targetGraphic = image;
		tMP_InputField.textViewport = rectTransform;
		tMP_InputField.textComponent = textMeshProUGUI2;
		tMP_InputField.placeholder = textMeshProUGUI;
		tMP_InputField.fontAsset = textMeshProUGUI2.font;
		tMP_InputField.pointSize = 20f;
		tMP_InputField.lineType = TMP_InputField.LineType.SingleLine;
		tMP_InputField.characterLimit = 40;
		tMP_InputField.customCaretColor = true;
		tMP_InputField.caretColor = WildNetworkStyle.INFO_STAT_VALUE;
		tMP_InputField.selectionColor = WildNetworkStyle.WithAlpha(WildNetworkStyle.INFO_COOLDOWN, 0.35f);
		tMP_InputField.transition = Selectable.Transition.None;
		gameObject.AddComponent<TMPInputFieldLocalizer>().fontRole = FontLoader.FontRole.Noto_Sans;
		gameObject.SetActive(true);
		return tMP_InputField;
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
