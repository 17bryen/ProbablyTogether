using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ProbablyTogether.Systems;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ProbablyTogether.UI;

/// The lobby screen, on the game's new-game panel like the host screens: the shop's name, the host's settings,
/// the players' table, and the panel's own button as Ready, Unready or Start.
/// The table is built once for its rows and its cells change in place, so a state that changed nothing draws nothing.
internal static partial class HostPanels
{
	internal const string LobbyWindow = "bellun_probably_together.lobby";

	private const float RowHeight = 46f;

	private const float TableTop = 290f;

	private const float StatusX = Left;

	private const float NameX = Left + 150f;

	private const float TradeX = Left + 500f;

	private const float PerksX = Left + 630f;

	private const float TradeCell = 120f;

	private const float PerksCell = 344f;

	private const float IconBox = 32f;

	/// The trade icons are 19 px: twice that.
	private const float TradeIconBox = 38f;

	/// The gap between perk icons: the perk screen's 12 between its 64 slots, at the table's half size.
	private const float IconGap = 6f;

	/// The game's own perk tooltip, made for the lobby screen; the trade's shows in it too.
	private static NewGamePerkTooltip lobbyTip;

	private static readonly FieldInfo tipCost = AccessTools.Field(typeof(NewGamePerkTooltip), "costText");

	/// One row of the table and what its cells show now.
	private sealed class LobbyRow
	{
		public CanvasGroup Group;

		public TextMeshProUGUI Status;

		public TextMeshProUGUI Name;

		public RectTransform Trade;

		public RectTransform Perks;

		public string TradeShown;

		public string PerksShown;

		/// The trade and perks cells' clicks, for the player's own row; null for the others.
		public Action TradeClick;

		public Action PerksClick;
	}

	private static Panel lobby;

	private static RectTransform lobbyTable;

	private static string lobbyRowsKey;

	private static readonly List<LobbyRow> lobbyRows = new List<LobbyRow>();

	private static NewGameCommonButton lobbyDifficulty;

	private static NewGameCommonButton lobbyChange;

	private const string InviteButton = "bellun_probably_together_invite_friends";

	private static GameObject lobbyInvite;

	private static TextMeshProUGUI lobbyMode;

	private static TextMeshProUGUI lobbyForced;

	internal static bool LobbyOpen => lobby != null && lobby.Window != null && lobby.Window.IsAlive;

	private const float InviteWidth = 260f;

	/// The invite button sits under the last player of the list.
	private static float InviteY(int players)
	{
		return TableTop + players * RowHeight + 8f;
	}

	/// The invite button shows once the shop's Steam lobby is there.
	internal static void ShowInvite(bool on)
	{
		if ((Object)(object)lobbyInvite != (Object)null && lobbyInvite.activeSelf != on)
		{
			lobbyInvite.SetActive(on);
		}
	}

	internal static void OpenLobby(Action onContinue, Action onClosed)
	{
		Close(ref lobby);
		ForgetTable();
		Panel p = Open(LobbyWindow, "", onContinue);
		lobby = p;
		lobbyMode = Label(p, "mode", 132f, "", 20f, dim: true);
		lobbyDifficulty = NewGameCommonButton.Build(p.Frame, p.Body, "bellun_probably_together_difficulty", Left, 176f, 300f, 40f, "", (UnityAction)delegate
		{
			NewGameUIElements.PlayClick();
			Lobby.OpenDifficulty();
		});
		lobbyChange = NewGameCommonButton.Build(p.Frame, p.Body, "bellun_probably_together_change_save", Left + 654f, 124f, 320f, 40f, Lang.Tr("Change save"), (UnityAction)delegate
		{
			NewGameUIElements.PlayClick();
			HostFlow.ChangeSave();
		});
		Checkbox(p, "forcetrade", 180f, Lang.Tr("Force random trades"), on: false, Left + 330f, 300f);
		Checkbox(p, "forceperks", 180f, Lang.Tr("Force random perks"), on: false, Left + 654f, 320f);
		p.Checks["forcetrade"].Changed = delegate
		{
			LobbyNet.SetForce(p.Checks["forcetrade"].On, p.Checks["forceperks"].On);
		};
		p.Checks["forceperks"].Changed = p.Checks["forcetrade"].Changed;
		NewGameCommonButton inviteButton = NewGameCommonButton.Build(p.Frame, p.Body, InviteButton, NameX, InviteY(1), InviteWidth, 40f, Lang.Tr("Invite friends"), (UnityAction)delegate
		{
			NewGameUIElements.PlayClick();
			SteamLobby.Invite();
		});
		lobbyInvite = inviteButton.button.gameObject;
		lobbyInvite.SetActive(SteamLobby.CanInvite);
		Rule(p, "rule1", 236f);
		Label(p, "hstatus", 252f, Lang.Tr("Status"), 18f, dim: true, 30f, wrap: false, StatusX, 140f);
		Label(p, "hname", 252f, Lang.Tr("Player"), 18f, dim: true, 30f, wrap: false, NameX, 330f);
		Label(p, "htrade", 252f, Lang.Tr("Trade"), 18f, dim: true, 30f, wrap: false, TradeX, TradeCell).alignment = TextAlignmentOptions.Midline;
		Label(p, "hperks", 252f, Lang.Tr("Perks"), 18f, dim: true, 30f, wrap: false, PerksX, 344f);
		lobbyForced = Label(p, "forced", 640f, "", 18f, dim: true, 120f, wrap: true);
		lobbyForced.color = NewGameStyle.WARNING;
		lobbyTip = NewGamePerkTooltip.Create(p.Frame, p.Window.root.transform, null);
		p.Window.onClose = delegate
		{
			if (lobby == p)
			{
				lobby = null;
				ForgetTable();
				onClosed?.Invoke();
			}
		};
		p.Window.Show();
	}

	private static void ForgetTable()
	{
		lobbyTable = null;
		lobbyRowsKey = null;
		lobbyRows.Clear();
	}

	/// An invisible hit area over a cell of the table: a click on it, or on what it shows, runs the action,
	/// and a hover lights a thin line under what it shows. Returns the area; what the cell shows goes in it.
	private static RectTransform Cell(RectTransform parent, string name, float x, float width, Action onClick)
	{
		Image image = NewGameUIElements.NewImage(parent, name, x, -3f, width, 36f, null, Color.clear, raycast: true);
		Image cue = NewGameUIElements.NewImage(image.rectTransform, "cue", 0f, 35f, width, 1f, null, NewGameStyle.DIFF_CHECKBOX_BORDER_HOVER);
		cue.gameObject.SetActive(false);
		WildNetworkSlot wildNetworkSlot = image.gameObject.AddComponent<WildNetworkSlot>();
		wildNetworkSlot.id = name;
		wildNetworkSlot.onClick = delegate
		{
			onClick();
		};
		wildNetworkSlot.onHover = delegate(string _, bool entering)
		{
			if ((Object)(object)cue != (Object)null)
			{
				cue.gameObject.SetActive(entering);
			}
		};
		return image.rectTransform;
	}

	/// The cell's click, as a cell's own icons pass it on: they catch the click before the cell.
	private static Action Clicks(Action onClick)
	{
		return delegate
		{
			NewGameUIElements.PlayClick();
			onClick();
		};
	}

	/// The hover line spans what the cell shows, from x for width.
	private static void Cue(RectTransform cell, float x, float width)
	{
		Transform transform = cell.Find("cue");
		if ((Object)(object)transform != (Object)null)
		{
			WildNetworkUI.SetRect((RectTransform)transform, x, 35f, width, 1f);
		}
	}

	/// A hover over a shown icon: the game's perk tooltip, and the cell's click.
	private static void Hover(GameObject target, Action onClick, Action show)
	{
		WildNetworkSlot wildNetworkSlot = target.AddComponent<WildNetworkSlot>();
		wildNetworkSlot.id = target.name;
		wildNetworkSlot.onClick = delegate
		{
			onClick?.Invoke();
		};
		wildNetworkSlot.onHover = delegate(string _, bool entering)
		{
			if (entering)
			{
				show();
			}
			else
			{
				HideTip();
			}
		};
	}

	/// Shows the perk tooltip for perk; cost, if given, takes the place of its point cost, in color.
	private static void ShowTip(StartingPerk perk, string cost, Color color)
	{
		if ((Object)(object)lobbyTip == (Object)null || perk == null)
		{
			return;
		}
		lobbyTip.Show(perk, null);
		TextMeshProUGUI textMeshProUGUI = tipCost?.GetValue(lobbyTip) as TextMeshProUGUI;
		if ((Object)(object)textMeshProUGUI != (Object)null)
		{
			if (cost != null)
			{
				textMeshProUGUI.text = cost;
			}
			textMeshProUGUI.color = color;
		}
	}

	private static void HideTip()
	{
		if ((Object)(object)lobbyTip != (Object)null)
		{
			lobbyTip.Hide();
		}
	}

	/// A trade in the perk tooltip's frame: its title, its tag where the cost goes, then its description
	/// and what it starts with, a bullet each, as the trade screen lists them.
	private static void ShowTradeTip(StartingScenario scenario)
	{
		List<string> list = new List<string>();
		string tag = "";
		try
		{
			list.Add(scenario.GetDescription() ?? "");
			list.AddRange(scenario.GetStartWith() ?? new List<string>());
			tag = scenario.GetTag() ?? "";
		}
		catch
		{
		}
		StartingPerk perk = new StartingPerk
		{
			id = "bellun_probably_together_trade_" + scenario.id,
			rawName = scenario.GetTitle(),
			rawDescription = string.Join("\n", list.Select((string x) => (x ?? "").Replace('\n', ' ')))
		};
		ShowTip(perk, tag, NewGameStyle.TagColor(scenario.tagTone));
	}

	internal static void CloseLobby()
	{
		Close(ref lobby);
		ForgetTable();
	}

	internal static void LobbyShow(bool show)
	{
		if (!LobbyOpen)
		{
			return;
		}
		if (show)
		{
			lobby.Window.Show();
		}
		else
		{
			HideTip();
			lobby.Window.Hide();
		}
	}

	internal static void LobbyNote(string text)
	{
		Note(lobby, text);
	}

	/// Draws the lobby's state: host is this copy's own player hosting; me its player id.
	internal static void DrawLobby(MsgLobby m, int me, bool host)
	{
		if (!LobbyOpen || m == null)
		{
			return;
		}
		Panel p = lobby;
		p.Frame.headerTitle.text = string.IsNullOrEmpty(m.name) ? Lang.Tr("Your shop") : m.name;
		lobbyMode.text = (m.versus ? Lang.Tr("Rival Shops") : Lang.Tr("Co-op")) + (m.loaded ? (" | " + Lang.Tr("A saved shop")) : "");
		bool flag = !host || m.loaded;
		if (lobbyChange != null)
		{
			lobbyChange.button.gameObject.SetActive(host && HostFlow.Active);
		}
		p.Checks["forcetrade"].Set(m.forceTrade);
		p.Checks["forceperks"].Set(m.forcePerks);
		p.Checks["forcetrade"].Lock(flag);
		p.Checks["forceperks"].Lock(flag);
		if (lobbyDifficulty != null)
		{
			lobbyDifficulty.label.text = Lang.Trf("Difficulty: {0}", Lobby.DifficultyName(m.difficulty));
			lobbyDifficulty.button.interactable = !flag;
			GameObject gameObject = lobbyDifficulty.button.gameObject;
			(gameObject.GetComponent<CanvasGroup>() ?? gameObject.AddComponent<CanvasGroup>()).alpha = flag ? 0.6f : 1f;
		}
		List<string> list = new List<string>();
		if (m.forceTrade)
		{
			list.Add(Lang.Tr("Every player's trade will be drawn at random."));
		}
		if (m.forcePerks)
		{
			list.Add(Lang.Tr("Every player's perks will be drawn at random."));
		}
		lobbyForced.text = string.Join("\n", list);
		string text = string.Join(";", m.players.Select((LobbyPlayer x) => x.id + "/" + x.steam + "/" + (Editable(x, me) ? "1" : "0")));
		if ((Object)(object)lobbyTable == (Object)null || text != lobbyRowsKey)
		{
			BuildTable(p, m, me);
			lobbyRowsKey = text;
		}
		if ((Object)(object)lobbyInvite != (Object)null)
		{
			WildNetworkUI.SetRect((RectTransform)lobbyInvite.transform, NameX, InviteY(m.players.Count), InviteWidth, 40f);
		}
		for (int i = 0; i < m.players.Count && i < lobbyRows.Count; i++)
		{
			DrawRow(p, lobbyRows[i], m.players[i], m, me);
		}
		LobbyPlayer lobbyPlayer = m.players.FirstOrDefault((LobbyPlayer x) => x.id == me && me != 0);
		string text2 = (host && LobbyNet.AllReady) ? Lang.Tr("Start") : ((lobbyPlayer != null && lobbyPlayer.ready) ? Lang.Tr("Unready") : Lang.Tr("Ready"));
		if (p.Frame.continueLabel.text != text2)
		{
			ContinueSays(p, text2);
		}
	}

	/// The player's own cells open the game's trade and perk screens.
	private static bool Editable(LobbyPlayer player, int me)
	{
		return player.id == me && me != 0 && !player.locked && !player.offline;
	}

	/// The rows' frames, empty: their cells are drawn next.
	private static void BuildTable(Panel p, MsgLobby m, int me)
	{
		if ((Object)(object)lobbyTable != (Object)null)
		{
			Object.Destroy(lobbyTable.gameObject);
		}
		lobbyRows.Clear();
		RectTransform body = p.Body;
		lobbyTable = NewGameUIElements.NewRect(body, "bellun_probably_together_table", 0f, 0f, body.rect.width, body.rect.height);
		float num = TableTop;
		int num2 = 0;
		foreach (LobbyPlayer player in m.players)
		{
			string text = "row" + num2++;
			RectTransform rectTransform = NewGameUIElements.NewRect(lobbyTable, text, 0f, num, body.rect.width, RowHeight);
			LobbyRow lobbyRow = new LobbyRow
			{
				Group = rectTransform.gameObject.AddComponent<CanvasGroup>()
			};
			lobbyRow.Status = NewGameUIElements.NewText(p.Frame, rectTransform, "status", StatusX, 0f, 140f, 30f, FontLoader.FontRole.Noto_Sans, 20f, NewGameStyle.WARNING_DANGER, TextAlignmentOptions.MidlineLeft, wrap: false);
			lobbyRow.Name = NewGameUIElements.NewText(p.Frame, rectTransform, "name", NameX, 0f, 330f, 30f, FontLoader.FontRole.Noto_Sans, 20f, NewGameStyle.START_WITH, TextAlignmentOptions.MidlineLeft, wrap: false);
			lobbyRow.Name.overflowMode = TextOverflowModes.Ellipsis;
			if (Editable(player, me))
			{
				lobbyRow.TradeClick = Clicks(Lobby.OnTradeCellClicked);
				lobbyRow.PerksClick = Clicks(Lobby.OnPerksCellClicked);
				lobbyRow.Trade = Cell(rectTransform, "tradecell", TradeX, TradeCell, lobbyRow.TradeClick);
				lobbyRow.Perks = Cell(rectTransform, "perkscell", PerksX, PerksCell, lobbyRow.PerksClick);
			}
			else
			{
				lobbyRow.Trade = NewGameUIElements.NewRect(rectTransform, "trade", TradeX, -3f, TradeCell, 36f);
				lobbyRow.Perks = NewGameUIElements.NewRect(rectTransform, "perks", PerksX, -3f, PerksCell, 36f);
			}
			lobbyRows.Add(lobbyRow);
			num += RowHeight;
		}
	}

	private static void DrawRow(Panel p, LobbyRow row, LobbyPlayer player, MsgLobby m, int me)
	{
		row.Group.alpha = player.offline ? 0.55f : 1f;
		row.Name.text = Kit.Name(player.name) + ((player.id == me && me != 0) ? (" " + Lang.Tr("(you)")) : "");
		row.Status.text = player.offline ? Lang.Tr("Offline") : (player.ready ? Lang.Tr("Ready") : Lang.Tr("Not Ready"));
		row.Status.color = player.offline ? NewGameStyle.PERK_LOCKED : (player.ready ? NewGameStyle.TAG_POSITIVE : NewGameStyle.WARNING_DANGER);
		string text = Lobby.TradeKey(player, m);
		if (text != row.TradeShown)
		{
			row.TradeShown = text;
			Clear(row.Trade);
			DrawTrade(p, row, text);
		}
		string text2 = Lobby.PerksKey(player, m);
		if (text2 != row.PerksShown)
		{
			row.PerksShown = text2;
			Clear(row.Perks);
			DrawPerks(p, row, player, text2);
		}
	}

	/// Only what this code put in a cell; the hover line stays.
	private static void Clear(RectTransform cell)
	{
		for (int num = cell.childCount - 1; num >= 0; num--)
		{
			Transform child = cell.GetChild(num);
			if (child.name.StartsWith("shown", StringComparison.Ordinal))
			{
				Object.Destroy(child.gameObject);
			}
		}
	}

	/// A mark in a cell instead of an icon, at x: "?" for a random choice, "-" for none.
	private static void Mark(Panel p, RectTransform cell, float x, string text, string tooltip, Color color)
	{
		TextMeshProUGUI textMeshProUGUI = NewGameUIElements.NewText(p.Frame, cell, "shown_mark", x, 2f, IconBox, IconBox, FontLoader.FontRole.Noto_Sans, 24f, color, TextAlignmentOptions.Center, wrap: false);
		textMeshProUGUI.text = text;
		textMeshProUGUI.raycastTarget = true;
		NewGameUIElements.SetTooltip(textMeshProUGUI.gameObject, tooltip);
		Cue(cell, x, IconBox);
	}

	/// A pixel-art icon as big as fits the box, at whole steps when it grows; centred in it.
	private static void Fit(Image image, float x, float y, float box)
	{
		if ((Object)(object)image.sprite == (Object)null)
		{
			return;
		}
		float width = image.sprite.rect.width;
		float height = image.sprite.rect.height;
		float num = box / Mathf.Max(1f, Mathf.Max(width, height));
		if (num >= 1f)
		{
			num = Mathf.Floor(num);
		}
		float num2 = width * num;
		float num3 = height * num;
		WildNetworkUI.SetRect(image.rectTransform, x + Mathf.Floor((box - num2) / 2f), y + Mathf.Floor((box - num3) / 2f), num2, num3);
		image.preserveAspect = false;
		image.type = Image.Type.Simple;
	}

	private static readonly Dictionary<Sprite, Sprite> lightIcons = new Dictionary<Sprite, Sprite>();

	/// Trade icons are dark shapes made for the trade strip's light slot: a copy of the shape in the panel's light ink.
	private static Sprite LightIcon(Sprite sprite)
	{
		if ((Object)(object)sprite == (Object)null)
		{
			return null;
		}
		if (lightIcons.TryGetValue(sprite, out var value) && (Object)(object)value != (Object)null)
		{
			return value;
		}
		Sprite sprite2 = sprite;
		RenderTexture active = RenderTexture.active;
		RenderTexture temporary = null;
		try
		{
			Texture2D texture = sprite.texture;
			temporary = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32);
			Graphics.Blit(texture, temporary);
			RenderTexture.active = temporary;
			Rect textureRect = sprite.textureRect;
			int num = Mathf.RoundToInt(textureRect.width);
			int num2 = Mathf.RoundToInt(textureRect.height);
			Texture2D texture2D = new Texture2D(num, num2, TextureFormat.RGBA32, mipChain: false);
			texture2D.ReadPixels(new Rect(textureRect.x, textureRect.y, num, num2), 0, 0);
			Color[] pixels = texture2D.GetPixels();
			Color sTART_WITH = NewGameStyle.START_WITH;
			for (int i = 0; i < pixels.Length; i++)
			{
				pixels[i] = new Color(sTART_WITH.r, sTART_WITH.g, sTART_WITH.b, pixels[i].a);
			}
			texture2D.SetPixels(pixels);
			texture2D.filterMode = FilterMode.Point;
			texture2D.Apply();
			sprite2 = Sprite.Create(texture2D, new Rect(0f, 0f, num, num2), new Vector2(0.5f, 0.5f), sprite.pixelsPerUnit);
			sprite2.name = sprite.name + "_light";
		}
		catch (Exception ex)
		{
			Log.Warn("ui: lobby: the trade icon could not be lightened: " + ex.Message);
		}
		finally
		{
			RenderTexture.active = active;
			if ((Object)(object)temporary != (Object)null)
			{
				RenderTexture.ReleaseTemporary(temporary);
			}
		}
		lightIcons[sprite] = sprite2;
		return sprite2;
	}

	/// The one trade icon, centred in the column under its header, raw as the trade strip draws it.
	private static void DrawTrade(Panel p, LobbyRow row, string trade)
	{
		RectTransform cell = row.Trade;
		float num = Mathf.Floor((TradeCell - IconBox) / 2f);
		if (trade == Lobby.RandomKey)
		{
			Mark(p, cell, num, "?", Lang.Tr("Random"), NewGameStyle.BULLET);
			return;
		}
		StartingScenario startingScenario = null;
		if (Enum.TryParse<NewGameData.StartType>(trade ?? "", ignoreCase: true, out var result) && (int)result != 0)
		{
			startingScenario = StartingScenario.GetByStartType(result);
		}
		// The load screen's trade icon reads on a dark panel; the trade strip's needs its light slot.
		Sprite sprite = (startingScenario != null && (Object)(object)IconProvider.Instance != (Object)null) ? IconProvider.Instance.GetIcon(result, startingScenario.id) : null;
		if ((Object)(object)sprite == (Object)null && startingScenario != null)
		{
			sprite = TradeIcon(startingScenario);
		}
		if ((Object)(object)sprite == (Object)null)
		{
			Mark(p, cell, num, "-", (startingScenario?.GetTitle() ?? trade) ?? "", NewGameStyle.DESCRIPTION);
			return;
		}
		float num2 = Mathf.Floor((TradeCell - TradeIconBox) / 2f);
		Image image = NewGameUIElements.NewImage(cell, "shown_icon", num2, -1f, TradeIconBox, TradeIconBox, LightIcon(sprite), Color.white, raycast: true);
		Fit(image, num2, -1f, TradeIconBox);
		Hover(image.gameObject, row.TradeClick, delegate
		{
			ShowTradeTip(startingScenario);
		});
		Cue(cell, num, IconBox);
	}

	/// The perk icons in a row, spaced as on the perk screen and tinted as it tints them; closer only if they don't fit.
	private static void DrawPerks(Panel p, LobbyRow row, LobbyPlayer player, string key)
	{
		RectTransform cell = row.Perks;
		if (key == Lobby.RandomKey)
		{
			Mark(p, cell, 0f, "?", Lang.Tr("Random"), NewGameStyle.BULLET);
			return;
		}
		List<StartingPerk> list = (player.perks ?? new List<string>()).Select(Systems.Perks.Def).Where((StartingPerk x) => x != null).ToList();
		if (list.Count == 0)
		{
			Mark(p, cell, 0f, "-", Lang.Tr("No perks"), NewGameStyle.DESCRIPTION);
			return;
		}
		float num = Mathf.Min(IconBox + IconGap, (PerksCell - IconBox) / Mathf.Max(1f, (float)(list.Count - 1)));
		for (int i = 0; i < list.Count; i++)
		{
			StartingPerk startingPerk = list[i];
			float x = Mathf.Floor((float)i * num);
			Image image = NewGameUIElements.NewImage(cell, "shown_perk" + i, x, 2f, IconBox, IconBox, StartingPerkIconLoader.GetIcon(startingPerk), NewGameStyle.PerkColor(startingPerk.type), raycast: true);
			Fit(image, x, 2f, IconBox);
			Hover(image.gameObject, row.PerksClick, delegate
			{
				ShowTip(startingPerk, null, NewGameStyle.PERK_TOOLTIP_COST);
			});
		}
		Cue(cell, 0f, Mathf.Floor((float)(list.Count - 1) * num) + IconBox);
	}
}

/// The lobby screen's behaviour for the host and for a player in it.
internal static class Lobby
{
	/// The host is on the game's difficulty screen, opened from the lobby.
	internal static bool PickingDifficulty;

	private static string difficultyBefore;

	private static bool closing;

	internal static int Opened;

	/// The host is asked whether to leave the lobby: the screen stays closed meanwhile.
	internal static bool Held;

	internal static bool Up => HostPanels.LobbyOpen;

	internal static string DifficultyName(string id)
	{
		try
		{
			string text = Difficulty.Get(id)?.GetTitle();
			if (!string.IsNullOrEmpty(text))
			{
				return text;
			}
		}
		catch
		{
		}
		return string.IsNullOrEmpty(id) ? Lang.Tr("As saved") : id;
	}

	/// What a cell shows for a choice left to the draw.
	internal const string RandomKey = "?";

	/// What the row's trade cell shows: RandomKey, else the trade.
	internal static string TradeKey(LobbyPlayer p, MsgLobby m)
	{
		if (!p.locked && (p.randomTrade || m.forceTrade))
		{
			return RandomKey;
		}
		return p.trade ?? "";
	}

	/// What the row's perks cell shows: RandomKey, else the perks.
	internal static string PerksKey(LobbyPlayer p, MsgLobby m)
	{
		if (!p.locked && (p.randomPerks || m.forcePerks))
		{
			return RandomKey;
		}
		return string.Join(",", p.perks ?? new List<string>());
	}

	/// The lobby's state changed: open, redraw or close the screen.
	internal static void Refresh()
	{
		try
		{
			MsgLobby view = LobbyNet.View;
			if (view == null || LobbyNet.ClientStarting || !Ui.AtMenu)
			{
				Closed();
				return;
			}
			if (Held)
			{
				return;
			}
			if (!Up)
			{
				HostPanels.OpenLobby(Pressed, WindowClosed);
				Opened++;
				Log.Info("ui: the lobby is up (" + (LobbyNet.Hosting ? "host" : "player") + ")");
			}
			HostPanels.DrawLobby(view, LobbyNet.Me, LobbyNet.Hosting);
			if (PickingDifficulty)
			{
				DifficultyLook(opened: false);
			}
			if (Picking.Length > 0)
			{
				LobbyPlayer mine = LobbyNet.Mine;
				if (mine == null || mine.locked)
				{
					ClosePick();
				}
				else
				{
					RefreshPicks();
				}
			}
		}
		catch (Exception ex)
		{
			UiErrors.Report("lobby", ex);
		}
	}

	/// Closes the screen without leaving: the shop starts, or the lobby is gone.
	internal static void Closed()
	{
		if (Picking.Length > 0)
		{
			ClosePick(back: false);
		}
		if (!Up)
		{
			return;
		}
		closing = true;
		try
		{
			HostPanels.CloseLobby();
		}
		finally
		{
			closing = false;
		}
	}

	/// A player closing the screen (Back, Escape) leaves the shop; the host's Back is the host flow's.
	private static void WindowClosed()
	{
		if (closing || LobbyNet.Hosting || PickingDifficulty || LobbyNet.View == null)
		{
			return;
		}
		Log.Info("ui: left the lobby");
		Net.Disconnect();
	}

	/// The panel's button: Ready and Unready, and Start for the host once everyone is ready.
	private static void Pressed()
	{
		LobbyPlayer mine = LobbyNet.Mine;
		if (mine == null)
		{
			return;
		}
		if (LobbyNet.Hosting && LobbyNet.AllReady)
		{
			HostFlow.LobbyStart();
			return;
		}
		LobbyNet.SetReady(!mine.ready);
	}

	private const string SpecWindow = "new_game_specialization";

	private const string PerkWindow = "new_game_perks";

	/// The game's screen up over the lobby for the player's own choice: "trade", "perks", or "".
	internal static string Picking = "";

	internal static bool PickingTrade => Picking == "trade";

	internal static bool PickingPerks => Picking == "perks";

	/// Choices sent from the game's screens.
	internal static int Choices;

	private static bool pickClosing;

	private static readonly FieldInfo startingGameField = AccessTools.Field(typeof(NewGamePerksUI), "startingGame");

	private static readonly MethodInfo showScenario = AccessTools.Method(typeof(NewGameSpecializationUI), "ShowScenario", Type.EmptyTypes, (Type[])null);

	private static readonly MethodInfo refreshStrip = AccessTools.Method(typeof(NewGameSpecializationUI), "RefreshStrip", Type.EmptyTypes, (Type[])null);

	private static readonly MethodInfo rebuildPerks = AccessTools.Method(typeof(NewGamePerksUI), "Rebuild", Type.EmptyTypes, (Type[])null);

	private static CustomUIWindow Window(string id)
	{
		try
		{
			CustomUIWindow customUIWindow = CustomUIManager.Instance?.GetWindow(id);
			return (customUIWindow != null && customUIWindow.IsAlive) ? customUIWindow : null;
		}
		catch
		{
			return null;
		}
	}

	private static bool CanPick(out LobbyPlayer mine)
	{
		mine = LobbyNet.Mine;
		return mine != null && !mine.locked && !mine.offline && Picking.Length == 0 && !PickingDifficulty && Up && LobbyNet.View != null && !LobbyNet.ClientStarting && (Object)(object)NewGameData.Instance != (Object)null;
	}

	/// The player's own trade cell: the game's trade screen over the lobby.
	internal static void OnTradeCellClicked()
	{
		if (!CanPick(out var mine))
		{
			return;
		}
		try
		{
			NewGameData instance = NewGameData.Instance;
			if (Enum.TryParse<NewGameData.StartType>(mine.trade ?? "", ignoreCase: true, out var result) && (int)result != 0)
			{
				instance.startType = result;
				instance.startScenarioId = StartingScenario.GetByStartType(result)?.id ?? "";
			}
			Picking = "trade";
			RandomBoxes.LobbyTrade = mine.randomTrade;
			HostPanels.LobbyNote("");
			HostPanels.LobbyShow(show: false);
			NewGameSpecializationUI.Open();
			CustomUIWindow customUIWindow = Window(SpecWindow);
			NewGameSpecializationFrame frame = (customUIWindow != null) ? customUIWindow.root.GetComponent<NewGameSpecializationFrame>() : null;
			if ((Object)(object)frame == (Object)null)
			{
				throw new InvalidOperationException("the game's trade screen did not open");
			}
			frame.continueButton.onClick.RemoveAllListeners();
			frame.continueButton.onClick.AddListener(TradeContinue);
			// Back and Escape close it: the lobby comes back with nothing changed.
			Action before = customUIWindow.onClose;
			customUIWindow.onClose = delegate
			{
				before?.Invoke();
				PickClosed();
			};
			RefreshPicks();
			Log.Info("ui: lobby: the trade screen is up (" + mine.trade + (mine.randomTrade ? ", random" : "") + ")");
		}
		catch (Exception ex)
		{
			Log.Warn("ui: lobby: the trade screen could not be used: " + ex.Message);
			Picking = "";
			HostPanels.LobbyShow(show: true);
		}
	}

	/// The player's own perks cell: the game's perk screen over the lobby.
	internal static void OnPerksCellClicked()
	{
		if (!CanPick(out var mine))
		{
			return;
		}
		try
		{
			NewGameData instance = NewGameData.Instance;
			Picking = "perks";
			RandomBoxes.LobbyPerks = mine.randomPerks;
			HostPanels.LobbyNote("");
			HostPanels.LobbyShow(show: false);
			NewGamePerksUI.Open();
			CustomUIWindow customUIWindow = Window(PerkWindow);
			NewGamePerksFrame frame = (customUIWindow != null) ? customUIWindow.root.GetComponent<NewGamePerksFrame>() : null;
			if ((Object)(object)frame == (Object)null)
			{
				throw new InvalidOperationException("the game's perk screen did not open");
			}
			// The game empties the selection of a player without a finished run; the lobby's choice goes back in.
			instance.startingPerks = instance.startingPerks ?? new List<StartingPerk>();
			instance.startingPerks.Clear();
			if (!RandomBoxes.PerksOn)
			{
				instance.startingPerks.AddRange(mine.perks.Select(Perks.Def).Where((StartingPerk x) => x != null && LobbyNet.PerkLock(LobbyNet.View, x.id, LobbyNet.Me) == null));
			}
			frame.continueButton.onClick.RemoveAllListeners();
			frame.continueButton.onClick.AddListener(PerksContinue);
			// The game's own close goes back to the trade screen unless a game starts: here it goes to the lobby.
			Action before = customUIWindow.onClose;
			customUIWindow.onClose = delegate
			{
				startingGameField?.SetValue(null, true);
				before?.Invoke();
				PickClosed();
			};
			PerkScreens.Unlock();
			RefreshPicks();
			Log.Info("ui: lobby: the perk screen is up ([" + string.Join(", ", mine.perks) + "]" + (mine.randomPerks ? ", random" : "") + ")");
		}
		catch (Exception ex)
		{
			Log.Warn("ui: lobby: the perk screen could not be used: " + ex.Message);
			Picking = "";
			HostPanels.LobbyShow(show: true);
		}
	}

	private static void TradeContinue()
	{
		try
		{
			LobbyPlayer mine = LobbyNet.Mine;
			StartingScenario selected = NewGameSpecializationUI.Selected;
			bool tradeOn = RandomBoxes.TradeOn;
			if (mine == null || (!tradeOn && (selected == null || TradeLock(selected.startType.ToString()) != null)))
			{
				return;
			}
			NewGameUIElements.PlayClick();
			string text = tradeOn ? mine.trade : selected.startType.ToString();
			Choices++;
			LobbyNet.SetChoice(text, mine.perks.ToList(), RandomBoxes.LobbyTrade, mine.randomPerks);
			Log.Info("ui: lobby: trade " + (RandomBoxes.LobbyTrade ? "at random" : text));
			ClosePick();
		}
		catch (Exception ex)
		{
			Log.Warn("ui: lobby: Continue on the trade screen threw: " + ex.Message);
		}
	}

	private static void PerksContinue()
	{
		try
		{
			LobbyPlayer mine = LobbyNet.Mine;
			if (mine == null)
			{
				return;
			}
			List<string> list = mine.perks.ToList();
			if (!RandomBoxes.PerksOn)
			{
				list = PerkScreens.Selected();
				string text = (Perks.Points(list) > 3 || list.Count > Perks.Slots(list)) ? "" : null;
				foreach (string item in list)
				{
					string text2 = LobbyNet.PerkLock(LobbyNet.View, item, LobbyNet.Me);
					if (text2 != null)
					{
						text = Perks.NameOfPerk(item) + ": " + text2 + ".";
						break;
					}
				}
				if (text != null)
				{
					if (text.Length > 0)
					{
						PerkWarning(text);
					}
					return;
				}
			}
			NewGameUIElements.PlayClick();
			Choices++;
			LobbyNet.SetChoice(mine.trade, list, mine.randomTrade, RandomBoxes.LobbyPerks);
			Log.Info("ui: lobby: perks " + (RandomBoxes.LobbyPerks ? "at random" : ("[" + string.Join(", ", list) + "]")));
			ClosePick();
		}
		catch (Exception ex)
		{
			Log.Warn("ui: lobby: Continue on the perk screen threw: " + ex.Message);
		}
	}

	private static void PerkWarning(string text)
	{
		NewGamePerksFrame newGamePerksFrame = Window(PerkWindow)?.root.GetComponent<NewGamePerksFrame>();
		if ((Object)(object)newGamePerksFrame != (Object)null)
		{
			newGamePerksFrame.instruction.text = text;
			newGamePerksFrame.instruction.color = NewGameStyle.WARNING_DANGER;
		}
	}

	/// Closes the game's screen up over the lobby; back: the lobby shows again.
	private static void ClosePick(bool back = true)
	{
		pickClosing = !back;
		try
		{
			Window(SpecWindow)?.Close();
			Window(PerkWindow)?.Close();
		}
		finally
		{
			pickClosing = false;
		}
		Picking = "";
	}

	private static void PickClosed()
	{
		if (Picking.Length == 0 && !pickClosing)
		{
			return;
		}
		bool flag = !pickClosing;
		Picking = "";
		if (flag && Up)
		{
			HostPanels.LobbyShow(show: true);
			Refresh();
		}
	}

	/// Uniquely Qualified, on the trade screen up now: why this trade is somebody else's (null: it can be taken).
	internal static string TradeLock(string key)
	{
		if (PickingTrade)
		{
			MsgLobby view = LobbyNet.View;
			if (view == null)
			{
				return null;
			}
			if (!ServerMode.PlayableScenarioList().Any((KeyValuePair<string, string> s) => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase)))
			{
				return Lang.Tr("That is not a trade this shop offers.");
			}
			LobbyPlayer lobbyPlayer = LobbyNet.TradeHolder(view, key, LobbyNet.Me);
			return (lobbyPlayer == null) ? null : Lang.Trf("{0} has this trade.", Kit.Name(lobbyPlayer.name));
		}
		if (Versus.Picking && !HostFlow.Active)
		{
			VsRow vsRow = VersusTrades.Holder(key);
			return (vsRow == null) ? null : Lang.Trf("{0} has this trade in this run.", Kit.Name(vsRow.name));
		}
		return null;
	}

	/// The trade screen's look after the game drew the selected trade: a trade somebody has says who.
	internal static void TradeLook()
	{
		if ((!PickingTrade && !Versus.Picking) || RandomBoxes.TradeOn)
		{
			return;
		}
		NewGameSpecializationFrame newGameSpecializationFrame = Window(SpecWindow)?.root.GetComponent<NewGameSpecializationFrame>();
		StartingScenario selected = NewGameSpecializationUI.Selected;
		string text = (selected != null) ? TradeLock(selected.startType.ToString()) : null;
		if ((Object)(object)newGameSpecializationFrame == (Object)null || text == null)
		{
			return;
		}
		newGameSpecializationFrame.warning.text = text;
		newGameSpecializationFrame.warning.color = NewGameStyle.WARNING_DANGER;
		newGameSpecializationFrame.continueButton.interactable = false;
		NewGameUIElements.RefreshContinueLook(newGameSpecializationFrame, hovered: false);
	}

	/// The trade screen's strip: a trade somebody else has is greyed.
	internal static void GreyStrip()
	{
		bool specOpen = PerkScreens.SpecOpen;
		if (!PickingTrade && !Versus.Picking && !specOpen)
		{
			return;
		}
		NewGameSpecializationFrame newGameSpecializationFrame = Window(SpecWindow)?.root.GetComponent<NewGameSpecializationFrame>();
		if ((Object)(object)newGameSpecializationFrame == (Object)null || (Object)(object)newGameSpecializationFrame.stripSlots == (Object)null)
		{
			return;
		}
		List<KeyValuePair<string, string>> list = specOpen ? Specs.Choices() : null;
		Dictionary<string, string> dictionary = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (StartingScenario item in StartingScenario.GetVisible())
		{
			if (item != null && item.id != null)
			{
				dictionary["slot_" + item.id] = item.startType.ToString();
			}
		}
		foreach (Transform item2 in newGameSpecializationFrame.stripSlots)
		{
			if (!dictionary.TryGetValue(item2.name, out var value))
			{
				continue;
			}
			bool flag = specOpen ? !list.Any((KeyValuePair<string, string> c) => string.Equals(c.Key, value, StringComparison.OrdinalIgnoreCase)) : (TradeLock(value) != null);
			CanvasGroup canvasGroup = item2.GetComponent<CanvasGroup>() ?? item2.gameObject.AddComponent<CanvasGroup>();
			canvasGroup.alpha = flag ? 0.35f : 1f;
		}
	}

	/// The lobby changed while the game's screen is up: locks and the shop's random rules show at once.
	private static void RefreshPicks()
	{
		try
		{
			if (PickingTrade)
			{
				RandomBoxes.AttachSpec();
				if (!RandomBoxes.TradeOn)
				{
					showScenario?.Invoke(null, null);
				}
				refreshStrip?.Invoke(null, null);
			}
			else if (PickingPerks)
			{
				List<StartingPerk> list = NewGameData.Instance?.startingPerks;
				list?.RemoveAll((StartingPerk x) => x != null && LobbyNet.PerkLock(LobbyNet.View, x.id, LobbyNet.Me) != null);
				RandomBoxes.AttachPerks();
				if (!RandomBoxes.PerksOn)
				{
					rebuildPerks?.Invoke(null, null);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn("ui: lobby: redrawing the game's screen threw: " + (ex.InnerException ?? ex).Message);
		}
	}

	private static readonly FieldInfo selectedField = AccessTools.Field(typeof(NewGameSpecializationUI), "selected");

	private static readonly FieldInfo scenariosField = AccessTools.Field(typeof(NewGameSpecializationUI), "scenarios");

	/// Lab: picks as clicks would: the own trade cell, the trade, Continue; the own perks cell, the perks, Continue.
	/// Null when both went through; else what did not.
	internal static string LabPick(string trade, List<string> perks)
	{
		OnTradeCellClicked();
		if (!PickingTrade)
		{
			return "the trade screen did not open";
		}
		int num = (scenariosField?.GetValue(null) is List<StartingScenario> list) ? list.FindIndex((StartingScenario x) => x != null && string.Equals(x.startType.ToString(), trade, StringComparison.OrdinalIgnoreCase)) : (-1);
		if (num < 0)
		{
			ClosePick();
			return "no " + trade + " on the trade screen";
		}
		selectedField?.SetValue(null, num);
		refreshStrip?.Invoke(null, null);
		showScenario?.Invoke(null, null);
		TradeContinue();
		if (PickingTrade)
		{
			ClosePick();
			return "Continue did not take " + trade;
		}
		OnPerksCellClicked();
		if (!PickingPerks)
		{
			return "the perk screen did not open";
		}
		List<StartingPerk> startingPerks = NewGameData.Instance.startingPerks;
		startingPerks.Clear();
		startingPerks.AddRange((perks ?? new List<string>()).Select(Perks.Def).Where((StartingPerk x) => x != null));
		rebuildPerks?.Invoke(null, null);
		PerksContinue();
		if (PickingPerks)
		{
			ClosePick();
			return "Continue did not take the perks";
		}
		return null;
	}

	/// The host did not take this player's choice: shown where they are.
	internal static void Refused(string why)
	{
		if (string.IsNullOrEmpty(why))
		{
			return;
		}
		Log.Info("ui: lobby: the host refused our choice: " + why);
		if (PickingPerks)
		{
			PerkWarning(why);
			return;
		}
		NewGameSpecializationFrame newGameSpecializationFrame = PickingTrade ? Window(SpecWindow)?.root.GetComponent<NewGameSpecializationFrame>() : null;
		if ((Object)(object)newGameSpecializationFrame != (Object)null)
		{
			newGameSpecializationFrame.warning.text = why;
			newGameSpecializationFrame.warning.color = NewGameStyle.WARNING_DANGER;
			return;
		}
		HostPanels.LobbyNote(why);
	}

	/// Host: the game's difficulty screen over the lobby; the lobby comes back with the choice.
	internal static void OpenDifficulty()
	{
		MsgLobby view = LobbyNet.View;
		if (!LobbyNet.Hosting || view == null || view.loaded || PickingDifficulty)
		{
			return;
		}
		if (Picking.Length > 0)
		{
			return;
		}
		NewGameData instance = NewGameData.Instance;
		difficultyBefore = view.difficulty;
		instance.difficultyId = view.difficulty;
		instance.skipIntro = view.skipIntro;
		introLocked = false;
		PickingDifficulty = true;
		HostPanels.LobbyShow(show: false);
		NewGameDifficultyUI.Open();
		Log.Info("ui: lobby: the difficulty screen is up (" + view.difficulty + ")");
	}

	/// keep: the difficulty screen's Start; else its Back.
	internal static void DifficultyDone(bool keep)
	{
		if (!PickingDifficulty)
		{
			return;
		}
		PickingDifficulty = false;
		NewGameData instance = NewGameData.Instance;
		string text = keep ? Difficulty.ResolveId(instance.difficultyId, instance.hardMode) : difficultyBefore;
		bool flag = introLocked ? introChoice : instance.skipIntro;
		introLocked = false;
		instance.difficultyId = text;
		LobbyNet.SetDifficulty(text);
		if (keep)
		{
			LobbyNet.SetSkipIntro(flag);
		}
		HostPanels.LobbyShow(show: true);
		Refresh();
		Log.Info("ui: lobby: back from the difficulty screen (" + text + (keep ? ", chosen" : ", unchanged") + "; skip intro " + LobbyNet.SkipsIntro(LobbyNet.View) + ")");
	}

	/// The host's own Skip intro while the difficulty screen is up; the screen shows it ticked while a trade forces it.
	private static bool introChoice = true;

	/// The screen's box is ticked and locked by the lobby's trades now.
	private static bool introLocked;

	private static readonly FieldInfo introForcedField = AccessTools.Field(typeof(NewGameDifficultyUI), "skipIntroForced");

	private static readonly FieldInfo difficultyFrameField = AccessTools.Field(typeof(NewGameDifficultyUI), "frame");

	private static readonly MethodInfo refreshOptions = AccessTools.Method(typeof(NewGameDifficultyUI), "RefreshOptions", Type.EmptyTypes, (Type[])null);

	/// The difficulty screen is about to open (again, after the game's first-run question): its box holds the host's choice.
	internal static void DifficultyOpening()
	{
		if (PickingDifficulty && !introLocked)
		{
			introChoice = NewGameData.Instance.skipIntro;
		}
	}

	/// The difficulty screen opened from the lobby, or the lobby changed under it: Skip intro is the lobby's, ticked and
	/// locked when a player's trade cannot play the intro; Start says Select.
	internal static void DifficultyLook(bool opened)
	{
		if (!PickingDifficulty)
		{
			return;
		}
		try
		{
			NewGameData instance = NewGameData.Instance;
			bool flag = LobbyNet.IntroForced(LobbyNet.View);
			if (flag && !introLocked && !opened)
			{
				introChoice = instance.skipIntro;
			}
			instance.skipIntro = flag || ((opened || introLocked) ? introChoice : instance.skipIntro);
			introLocked = flag;
			introForcedField?.SetValue(null, flag);
			if (difficultyFrameField?.GetValue(null) is NewGameDifficultyFrame)
			{
				refreshOptions?.Invoke(null, null);
			}
			SelectLabel();
		}
		catch (Exception ex)
		{
			Log.Warn("ui: lobby: the difficulty screen's Skip intro threw: " + (ex.InnerException ?? ex).Message);
		}
	}

	/// From the lobby the difficulty screen's Start only picks: it says Select (Continue still leads to a custom one).
	internal static void SelectLabel()
	{
		if (!PickingDifficulty || !(difficultyFrameField?.GetValue(null) is NewGameDifficultyFrame newGameDifficultyFrame) || (Object)(object)newGameDifficultyFrame.continueLabel == (Object)null)
		{
			return;
		}
		Difficulty selected = NewGameDifficultyUI.Selected;
		if (selected == null || selected.id != "custom")
		{
			newGameDifficultyFrame.continueLabel.text = Lang.Tr("Select");
		}
	}
}

/// From the lobby, the difficulty screen's Start comes back to the lobby instead of starting a game.
[HarmonyPatch(typeof(MainMenuUIController), "OnPerkFinishedClick")]
internal static class LobbyDifficultyStartPatch
{
	private static bool Prefix()
	{
		if (!Lobby.PickingDifficulty)
		{
			return true;
		}
		Lobby.DifficultyDone(keep: true);
		return false;
	}
}

/// From the lobby, the difficulty screen's Back comes back to the lobby instead of the perk screen.
[HarmonyPatch(typeof(NewGamePerksUI), "Open")]
internal static class LobbyDifficultyBackPatch
{
	[HarmonyPriority(Priority.High)]
	private static bool Prefix()
	{
		if (!Lobby.PickingDifficulty)
		{
			return true;
		}
		Lobby.DifficultyDone(keep: false);
		return false;
	}
}

/// The difficulty screen opened from the lobby: the lobby's Skip intro, and Select on its button.
[HarmonyPatch(typeof(NewGameDifficultyUI), "Open")]
internal static class LobbyDifficultyOpenPatch
{
	private static void Prefix()
	{
		Lobby.DifficultyOpening();
	}

	[HarmonyPriority(Priority.Low)]
	private static void Postfix()
	{
		Lobby.DifficultyLook(opened: true);
	}
}

/// Picking another difficulty plate puts the game's label back: from the lobby it says Select again.
[HarmonyPatch]
internal static class LobbyDifficultyLabelPatch
{
	private static readonly MethodBase target = AccessTools.Method(typeof(NewGameDifficultyUI), "RefreshContinueLabel", Type.EmptyTypes, (Type[])null);

	private static bool Prepare()
	{
		return target != null;
	}

	private static MethodBase TargetMethod()
	{
		return target;
	}

	private static void Postfix()
	{
		try
		{
			Lobby.SelectLabel();
		}
		catch
		{
		}
	}
}

/// The trade screen opened from the lobby, or for a Rival Shops join: a trade somebody else has says who.
[HarmonyPatch]
internal static class LobbyTradeLookPatch
{
	private static readonly MethodBase target = AccessTools.Method(typeof(NewGameSpecializationUI), "ShowScenario", Type.EmptyTypes, (Type[])null);

	private static bool Prepare()
	{
		return target != null;
	}

	private static MethodBase TargetMethod()
	{
		return target;
	}

	[HarmonyPriority(Priority.VeryLow)]
	private static void Postfix()
	{
		try
		{
			Lobby.TradeLook();
		}
		catch
		{
		}
	}
}

/// The trade screen's strip greys the trades somebody else has.
[HarmonyPatch]
internal static class LobbyTradeStripPatch
{
	private static readonly MethodBase target = AccessTools.Method(typeof(NewGameSpecializationUI), "RefreshStrip", Type.EmptyTypes, (Type[])null);

	private static bool Prepare()
	{
		return target != null;
	}

	private static MethodBase TargetMethod()
	{
		return target;
	}

	private static void Postfix()
	{
		try
		{
			Lobby.GreyStrip();
		}
		catch
		{
		}
	}
}
