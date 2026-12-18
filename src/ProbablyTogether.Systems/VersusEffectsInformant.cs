using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

public sealed class VsLieNeg
{
	public string type = "";

	public int value;

	public string pub = "";

	public string reason = "";
}

/// A false informant against this copy: waiting for a bought forecast, then the lie on the calendar until its morning.
public sealed class VsLie
{
	public string job = "";

	public int armedDay;

	public bool landed;

	/// Used up by intel bought from a dealer rather than a forecast; VersusIntel tells the lie and exposes it.
	public bool intel;

	public bool reported;

	public bool exposed;

	public string realId = "";

	public int startDay;

	public string realName = "";

	public string fakeName = "";

	public string origDisplay = "";

	public string origNews = "";

	public string origDesc = "";

	public List<VsLieNeg> negs = new List<VsLieNeg>();
}

/// Versus: the False informant. The next forecast the target buys from an information dealer is turned around on the
/// target's own copy: the calendar (and the dealer's slip) shows a surplus as a shortage and the other way round. On the
/// morning the event starts it is put right before the game activates it, and the morning report says so. Intel about
/// rivals bought first uses the job up instead: that intel is false (VersusIntel).
public static class VersusEffectsInformant
{
	internal const string Service = "ul_informant";

	/// Days the informant waits for a bought forecast before the job comes to nothing.
	internal const int WaitDays = 7;

	private const string Red = "9c3738";

	private static readonly List<VsLie> lies = new List<VsLie>();

	private static string loadedFor;

	// A dealer was paid; the forecast it queues is the one to turn around.
	private static bool buying;

	private static StoreEvent pending;

	private static VsLie pendingLie;

	public static int Armed;

	public static int Lies;

	/// Jobs used up by false intel rather than a forecast.
	public static int IntelLies;

	public static int Exposed;

	public static int Reported;

	public static string LastRealId = "";

	public static string LastRealName = "";

	public static string LastFakeName = "";

	public static int LastStartDay;

	public static int LastRealSign;

	public static string LastLine = "";

	[SystemInit]
	private static void Init()
	{
		VersusEffects.Register(Service, VersusEffects.Phase.Morning, Effect);
	}

	/// Arms on the first morning, then waits; done once the lie is on the target's calendar.
	private static string Effect(PlayerStore ps, MsgVsJob job)
	{
		Load();
		int dayCounter = StoreStation.Instance.dayCounter;
		VsLie vsLie = lies.FirstOrDefault((VsLie l) => l.job == job.id);
		if (vsLie == null)
		{
			lies.Add(new VsLie
			{
				job = job.id,
				armedDay = dayCounter
			});
			Save();
			Armed++;
			Log.Info("versus: a false informant waits for the next forecast we buy");
			return null;
		}
		if (vsLie.landed)
		{
			vsLie.reported = true;
			Reported++;
			Tidy();
			Save();
			return "done";
		}
		if (dayCounter - vsLie.armedDay >= WaitDays)
		{
			lies.Remove(vsLie);
			Save();
			Log.Info("versus: the false informant gave up: we bought no forecast in " + WaitDays + " days");
			return "nothing";
		}
		return null;
	}

	private static VsLie Waiting => lies.FirstOrDefault((VsLie l) => !l.landed);

	internal static void Bought(StoreClient client)
	{
		if (VersusIntel.IsIntel(client))
		{
			return;
		}
		Load();
		if (Waiting != null)
		{
			buying = true;
			Log.Info("versus: we paid " + client.identifier + " for a forecast; the false informant turns it around");
		}
	}

	/// Intel is being sold to this copy: an armed job makes it false and is used up (landed); true when it does.
	internal static bool TakeForIntel(string what)
	{
		Load();
		VsLie waiting = Waiting;
		if (waiting == null || pending != null)
		{
			return false;
		}
		waiting.landed = true;
		waiting.intel = true;
		waiting.startDay = StoreStation.Instance?.dayCounter ?? 0;
		waiting.fakeName = what ?? "";
		Save();
		IntelLies++;
		Log.Info("versus: the false informant got to the dealer first: the intel we bought (" + what + ") is false");
		return true;
	}

	private static int NetOf(List<NegociationData> negs)
	{
		return negs?.Sum((NegociationData n) => n?.value ?? 0) ?? 0;
	}

	/// The game's own event that says the opposite, where there is one.
	private static StoreEvent Counterpart(string id, int duration)
	{
		StoreEvent storeEvent;
		switch (id)
		{
		case "nutrifruitHarvest":
			storeEvent = EventListNormal.CreateBadNutrifruitHarvestDuration(duration);
			break;
		case "badNutrifruitHarvest":
			storeEvent = EventListNormal.CreateNutrifruitHarvest(duration);
			break;
		case "miner_return_ice_asteroid":
			storeEvent = EventListNormal.CreateWaterTreatmentPlantBreakdownDuration(duration);
			break;
		case "water_treatment_breakdown":
		case "scheduled_treatment_maintenance":
			storeEvent = EventListNormal.CreateMinerReturnFromIceAsteroidDuration(duration);
			break;
		case "miningExpeditionReturn":
			storeEvent = EventListNormal.CreateConstructionProject();
			break;
		case "construction_project":
		case "meteorShower":
			storeEvent = EventListNormal.CreateMiningExpeditionReturnDuration(duration);
			break;
		default:
			return null;
		}
		return storeEvent;
	}

	/// Turns the bought forecast around in place; what it really is goes into the record.
	internal static void Lie(StoreEvent e)
	{
		if (!buying || e == null || pending != null)
		{
			return;
		}
		VsLie waiting = Waiting;
		if (waiting == null)
		{
			buying = false;
			return;
		}
		int num = NetOf(e.negociationDatas);
		if (num == 0)
		{
			buying = false;
			Log.Info("versus: the forecast we bought (" + e.identifier + ") moves no prices; the false informant waits for the next");
			return;
		}
		waiting.realId = e.identifier ?? "";
		waiting.realName = e.GetDisplayName();
		waiting.origDisplay = e.displayName ?? "";
		waiting.origNews = e.newsName ?? "";
		waiting.origDesc = e.newsDescription ?? "";
		waiting.negs = e.negociationDatas.Select((NegociationData n) => new VsLieNeg
		{
			type = n.itemType,
			value = n.value,
			pub = n.publicDisplay ?? "",
			reason = n.reason ?? ""
		}).ToList();
		StoreEvent storeEvent = null;
		try
		{
			storeEvent = Counterpart(e.identifier, e.duration);
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the opposite of " + e.identifier + " could not be made: " + ex.Message);
		}
		if (storeEvent != null && Math.Sign(NetOf(storeEvent.negociationDatas)) == -Math.Sign(num))
		{
			e.displayName = storeEvent.displayName;
			e.newsName = storeEvent.newsName;
			e.newsDescription = storeEvent.newsDescription;
			e.negociationDatas = new List<NegociationData>(storeEvent.negociationDatas);
		}
		else
		{
			// No game event says the opposite: the same goods, the other way.
			string typeDisplayName = TypeHelper.GetTypeDisplayName(e.negociationDatas.First((NegociationData n) => n != null && n.value != 0).itemType);
			string name = ((num > 0) ? Lang.Trf("{0} surplus", typeDisplayName) : Lang.Trf("{0} shortage", typeDisplayName));
			e.displayName = name;
			e.newsName = name;
			e.newsDescription = name;
			e.negociationDatas = e.negociationDatas.Select((NegociationData n) => new NegociationData(n.itemType, -n.value, name, name)).ToList();
		}
		waiting.fakeName = e.GetDisplayName();
		pending = e;
		pendingLie = waiting;
	}

	/// The forecast is on the calendar: the lie has landed.
	internal static void Queued(StoreEvent e)
	{
		if (pending == null || e != pending)
		{
			return;
		}
		VsLie vsLie = pendingLie;
		pending = null;
		pendingLie = null;
		buying = false;
		vsLie.landed = true;
		vsLie.startDay = e.startDay;
		Save();
		Lies++;
		LastRealId = vsLie.realId;
		LastRealName = vsLie.realName;
		LastFakeName = vsLie.fakeName;
		LastStartDay = vsLie.startDay;
		LastRealSign = Math.Sign(vsLie.negs.Sum((VsLieNeg n) => n.value));
		Log.Info("versus: our informant sold us " + vsLie.fakeName + " for day " + vsLie.startDay + "; it is really " + vsLie.realName + " (" + vsLie.realId + ")");
	}

	/// The morning: a lie whose event starts today is put right before the game activates it.
	internal static void Morning(StoreEventManager m)
	{
		buying = false;
		pending = null;
		pendingLie = null;
		Load();
		bool flag = false;
		foreach (VsLie item in lies.Where((VsLie l) => l.landed && !l.exposed).ToList())
		{
			// False intel is exposed by VersusIntel; its record only waits for the morning report to the buyer.
			if (item.intel)
			{
				item.exposed = true;
				flag = true;
				continue;
			}
			int num = m.futurEvents.FindIndex((StoreEvent e) => e != null && e.identifier == item.realId && e.startDay == item.startDay);
			if (num < 0)
			{
				item.exposed = true;
				flag = true;
				Log.Info("versus: the false forecast (" + item.fakeName + ") is no longer on our calendar");
				continue;
			}
			if (m.futurEventsDay[num] > 1)
			{
				continue;
			}
			StoreEvent storeEvent = m.futurEvents[num];
			storeEvent.displayName = item.origDisplay;
			storeEvent.newsName = item.origNews;
			storeEvent.newsDescription = item.origDesc;
			storeEvent.negociationDatas = item.negs.Select((VsLieNeg n) => new NegociationData(n.type, n.value, n.pub, n.reason)).ToList();
			item.exposed = true;
			flag = true;
			Exposed++;
			LastLine = Lang.Trf("Your informant lied: the forecast was {0}, not {1}.", item.realName, item.fakeName);
			PlayerStore.Instance?.AddNightLog(LastLine, Red);
			Log.Info("versus: the false forecast is put right: " + item.realName + " starts today, not " + item.fakeName);
		}
		if (flag)
		{
			Tidy();
			Save();
		}
	}

	private static void Tidy()
	{
		lies.RemoveAll((VsLie l) => l.reported && l.exposed);
	}

	private static string File0 => (Versus.RunFolder != null) ? (Versus.RunFolder + "/informant.json") : null;

	private static void Load()
	{
		if (loadedFor == Versus.RunFolder)
		{
			return;
		}
		loadedFor = Versus.RunFolder;
		lies.Clear();
		buying = false;
		pending = null;
		pendingLie = null;
		try
		{
			if (File0 != null && File.Exists(File0))
			{
				lies.AddRange(JArray.Parse(File.ReadAllText(File0)).ToObject<List<VsLie>>() ?? new List<VsLie>());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the false informant's record could not be read: " + ex.Message);
		}
	}

	private static void Save()
	{
		try
		{
			if (File0 != null)
			{
				File.WriteAllText(File0, JArray.FromObject(lies).ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the false informant's record could not be kept: " + ex.Message);
		}
	}
}

[HarmonyPatch(typeof(StoreClient), "CompleteBusiness")]
internal static class VersusInformantBoughtPatch
{
	private static void Prefix(StoreClient __instance)
	{
		if (Net.Versus && __instance != null && __instance.clientIntent == StoreClient.ClientIntent.INFORMATION_DEALER && !__instance.isBusinessComplete)
		{
			VersusEffectsInformant.Bought(__instance);
		}
	}
}

[HarmonyPatch(typeof(StoreEvent), "CreateAndAddSlip")]
internal static class VersusInformantSlipPatch
{
	// Before the slip is made, so it says the lie too.
	private static void Prefix(StoreEvent __instance)
	{
		if (Net.Versus)
		{
			VersusEffectsInformant.Lie(__instance);
		}
	}
}

[HarmonyPatch(typeof(StoreEventManager), "QueueFuturEvent")]
internal static class VersusInformantQueuePatch
{
	private static void Prefix(StoreEvent storeEvent)
	{
		if (Net.Versus)
		{
			VersusEffectsInformant.Lie(storeEvent);
		}
	}

	private static void Postfix(StoreEvent storeEvent)
	{
		if (Net.Versus)
		{
			VersusEffectsInformant.Queued(storeEvent);
		}
	}
}

[HarmonyPatch(typeof(StoreEventManager), "HandleFuturEvent")]
internal static class VersusInformantMorningPatch
{
	private static void Prefix(StoreEventManager __instance)
	{
		if (Net.Versus)
		{
			VersusEffectsInformant.Morning(__instance);
		}
	}
}
