using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// One item of the city news.
public sealed class MsgVsNews
{
	public string id = "";

	public string headline = "";

	public string body = "";

	/// The host's lobby day when it was posted.
	public int lobbyDay;

	/// Also shown at once, besides the next morning.
	public bool now;
}

public sealed class MsgVsNewsList
{
	public List<MsgVsNews> items = new List<MsgVsNews>();
}

public sealed class MsgVsNewsAsk
{
	public int lobbyDay;
}

/// A copy bought a costly upgrade for its shop.
public sealed class MsgVsNewsUpgrade
{
	public string id = "";

	public string title = "";

	public int cost;
}

/// This copy's news: what waits for the next morning, and what the morning showed (the day's paper).
public sealed class VsNewsView
{
	public List<MsgVsNews> pending = new List<MsgVsNews>();

	public List<MsgVsNews> today = new List<MsgVsNews>();

	/// The game day today's items are for.
	public int todayDay = -1;

	public List<string> seen = new List<string>();
}

/// Versus: the city news. The host posts an item; every copy shows it the next morning in the morning report, and in
/// the game's own newspaper that day, after the market events. The news never names who bought a fixer job.
public static class VersusNews
{
	internal const string KItem = "vs.news.item";

	internal const string KAsk = "vs.news.ask";

	internal const string KList = "vs.news.list";

	internal const string KUpgrade = "vs.news.upgrade";

	/// Lobby days the host keeps an item for a copy that asks.
	private const int KeepDays = 2;

	private const int SeenCap = 64;

	/// An upgrade at least this dear makes the news.
	public static int MajorUpgradeCost = 1000;

	// Host: the items posted in this run.
	private static readonly List<MsgVsNews> posted = new List<MsgVsNews>();

	private static string hostLoadedFor;

	// This copy.
	private static VsNewsView view = new VsNewsView();

	private static string viewLoadedFor;

	private static PlayerStore seenStore;

	private static bool upgradeUnlocking;

	public static int NewsPosted;

	public static int NewsReceived;

	public static int NewsShown;

	public static int PaperShown;

	public static int UpgradesReported;

	public static string LastNews = "";

	/// What this copy's last morning showed.
	public static IReadOnlyList<MsgVsNews> Today
	{
		get
		{
			LoadView();
			return view.today;
		}
	}

	[SystemInit]
	private static void Init()
	{
		Versus.RegisterKind(KAsk, ServerAsk, null);
		Versus.RegisterKind(KUpgrade, ServerUpgrade, null);
		Versus.RegisterKind(KItem, null, ClientItem);
		Versus.RegisterKind(KList, null, ClientList);
	}

	private static int LobbyToday => Versus.Rules?.lobbyDay ?? 1;

	private static int GameToday => StoreStation.Instance?.dayCounter ?? 0;

	private static string Who(string name)
	{
		return (name ?? "").Replace("<", "").Replace(">", "").Trim();
	}

	// ---- Host

	/// Host only: an item for every copy's next morning.
	internal static void Post(string headline, string body)
	{
		Post(headline, body, now: false);
	}

	/// now: every copy also shows it at once.
	internal static void Post(string headline, string body, bool now)
	{
		if (!Net.LinkServer || Versus.Rules == null || string.IsNullOrEmpty(headline))
		{
			return;
		}
		LoadHost();
		MsgVsNews msgVsNews = new MsgVsNews
		{
			id = Guid.NewGuid().ToString("N").Substring(0, 12),
			headline = headline,
			body = body ?? "",
			lobbyDay = LobbyToday,
			now = now
		};
		posted.Add(msgVsNews);
		PruneHost();
		SaveHost();
		NewsPosted++;
		Log.Info("versus: city news #" + msgVsNews.id + " on lobby day " + msgVsNews.lobbyDay + ": \"" + headline + "\"; to every shop");
		Versus.Broadcast(KItem, msgVsNews);
	}

	private static void ServerAsk(int player, JToken d)
	{
		LoadHost();
		PruneHost();
		int lobbyToday = LobbyToday;
		Versus.ToPlayer(player, KList, new MsgVsNewsList
		{
			items = posted.Where((MsgVsNews n) => n.lobbyDay >= lobbyToday - 1).ToList()
		});
	}

	private static void ServerUpgrade(int player, JToken d)
	{
		MsgVsNewsUpgrade msgVsNewsUpgrade = Wire.To<MsgVsNewsUpgrade>(d);
		if (msgVsNewsUpgrade == null || msgVsNewsUpgrade.cost < MajorUpgradeCost)
		{
			return;
		}
		string text = Who(Versus.Row(player)?.name ?? Net.PlayerName(player));
		string text2 = msgVsNewsUpgrade.cost.ToString("N0", CultureInfo.InvariantCulture);
		UpgradesReported++;
		Log.Info("versus: " + text + " bought the upgrade " + msgVsNewsUpgrade.id + " for " + msgVsNewsUpgrade.cost + ": in the news");
		Post(Lang.Trf("Builders busy at {0}'s shop", text), string.IsNullOrEmpty(msgVsNewsUpgrade.title) ? Lang.Trf("Crates went in at {0}'s shop all night, and neighbors put the bill at {1} credits. Rivals down the row are not amused.", text, text2) : Lang.Trf("Crates went in at {0}'s shop all night, and neighbors put the bill at {1} credits. The crates were marked \"{2}\". Rivals down the row are not amused.", text, text2, Who(msgVsNewsUpgrade.title)));
	}

	private static void PruneHost()
	{
		int lobbyToday = LobbyToday;
		posted.RemoveAll((MsgVsNews n) => n.lobbyDay < lobbyToday - KeepDays);
	}

	private static string HostFile => (Versus.RunFolder != null) ? (Versus.RunFolder + "/news.json") : null;

	private static void LoadHost()
	{
		if (hostLoadedFor == Versus.RunFolder)
		{
			return;
		}
		hostLoadedFor = Versus.RunFolder;
		posted.Clear();
		try
		{
			if (HostFile != null && File.Exists(HostFile))
			{
				posted.AddRange(JArray.Parse(File.ReadAllText(HostFile)).ToObject<List<MsgVsNews>>() ?? new List<MsgVsNews>());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the city news record could not be read: " + ex.Message);
		}
	}

	private static void SaveHost()
	{
		try
		{
			if (HostFile != null)
			{
				File.WriteAllText(HostFile, JArray.FromObject(posted).ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the city news record could not be kept: " + ex.Message);
		}
	}

	// ---- Every copy

	internal static void Ask()
	{
		if (Net.Versus && Versus.Rules != null)
		{
			Versus.ToHost(KAsk, new MsgVsNewsAsk
			{
				lobbyDay = LobbyToday
			});
		}
	}

	private static void ClientItem(JToken d)
	{
		Take(Wire.To<MsgVsNews>(d), live: true);
	}

	private static void ClientList(JToken d)
	{
		MsgVsNewsList msgVsNewsList = Wire.To<MsgVsNewsList>(d);
		if (msgVsNewsList?.items == null)
		{
			return;
		}
		foreach (MsgVsNews item in msgVsNewsList.items)
		{
			Take(item, live: false);
		}
	}

	private static void Take(MsgVsNews m, bool live)
	{
		if (m == null || string.IsNullOrEmpty(m.id) || string.IsNullOrEmpty(m.headline))
		{
			return;
		}
		LoadView();
		if (view.seen.Contains(m.id))
		{
			return;
		}
		view.seen.Add(m.id);
		if (view.seen.Count > SeenCap)
		{
			view.seen.RemoveRange(0, view.seen.Count - SeenCap);
		}
		view.pending.Add(m);
		SaveView();
		NewsReceived++;
		Log.Info("versus: city news for our next morning: \"" + m.headline + "\"");
		if (live && m.now)
		{
			ProbablyTogether.UI.Notices.Show(m.headline + ". " + m.body, "versus");
		}
	}

	/// The morning: what came in since makes the day's paper.
	internal static void Morning(PlayerStore ps)
	{
		Ask();
		LoadView();
		int gameToday = GameToday;
		if (view.pending.Count == 0)
		{
			if (view.todayDay != gameToday && view.today.Count > 0)
			{
				view.today.Clear();
				view.todayDay = gameToday;
				SaveView();
			}
			return;
		}
		view.today = view.pending.ToList();
		view.todayDay = gameToday;
		view.pending.Clear();
		SaveView();
		foreach (MsgVsNews item in view.today)
		{
			NewsShown++;
			LastNews = item.headline + ": " + item.body;
		}
		Log.Info("versus: our morning report has " + view.today.Count + " news item(s): " + string.Join(" | ", view.today.Select((MsgVsNews n) => n.headline)));
	}

	/// The game's newspaper (NewsUIManager.PopulateUI): the day's news after the market events, while there is room.
	internal static void FillPaper(NewsUIManager paper)
	{
		LoadView();
		if (paper == null || view.today.Count == 0 || view.todayDay != GameToday || StoreStation.Instance?.storeEventManager == null)
		{
			return;
		}
		List<StoreEvent> list = StoreStation.Instance.storeEventManager.GetActiveEvents();
		list.RemoveAll((StoreEvent e) => e == null || e.isHiddenFromNewsPaper || e.identifier == "allQuiet");
		int num = paper.layout4Elements?.Count ?? 4;
		int num2 = num - list.Count;
		if (num2 <= 0)
		{
			return;
		}
		foreach (MsgVsNews item in view.today.Take(num2))
		{
			list.Add(new StoreEvent
			{
				identifier = "vs_news",
				newsName = item.headline,
				displayName = item.headline,
				newsDescription = item.body,
				eventType = StoreEvent.EventType.COSMETIC,
				eventArea = StoreEvent.EventArea.ALL,
				cooldown = 0
			});
		}
		paper.SelectLayout(list);
		if (!(AccessTools.Field(typeof(NewsUIManager), "activeLayoutElements")?.GetValue(paper) is List<NewsUIElement> list2))
		{
			return;
		}
		int num3 = Math.Min(list.Count, list2.Count);
		for (int i = 0; i < num3; i++)
		{
			list2[i].gameObject.SetActive(value: true);
			list2[i].PopulateUI(list[i]);
		}
		PaperShown++;
	}

	/// A shop of this copy unlocked an upgrade (NetworkUpgrade.Unlock): a dear one goes to the host for the news.
	internal static void Unlocking(NetworkUpgrade u)
	{
		upgradeUnlocking = u != null && !u.IsUnlocked();
	}

	internal static void Unlocked(NetworkUpgrade u)
	{
		bool flag = upgradeUnlocking;
		upgradeUnlocking = false;
		if (!flag || u == null || !u.IsUnlocked() || !Versus.ShopUp || !Game.ShopLoaded || Versus.Picking || Versus.Rules == null)
		{
			return;
		}
		int num;
		string title;
		try
		{
			num = u.GetCost();
			title = u.GetLocalizedTitle();
		}
		catch (Exception ex)
		{
			Log.Warn("versus: reading an upgrade threw: " + ex.Message);
			return;
		}
		if (num < MajorUpgradeCost)
		{
			return;
		}
		Log.Info("versus: we bought the upgrade " + u.id + " for " + num + ": to the host for the news");
		Versus.ToHost(KUpgrade, new MsgVsNewsUpgrade
		{
			id = u.id ?? "",
			title = title ?? "",
			cost = num
		});
	}

	[SystemTick]
	private static void Tick()
	{
		if (!Net.Versus || Versus.Rules == null || !Game.ShopLoaded)
		{
			return;
		}
		PlayerStore store = Game.Store;
		if (store != null && store != seenStore)
		{
			seenStore = store;
			Ask();
		}
	}

	private static string ViewFile => (Versus.RunFolder != null) ? (Versus.RunFolder + "/news-seen.json") : null;

	private static void LoadView()
	{
		if (viewLoadedFor == Versus.RunFolder)
		{
			return;
		}
		viewLoadedFor = Versus.RunFolder;
		view = new VsNewsView();
		try
		{
			if (ViewFile != null && File.Exists(ViewFile))
			{
				view = JObject.Parse(File.ReadAllText(ViewFile)).ToObject<VsNewsView>() ?? new VsNewsView();
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: our city news could not be read: " + ex.Message);
		}
	}

	private static void SaveView()
	{
		try
		{
			if (ViewFile != null)
			{
				File.WriteAllText(ViewFile, JObject.FromObject(view).ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: our city news could not be kept: " + ex.Message);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "BeginDay")]
internal static class VersusNewsMorningPatch
{
	private static void Postfix(PlayerStore __instance)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusNews.Morning(__instance);
		}
		catch (Exception ex)
		{
			Log.Error("versus: the morning's city news threw: " + ex);
		}
	}
}

[HarmonyPatch(typeof(NewsUIManager), "PopulateUI")]
internal static class VersusNewsPaperPatch
{
	private static void Postfix(NewsUIManager __instance)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusNews.FillPaper(__instance);
		}
		catch (Exception ex)
		{
			Log.Error("versus: putting the city news in the paper threw: " + ex);
		}
	}
}

[HarmonyPatch(typeof(NetworkUpgrade), "Unlock")]
internal static class VersusNewsUpgradePatch
{
	private static void Prefix(NetworkUpgrade __instance)
	{
		if (Net.Versus)
		{
			VersusNews.Unlocking(__instance);
		}
	}

	private static void Postfix(NetworkUpgrade __instance)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusNews.Unlocked(__instance);
		}
		catch (Exception ex)
		{
			Log.Error("versus: reporting an upgrade threw: " + ex);
		}
	}
}
