using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// A customer sent from a rival's shop to this one, made again here from the game's own blueprint.
public sealed class VsIncoming
{
	public string job = "";

	public string service = "";

	public string id = "";

	public string name = "";

	public int budget;
}

/// Versus: the Lower and Upper Levels' jobs on a rival's customers. They act on the target's queue when its shutter
/// opens on the day after the hire (the game has made that day's queue by then; an advert stays on for later openings
/// until it has its tourists); a customer who leaves the target goes
/// through the host to the buyer, whose copy queues the same kind of customer at its own opening.
public static class VersusEffectsCustomers
{
	internal const string DiscountId = "foodBankBuyer";

	/// Low-budget buyers the game itself sends; as time-wasters they haggle and stay after a failed bargain.
	internal static readonly string[] TimeWasterIds = new string[4] { "spacerFood", "spacerAmenityVariety", "hungrySpacer", "spacerFoodI" };

	internal const int RegularBudgetCap = 600;

	/// Tourists an advert takes in all, and the lobby days after the hire it may take to find them.
	internal const int AdvertTourists = 3;

	internal const int AdvertDays = 7;

	/// Bots only: the advert sees no tourists at this many openings.
	public static int BotNoTouristOpenings;

	/// Openings an advert stayed on after.
	public static int AdvertWaits;

	/// Target: what a job passes on to the buyer, by job id, until the report takes it.
	private static Dictionary<string, JToken> Extras => VersusEffects.Extras;

	// Buyer: customers waiting for this shop's next opening.
	private static readonly List<VsIncoming> incoming = new List<VsIncoming>();

	private static string loadedFrom;

	public static int Swapped;

	public static int TimeWasters;

	public static int SentAway;

	public static int Received;

	public static int Added;

	public static int BuyerTold;

	public static string LastSwapOut = "";

	public static List<string> LastTimeWasters = new List<string>();

	public static List<string> LastSentAway = new List<string>();

	public static List<string> LastAdded = new List<string>();

	public static int Incoming
	{
		get
		{
			EnsureLoaded();
			return incoming.Count;
		}
	}

	[SystemInit]
	internal static void Init()
	{
		VersusEffects.Register("ll_discount", VersusEffects.Phase.Opening, Discount);
		VersusEffects.Register("ll_timewasters", VersusEffects.Phase.Opening, TimeWastersJoin);
		VersusEffects.Register("ll_poach", VersusEffects.Phase.Opening, (PlayerStore ps, MsgVsJob job) => SendAway(ps, job, PickRegular(ps, VersusFixer.LowerLevel, RegularBudgetCap)));
		VersusEffects.Register("ul_advert", VersusEffects.Phase.Opening, Advert);
		VersusEffects.Register("ul_poach", VersusEffects.Phase.Opening, (PlayerStore ps, MsgVsJob job) => SendAway(ps, job, PickRegular(ps, VersusFixer.UpperLevel, int.MaxValue)));
		foreach (string item in new string[5] { "ll_discount", "ll_timewasters", "ll_poach", "ul_advert", "ul_poach" })
		{
			VersusEffects.RegisterBuyer(item, OnBuyer);
		}
	}

	/// The job's payload for the buyer, once; null when it has none.
	public static JToken TakeExtra(string job)
	{
		if (job == null || !Extras.TryGetValue(job, out var value))
		{
			return null;
		}
		Extras.Remove(job);
		return value;
	}

	internal static List<StoreClient> Queue(PlayerStore ps)
	{
		return ps?.storeClientManager?.clientStack;
	}

	internal static int Budget(StoreClient c)
	{
		return c.useClientBudget ? c.GetBudget() : c.clientCash;
	}

	/// A customer the buyer's game can make again: an ordinary one from the game's list of customers.
	private static bool Ordinary(StoreClient c)
	{
		return c != null && !string.IsNullOrEmpty(c.identifier) && StoreClientListDict.storeClientDict.ContainsKey(c.identifier) && !c.isSecurity && !c.isWanted && c.dismissable && c.clientIntent != StoreClient.ClientIntent.INSPECTION && c.clientIntent != StoreClient.ClientIntent.RENT && c.clientIntent != StoreClient.ClientIntent.LOAN_SHARK;
	}

	// ---- Target

	/// The best-paying trading customer leaves the queue; a food bank buyer who pays half takes their place.
	private static string Discount(PlayerStore ps, MsgVsJob job)
	{
		List<StoreClient> list = Queue(ps);
		if (list == null)
		{
			return "nothing";
		}
		int num = -1;
		for (int i = 0; i < list.Count; i++)
		{
			StoreClient storeClient = list[i];
			if (Ordinary(storeClient) && storeClient.identifier != DiscountId && (storeClient.IsClientBuying() || storeClient.IsClientSelling()) && (num < 0 || Budget(storeClient) > Budget(list[num])))
			{
				num = i;
			}
		}
		if (num < 0)
		{
			Log.Info("versus: a discount hunter found no customer of ours to replace");
			return "nothing";
		}
		StoreClient storeClient2 = StoreClientListDict.CreateStoreClient(DiscountId);
		if (storeClient2 == null || storeClient2.identifier != DiscountId)
		{
			return "nothing";
		}
		StoreClient storeClient3 = list[num];
		list[num] = storeClient2;
		ps.storeClientManager.TrackClient(storeClient2);
		Swapped++;
		LastSwapOut = storeClient3.identifier;
		Log.Info("versus: a discount hunter (" + DiscountId + ") took the place of " + storeClient3.identifier + " (budget " + Budget(storeClient3) + ") in our queue");
		return "done";
	}

	private static string TimeWastersJoin(PlayerStore ps, MsgVsJob job)
	{
		List<StoreClient> list = Queue(ps);
		if (list == null)
		{
			return "nothing";
		}
		List<string> list2 = TimeWasterIds.Where((string id) => StoreClientListDict.storeClientDict.ContainsKey(id) && !list.Any((StoreClient c) => c?.identifier == id)).ToList();
		int num = RNG.GetRandomInt(2, 3);
		List<string> list3 = new List<string>();
		while (list3.Count < num && list2.Count > 0)
		{
			int randomInt = RNG.GetRandomInt(0, list2.Count - 1);
			string text = list2[randomInt];
			list2.RemoveAt(randomInt);
			StoreClient storeClient = StoreClientListDict.CreateStoreClient(text);
			if (storeClient == null || storeClient.identifier != text)
			{
				continue;
			}
			storeClient.isBargainAvailable = true;
			storeClient.alwaysRejectBadBargain = false;
			storeClient.staysAfterFailedBargain = true;
			// Early in the queue, so they hold up the day.
			list.Insert(RNG.GetRandomInt(0, Math.Min(list.Count, Math.Max(1, list.Count / 3))), storeClient);
			ps.storeClientManager.TrackClient(storeClient);
			list3.Add(text);
		}
		if (list3.Count == 0)
		{
			return "nothing";
		}
		TimeWasters += list3.Count;
		LastTimeWasters = list3;
		Log.Info("versus: time-wasters joined our queue: " + string.Join(", ", list3));
		return "done";
	}

	/// The best-paying ordinary buyer of a faction, within a budget.
	private static List<StoreClient> PickRegular(PlayerStore ps, string faction, int cap)
	{
		StoreClient storeClient = (from c in Queue(ps) ?? new List<StoreClient>()
			where Ordinary(c) && c.IsFaction(faction) && c.IsClientBuying() && Budget(c) > 0 && Budget(c) <= cap
			orderby Budget(c) descending
			select c).FirstOrDefault();
		if (storeClient != null)
		{
			return new List<StoreClient> { storeClient };
		}
		return new List<StoreClient>();
	}

	/// The next tourists in the queue, up to a number.
	private static List<StoreClient> PickTourists(PlayerStore ps, int most)
	{
		if (BotNoTouristOpenings > 0 && Args.Bot != null)
		{
			BotNoTouristOpenings--;
			Log.Info("versus: the bot hides our tourists from the advert at this opening");
			return new List<StoreClient>();
		}
		return (Queue(ps) ?? new List<StoreClient>()).Where((StoreClient c) => Ordinary(c) && c.tag != null && c.IsTag("TOURIST")).Take(Math.Max(0, most)).ToList();
	}

	/// Aggressive Advertising: the target's next tourists, over as many openings as it takes, until AdvertTourists have
	/// gone or AdvertDays lobby days have passed since the hire. Each opening's tourists go to the buyer at once; the
	/// count is written with the job before they go, so a reload neither sends more nor loses the ones sent.
	private static string Advert(PlayerStore ps, MsgVsJob job)
	{
		int num = Versus.Rules?.lobbyDay ?? job.lobbyDay;
		List<StoreClient> list = PickTourists(ps, AdvertTourists - job.taken);
		bool flag = job.taken + list.Count >= AdvertTourists || num - job.lobbyDay >= AdvertDays;
		if (list.Count > 0)
		{
			job.taken += list.Count;
			if (!flag)
			{
				VersusFixer.KeepProgress(job);
			}
			SendAway(ps, job, list);
		}
		if (!flag)
		{
			AdvertWaits++;
			if (list.Count > 0)
			{
				JToken extra = TakeExtra(job.id);
				VersusEffects.LastOutcome = job.service + ": " + VersusEffects.UnderWay;
				VersusEffects.Report(job, VersusEffects.UnderWay, extra);
			}
			Log.Info("versus: the advert against us has taken " + job.taken + " of " + AdvertTourists + " tourists; it stays until lobby day " + (job.lobbyDay + AdvertDays));
			return null;
		}
		if (job.taken >= AdvertTourists)
		{
			return "done";
		}
		Log.Info("versus: the advert against us ran out of time with " + job.taken + " of " + AdvertTourists + " tourists taken");
		return (job.taken > 0) ? VersusEffects.PartlyDone : "nothing";
	}

	/// The customers leave our queue; the buyer's copy makes them again from what goes with the report.
	private static string SendAway(PlayerStore ps, MsgVsJob job, List<StoreClient> who)
	{
		List<StoreClient> list = Queue(ps);
		if (list == null || who.Count == 0)
		{
			Log.Info("versus: " + job.service + " found no customer of ours to take");
			return "nothing";
		}
		JArray jArray = new JArray();
		foreach (StoreClient item in who)
		{
			list.Remove(item);
			jArray.Add(new JObject
			{
				["id"] = item.identifier,
				["name"] = item.displayName ?? item.identifier,
				["budget"] = Budget(item)
			});
		}
		Extras[job.id] = new JObject { ["customers"] = jArray };
		SentAway += who.Count;
		LastSentAway = who.Select((StoreClient c) => c.identifier).ToList();
		Log.Info("versus: " + job.service + " sent " + string.Join(", ", who.Select((StoreClient c) => c.identifier + " (budget " + Budget(c) + ")")) + " from our queue to the buyer");
		return "done";
	}

	// ---- Buyer

	private static void OnBuyer(MsgVsLoot m)
	{
		BuyerTold++;
		JArray jArray = (m.extra as JObject)?["customers"] as JArray;
		if ((m.outcome != "done" && m.outcome != VersusEffects.PartlyDone && m.outcome != VersusEffects.UnderWay) || jArray == null)
		{
			return;
		}
		EnsureLoaded();
		foreach (JToken item in jArray)
		{
			string text = (string)item["id"] ?? "";
			if (!StoreClientListDict.storeClientDict.ContainsKey(text))
			{
				Log.Warn("versus: a customer from " + m.target + " we cannot make here: " + text);
				continue;
			}
			incoming.Add(new VsIncoming
			{
				job = m.job,
				service = m.service,
				id = text,
				name = (string)item["name"] ?? text,
				budget = ((int?)item["budget"]) ?? 0
			});
			Received++;
			Log.Info("versus: " + text + " leaves " + m.target + "'s shop for ours (" + m.service + ")");
		}
		Save();
		PlayerStore store = Game.Store;
		if (store != null && store.storeState == PlayerStore.StoreState.OPEN)
		{
			AddIncoming(store);
		}
	}

	/// The shop's queue for the day is made: the customers sent our way join it.
	internal static void AddIncoming(PlayerStore ps)
	{
		EnsureLoaded();
		List<StoreClient> list = Queue(ps);
		if (incoming.Count == 0 || list == null)
		{
			return;
		}
		foreach (VsIncoming item in incoming.ToList())
		{
			try
			{
				StoreClient storeClient = StoreClientListDict.CreateStoreClient(item.id);
				if (storeClient != null && storeClient.identifier == item.id)
				{
					VersusVisitors.Made(storeClient);
					list.Add(storeClient);
					ps.storeClientManager.TrackClient(storeClient);
					Added++;
					LastAdded.Add(item.id);
					ProbablyTogether.UI.Notices.Show(Lang.Trf("{0} comes to your shop today instead of your rival's.", storeClient.displayName ?? item.name), "versus");
					Log.Info("versus: " + item.id + " joined our queue (" + item.service + "; budget " + Budget(storeClient) + " here, " + item.budget + " at the rival's)");
				}
			}
			catch (Exception ex)
			{
				Log.Error("versus: queueing " + item.id + " threw: " + ex);
			}
			incoming.Remove(item);
		}
		Save();
	}

	private static string IncomingFile => (Versus.RunFolder != null) ? (Versus.RunFolder + "/customers.json") : null;

	private static void EnsureLoaded()
	{
		string runFolder = Versus.FolderKey;
		if (runFolder == loadedFrom)
		{
			return;
		}
		loadedFrom = runFolder;
		incoming.Clear();
		try
		{
			if (IncomingFile != null && File.Exists(IncomingFile))
			{
				incoming.AddRange(JArray.Parse(File.ReadAllText(IncomingFile)).ToObject<List<VsIncoming>>(Wire.Serializer) ?? new List<VsIncoming>());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the customers coming our way could not be read: " + ex.Message);
		}
	}

	private static void Save()
	{
		try
		{
			if (IncomingFile != null)
			{
				File.WriteAllText(IncomingFile, JArray.FromObject(incoming, Wire.Serializer).ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the customers coming our way could not be kept: " + ex.Message);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "OnShutterOpened")]
internal static class VersusCustomersOpenPatch
{
	private static void Postfix(PlayerStore __instance)
	{
		if (Net.Versus)
		{
			VersusEffectsCustomers.AddIncoming(__instance);
		}
	}
}
