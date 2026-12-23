using System;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// Versus: the Security services. A tip or a complaint queues the game's own inspector first in the target's line at
/// the next opening; a watchlist doubles the crime a stolen or contraband trade adds, for three days.
public static class VersusEffectsSecurity
{
	internal const string InspectorId = "securityInspector";

	/// The watchlist covers this many days after its night.
	internal const int WatchDays = 3;

	private const string Red = "9c3738";

	internal static int TipsRun;

	internal static int ComplaintsRun;

	internal static int WatchlistsRun;

	internal static int WatchlistBoosts;

	/// Buyer: answers for its Security jobs.
	internal static int BuyerReports;

	/// Target: the last inspector a tip or a complaint sent.
	internal static StoreClient LastInspector;

	// Target: the last day the watchlist covers, kept in the run folder.
	private static int watchUntil;

	private static string watchFrom;

	private static int trading;

	[SystemInit]
	private static void Init()
	{
		VersusEffects.Register("sec_tip", VersusEffects.Phase.Opening, Tip);
		VersusEffects.Register("sec_complaint", VersusEffects.Phase.Opening, Complaint);
		VersusEffects.Register("sec_watchlist", VersusEffects.Phase.Night, Watchlist);
		VersusEffects.RegisterBuyer("sec_tip", OnBuyer);
		VersusEffects.RegisterBuyer("sec_complaint", OnBuyer);
		VersusEffects.RegisterBuyer("sec_watchlist", OnBuyer);
	}

	private static void OnBuyer(MsgVsLoot m)
	{
		BuyerReports++;
	}

	// ---- Tip and complaint (StoreClientList.CreateInspectionClient, StoreClientManager.AddNextClient)

	/// Personality 1 offers the bribe; the lazy flag makes the search skip the trash, as the game's lazy inspector does.
	private static string Tip(PlayerStore ps, MsgVsJob job)
	{
		StoreClientManager storeClientManager = ps.storeClientManager;
		if (storeClientManager?.clientStack == null)
		{
			return "nothing";
		}
		if (storeClientManager.clientStack.Any((StoreClient c) => c != null && c.identifier == InspectorId))
		{
			Log.Info("versus: a tip against our shop: an inspector was already coming today");
			return "done";
		}
		StoreClient storeClient = StoreClientList.CreateInspectionClient(1);
		storeClient.displayName = LocHelper.GetLocalizedClientName("name_lazy_security_inspector");
		storeClient.isLazyInspector = true;
		string text = Queue(storeClientManager, storeClient);
		if (text == "done")
		{
			TipsRun++;
			ProbablyTogether.UI.Notices.Show(Lang.Tr("Someone tipped off Security: an inspector is in line today."), "versus");
			Log.Info("versus: a tip against our shop: a lazy inspector who takes bribes is first in line");
		}
		return text;
	}

	/// Personality 0 is the game's thorough inspector: no bribe, and the trash is searched. It takes the place of any
	/// inspector already in today's line.
	private static string Complaint(PlayerStore ps, MsgVsJob job)
	{
		StoreClientManager storeClientManager = ps.storeClientManager;
		if (storeClientManager?.clientStack == null)
		{
			return "nothing";
		}
		storeClientManager.clientStack.RemoveAll((StoreClient c) => c != null && c.identifier == InspectorId);
		StoreClient storeClient = StoreClientList.CreateInspectionClient(0);
		string text = Queue(storeClientManager, storeClient);
		if (text == "done")
		{
			ComplaintsRun++;
			ProbablyTogether.UI.Notices.Show(Lang.Tr("Someone filed a formal complaint: an inspector who goes by the book is in line today."), "versus");
			Log.Info("versus: a complaint against our shop: an inspector who cannot be bribed is first in line");
		}
		return text;
	}

	private static string Queue(StoreClientManager m, StoreClient inspector)
	{
		m.AddNextClient(inspector);
		if (!m.clientStack.Contains(inspector))
		{
			Log.Info("versus: the game turned the inspector away");
			return "stopped:blocked";
		}
		LastInspector = inspector;
		return "done";
	}

	// ---- Watchlist (SecData.CheckSoldContraband, SecData.CheckDeliveredStolen, SecData.CommitCrime)

	private static string Watchlist(PlayerStore ps, MsgVsJob job)
	{
		int dayCounter = StoreStation.Instance.dayCounter;
		LoadWatch();
		watchUntil = Math.Max(watchUntil, dayCounter + WatchDays);
		SaveWatch();
		WatchlistsRun++;
		ps.AddNightLog(Lang.Tr("Someone put your shop on Security's watchlist: for three days, stolen and contraband trades draw twice the attention."), Red);
		Log.Info("versus: our shop is on the watchlist through day " + watchUntil);
		return "done";
	}

	internal static int WatchUntil
	{
		get
		{
			LoadWatch();
			return watchUntil;
		}
	}

	internal static bool Watched
	{
		get
		{
			StoreStation instance = StoreStation.Instance;
			return Net.Versus && instance != null && instance.dayCounter <= WatchUntil;
		}
	}

	private static string WatchFile => (Versus.RunFolder != null) ? (Versus.RunFolder + "/watchlist.json") : null;

	private static void LoadWatch()
	{
		string watchFile = WatchFile;
		if (watchFile == watchFrom)
		{
			return;
		}
		watchFrom = watchFile;
		watchUntil = 0;
		try
		{
			if (watchFile != null && File.Exists(watchFile))
			{
				watchUntil = ((int?)JObject.Parse(File.ReadAllText(watchFile))["until"]) ?? 0;
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the watchlist could not be read: " + ex.Message);
		}
	}

	private static void SaveWatch()
	{
		try
		{
			if (WatchFile != null)
			{
				File.WriteAllText(WatchFile, new JObject { ["until"] = watchUntil }.ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the watchlist could not be kept: " + ex.Message);
		}
	}

	internal static void TradeStarts()
	{
		trading = Watched ? 1 : 0;
	}

	internal static void TradeEnds()
	{
		trading = 0;
	}

	internal static int Boost(int amount)
	{
		if (trading == 0 || amount <= 0)
		{
			return amount;
		}
		WatchlistBoosts++;
		return (amount * 4 + 2) / 3;
	}
}

[HarmonyPatch(typeof(SecData), "CheckSoldContraband")]
internal static class VersusWatchSoldPatch
{
	private static void Prefix()
	{
		if (Net.Versus)
		{
			VersusEffectsSecurity.TradeStarts();
		}
	}

	private static Exception Finalizer(Exception __exception)
	{
		VersusEffectsSecurity.TradeEnds();
		return __exception;
	}
}

[HarmonyPatch(typeof(SecData), "CheckDeliveredStolen")]
internal static class VersusWatchDeliveredPatch
{
	private static void Prefix()
	{
		if (Net.Versus)
		{
			VersusEffectsSecurity.TradeStarts();
		}
	}

	private static Exception Finalizer(Exception __exception)
	{
		VersusEffectsSecurity.TradeEnds();
		return __exception;
	}
}

[HarmonyPatch(typeof(SecData), "CommitCrime")]
internal static class VersusWatchCrimePatch
{
	private static void Prefix(ref int amount)
	{
		if (Net.Versus)
		{
			amount = VersusEffectsSecurity.Boost(amount);
		}
	}
}
