using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

public sealed class VsLootItem
{
	public Subtree item;

	public string name = "";

	public int value;

	public int heat;
}

/// What a hired job did on its target's night; the host passes the items on to the buyer.
public sealed class MsgVsLoot
{
	public string job = "";

	public string service = "";

	/// stolen, nothing, stopped:alarm, stopped:cartel, stopped:alert; or done for a job that takes nothing. A job over
	/// several openings sends "under way" with what each did, then done, partly done or nothing.
	public string outcome = "";

	public List<VsLootItem> items = new List<VsLootItem>();

	/// What a service passes to the buyer besides items (a customer, for instance).
	public JToken extra;

	/// The buyer, filled in by the host.
	public int buyer;

	public string target = "";
}

/// Versus: what the fixer's jobs do. They run on the target's own copy, inside the game's own night handlers; a theft's
/// items go through the host to the buyer, whose game puts them on the counter at the next opening.
public static class VersusEffects
{
	internal const string KLoot = "vs.fx.loot";

	/// A job that runs over several openings passes on what one did; its outcome comes later.
	internal const string UnderWay = "under way";

	/// A job that ran out of time having done some of what it was hired for.
	internal const string PartlyDone = "partly done";

	private const string Red = "9c3738";

	// Target: the jobs this night runs.
	private static readonly List<MsgVsJob> tonight = new List<MsgVsJob>();

	private static bool powerCut;

	// Host: loot for a buyer who is not connected, by Steam id.
	private static readonly Dictionary<ulong, List<MsgVsLoot>> held = new Dictionary<ulong, List<MsgVsLoot>>();

	// Buyer: loot waiting for the next opening.
	private static readonly List<MsgVsLoot> waiting = new List<MsgVsLoot>();

	internal static int Thefts;

	internal static int Stopped;

	internal static int Vandalised;

	internal static int PowerCuts;

	internal static int Delivered;

	internal static string LastOutcome = "";

	internal static int LastTakenCount;

	/// Never above 0: thieves take what the game's burglars can.
	internal static int TakenMachinesOrContainers;

	internal static int LastTakenValue;

	/// What an effect passes on to the buyer with its outcome, by job id.
	internal static readonly Dictionary<string, JToken> Extras = new Dictionary<string, JToken>(StringComparer.Ordinal);

	internal static bool PowerCutTonight => powerCut;

	/// When a service's effect runs on the target's copy.
	internal enum Phase
	{
		/// In the target's night, after the game's nightly services.
		Night,
		/// When the target's next day begins (the morning after the night).
		Morning,
		/// When the target opens the shutter on that day.
		Opening
	}

	/// A service's effect. Returns its outcome for the buyer and the record (done, nothing, stopped:...), or null to keep
	/// the job for a later night.
	internal delegate string Effect(PlayerStore ps, MsgVsJob job);

	private static readonly Dictionary<string, KeyValuePair<Phase, Effect>> effects = new Dictionary<string, KeyValuePair<Phase, Effect>>(StringComparer.Ordinal);

	private static readonly Dictionary<string, Action<MsgVsLoot>> buyerEffects = new Dictionary<string, Action<MsgVsLoot>>(StringComparer.Ordinal);

	/// A service's effect on the target's copy.
	internal static void Register(string service, Phase phase, Effect effect)
	{
		effects[service] = new KeyValuePair<Phase, Effect>(phase, effect);
	}

	/// What the buyer's copy does with the outcome (a poached customer, for instance), besides the notice.
	internal static void RegisterBuyer(string service, Action<MsgVsLoot> onBuyer)
	{
		buyerEffects[service] = onBuyer;
	}

	/// Tells the host what a job did; extra goes on to the buyer.
	internal static void Report(MsgVsJob job, string outcome, JToken extra = null)
	{
		Versus.ToHost(KLoot, new MsgVsLoot
		{
			job = job.id,
			service = job.service,
			outcome = outcome,
			extra = extra
		});
	}

	private static readonly List<MsgVsJob> later = new List<MsgVsJob>();

	/// Runs the registered effects of a phase for tonight's jobs.
	internal static void RunPhase(PlayerStore ps, Phase phase)
	{
		foreach (MsgVsJob item in tonight.Where((MsgVsJob j) => effects.TryGetValue(j.service, out var value) && value.Key == phase && done.Add(j.id)).ToList())
		{
			string text;
			try
			{
				text = effects[item.service].Value(ps, item);
			}
			catch (Exception ex)
			{
				Log.Error("versus: the effect of " + item.service + " threw: " + ex);
				text = "nothing";
			}
			if (text == null)
			{
				done.Remove(item.id);
				later.Add(item);
				continue;
			}
			LastOutcome = item.service + ": " + text;
			Log.Info("versus: " + item.service + " against our shop: " + text);
			Extras.TryGetValue(item.id, out var value2);
			Extras.Remove(item.id);
			Report(item, text, value2);
		}
	}

	internal static bool IsTheft(string service)
	{
		return service == "bm_petty_thief" || service == "bm_burglar" || service == "bm_crew";
	}

	/// The target's night starts: the jobs it has now are done tonight.
	internal static void NightStarts()
	{
		tonight.Clear();
		done.Clear();
		// Only jobs hired up to the day this night ends; one hired since waits for its own night.
		foreach (MsgVsJob item in VersusFixer.TakeJobs())
		{
			if (Versus.NightLobbyDay > 0 && item.lobbyDay > Versus.NightLobbyDay)
			{
				VersusFixer.KeepJob(item);
			}
			else
			{
				tonight.Add(item);
			}
		}
		// A cut lasts the night and the next day, as an unpaid power bill does; the next night decides again.
		powerCut = tonight.Any((MsgVsJob j) => j.service == "rev_power");
		if (tonight.Count > 0)
		{
			Log.Info("versus: tonight's jobs against us: " + string.Join(", ", tonight.Select((MsgVsJob j) => j.service)));
		}
	}

	/// The morning: nothing of the night stays on.
	internal static void DayStarts(PlayerStore ps)
	{
		RunPhase(ps, Phase.Morning);
		// Opening jobs stay on the kept list (a reload keeps them) until the shutter opens.
		foreach (MsgVsJob item in tonight.Where((MsgVsJob j) => (!IsTheft(j.service) && j.service != "bm_vandal" && j.service != "rev_power" && !effects.ContainsKey(j.service)) || (effects.TryGetValue(j.service, out var value) && value.Key == Phase.Opening)).Concat(later))
		{
			// A job whose effect is not built, or that waits, stays for a later night.
			VersusFixer.KeepJob(item);
		}
		later.Clear();
		tonight.Clear();
	}

	/// The shutter opens: jobs for the opening hired before today run now.
	internal static void Opened(PlayerStore ps)
	{
		int today = Versus.Rules?.lobbyDay ?? 1;
		List<MsgVsJob> list = VersusFixer.TakeJobs();
		foreach (MsgVsJob item in list)
		{
			if (item.lobbyDay < today && effects.TryGetValue(item.service, out var value) && value.Key == Phase.Opening)
			{
				tonight.Add(item);
			}
			else
			{
				VersusFixer.KeepJob(item);
			}
		}
		if (tonight.Count == 0)
		{
			return;
		}
		RunPhase(ps, Phase.Opening);
		foreach (MsgVsJob item in later)
		{
			VersusFixer.KeepJob(item);
		}
		later.Clear();
		tonight.Clear();
	}

	// ---- Theft (PlayerStore.HandleInsurance)

	private static readonly HashSet<string> done = new HashSet<string>(StringComparer.Ordinal);

	internal static void RunThefts(PlayerStore ps)
	{
		foreach (MsgVsJob item in tonight.Where((MsgVsJob j) => IsTheft(j.service) && done.Add(j.id)).ToList())
		{
			MsgVsLoot msgVsLoot = Theft(ps, item);
			Versus.ToHost(KLoot, msgVsLoot);
		}
	}

	private static MsgVsLoot Theft(PlayerStore ps, MsgVsJob job)
	{
		MsgVsLoot msgVsLoot = new MsgVsLoot
		{
			job = job.id,
			service = job.service
		};
		try
		{
			string text = Defence(ps, job.service);
			if (text != null)
			{
				Stopped++;
				msgVsLoot.outcome = "stopped:" + text;
				LastOutcome = msgVsLoot.outcome;
				Log.Info("versus: hired thieves (" + job.service + ") stopped by " + text);
				return msgVsLoot;
			}
			bool isSecurityAlarmActive = ps.isSecurityAlarmActive;
			List<GameItem> list = Pick(ps, job.service);
			if (list.Count == 0)
			{
				msgVsLoot.outcome = "nothing";
				LastOutcome = msgVsLoot.outcome;
				ps.AddNightLog(Lang.Tr("Thieves broke in, but found nothing worth taking."), Red);
				Log.Info("versus: hired thieves (" + job.service + ") found nothing to take");
				return msgVsLoot;
			}
			bool flag = StoreService.GetInsuranceService()?.isUsing ?? false;
			foreach (GameItem item in list)
			{
				string identifier = item.identifier;
				string displayName = item.GetDisplayName();
				int value = (int)Math.Max(0L, item.GetCurrentValue(useRetailMarkup: false, withChild: true, includeEvents: true, forceMarkup: false, 0L));
				if (item.IsGameItemType("MACHINE") || item.IsGameItemType("CONTAINER_TAG"))
				{
					TakenMachinesOrContainers++;
				}
				Subtree subtree = Items.Encode(item);
				if (subtree == null)
				{
					continue;
				}
				if (isSecurityAlarmActive)
				{
					NightLog.BurglaryAlarmFailed(displayName);
				}
				else
				{
					NightLog.BurglaryNoAlarm(displayName);
				}
				ps.StealItem(item);
				if (flag)
				{
					Replace(identifier, value);
					ps.AddNightLog(Lang.Trf("Your insurer replaces the stolen {0}; it will be on your counter in the morning.", displayName), "5c6f46");
				}
				msgVsLoot.items.Add(new VsLootItem
				{
					item = subtree,
					name = displayName,
					value = value,
					heat = Heat(isSecurityAlarmActive, flag)
				});
			}
			msgVsLoot.outcome = "stolen";
			Thefts++;
			LastTakenCount = msgVsLoot.items.Count;
			LastTakenValue = msgVsLoot.items.Sum((VsLootItem i) => i.value);
			LastOutcome = "stolen " + msgVsLoot.items.Count;
			Log.Info("versus: hired thieves (" + job.service + ") took " + string.Join(", ", msgVsLoot.items.Select((VsLootItem i) => i.name + " (" + i.value + ")")) + (flag ? "; the insurer replaces them" : ""));
		}
		catch (Exception ex2)
		{
			msgVsLoot.outcome = "nothing";
			Log.Error("versus: a hired theft threw: " + ex2);
		}
		return msgVsLoot;
	}

	/// What stops the thieves: cartel protection, the Alert perk, or the alarm (a burglar beats it more often, a crew most).
	private static string Defence(PlayerStore ps, string service)
	{
		if (StoreService.GetCartelProtectionService()?.isUsing ?? false)
		{
			ps.AddNightLog(Lang.Tr("The cartel's men turned a crew of thieves away from your door."), "5c6f46");
			return "cartel";
		}
		if (StartingPerk.IsAlert())
		{
			ps.AddNightLog(Lang.Tr("You woke up to thieves at the door and chased them off."), "5c6f46");
			return "alert";
		}
		if (ps.isSecurityAlarmActive)
		{
			int num = MachineAlarm.GetAlarmeStopRate() + 1;
			if (service == "bm_burglar")
			{
				num /= 2;
			}
			else if (service == "bm_crew")
			{
				num /= 4;
			}
			if (RNG.Roll(num))
			{
				NightLog.BurglaryAlarmStopped();
				return "alarm";
			}
		}
		return null;
	}

	/// Petty thief: one item under 70. Burglar: one from the most valuable third of those up to 400.
	/// Crew: two or three, each up to 1000, from the most valuable half.
	private static List<GameItem> Pick(PlayerStore ps, string service)
	{
		List<KeyValuePair<GameItem, long>> list = (from i in Stealable(ps)
			select new KeyValuePair<GameItem, long>(i, i.GetCurrentValue(useRetailMarkup: false, withChild: true, includeEvents: true, forceMarkup: false, 0L)) into p
			where p.Value > 0
			select p).ToList();
		List<GameItem> list2 = new List<GameItem>();
		switch (service)
		{
		case "bm_petty_thief":
		{
			List<KeyValuePair<GameItem, long>> list5 = list.Where((KeyValuePair<GameItem, long> p) => p.Value < 70).ToList();
			if (list5.Count > 0)
			{
				list2.Add(list5[RNG.GetRandomInt(0, list5.Count - 1)].Key);
			}
			break;
		}
		case "bm_burglar":
		{
			List<KeyValuePair<GameItem, long>> list4 = (from p in list
				where p.Value <= 400
				orderby p.Value descending
				select p).ToList();
			list4 = list4.Take(Math.Max(1, (list4.Count + 2) / 3)).ToList();
			if (list4.Count > 0)
			{
				list2.Add(list4[RNG.GetRandomInt(0, list4.Count - 1)].Key);
			}
			break;
		}
		case "bm_crew":
		{
			// Two or three items worth 1000 in all, the best that fit.
			List<KeyValuePair<GameItem, long>> list3 = (from p in list
				where p.Value <= 1000
				orderby p.Value descending
				select p).ToList();
			list3 = list3.Take(Math.Max(6, (list3.Count + 1) / 2)).ToList();
			int num = RNG.GetRandomInt(2, 3);
			long num2 = 0L;
			while (list2.Count < num && list3.Count > 0)
			{
				int randomInt = RNG.GetRandomInt(0, list3.Count - 1);
				KeyValuePair<GameItem, long> keyValuePair = list3[randomInt];
				list3.RemoveAt(randomInt);
				GameItem key = keyValuePair.Key;
				if (num2 + keyValuePair.Value > 1000 || list2.Any((GameItem t) => IsInside(key, t) || IsInside(t, key)))
				{
					continue;
				}
				list2.Add(key);
				num2 += keyValuePair.Value;
			}
			break;
		}
		}
		return list2;
	}

	/// What hired thieves can take: exactly what the game's own burglars can (never a machine or a container).
	private static List<GameItem> Stealable(PlayerStore ps)
	{
		return (from i in ps.GetAllRepoEligibleItems()
			where i != null
			select i).ToList();
	}

	private static bool IsInside(GameItem item, GameItem container)
	{
		return GraphUtils.FindAllChildrenType<GameItem>((GraphNodeStorage)(object)container, (Func<GameItem, bool>)null, (Func<GameItem, bool>)null).Contains(item);
	}

	/// About half the time found at an inspection; more when the theft got past an alarm or an insured shop, and
	/// when the victim stands well with Security.
	private static int Heat(bool beatAlarm, bool insured)
	{
		int num = 50;
		if (beatAlarm)
		{
			num += 15;
		}
		if (insured)
		{
			num += 10;
		}
		num += Math.Max(0, Math.Min(20, VersusFixer.Standing(VersusFixer.Security) / 5));
		return Math.Min(100, num);
	}

	// ---- Vandal (PlayerStore.HandleVandalism) and power cut (PlayerStore.UpdatePowerState)

	internal static void RunVandal(PlayerStore ps)
	{
		RunPhase(ps, Phase.Night);
		foreach (MsgVsJob item in tonight.Where((MsgVsJob j) => j.service == "bm_vandal" && done.Add(j.id)).ToList())
		{
			if (!ps.isVandalized)
			{
				ps.isVandalized = true;
				ps.daySinceLastVandalism = 0;
				ps.AddNightLog(Lang.Tr("Vandals hit your shop in the night."), Red);
			}
			Vandalised++;
			LastOutcome = "vandalised";
			Log.Info("versus: hired vandals hit our shop");
			Versus.ToHost(KLoot, new MsgVsLoot
			{
				job = item.id,
				service = item.service,
				outcome = "done"
			});
		}
	}

	internal static void ApplyPowerCut(PlayerStore ps)
	{
		if (!powerCut || StartingPerk.IsMakeshiftReactor())
		{
			return;
		}
		if (ps.isPowerOn)
		{
			ps.isPowerOn = false;
		}
	}

	internal static void ReportPowerCut(PlayerStore ps)
	{
		foreach (MsgVsJob item in tonight.Where((MsgVsJob j) => j.service == "rev_power" && done.Add(j.id)).ToList())
		{
			bool flag = StartingPerk.IsMakeshiftReactor();
			if (!flag)
			{
				PowerCuts++;
				StoreService powerService = StoreService.GetPowerService();
				if (powerService != null && powerService.unlocked && powerService.isUsing)
				{
					ps.playerCash += powerService.cost;
				}
				ps.AddNightLog(Lang.Tr("Someone cut your shop off the grid: no power tonight or tomorrow. The bill is not charged."), Red);
			}
			LastOutcome = flag ? "power cut: on the reactor" : "power cut";
			Log.Info("versus: hired power cut " + (flag ? "did nothing: our shop runs on its own reactor" : "took our grid power for the night"));
			Versus.ToHost(KLoot, new MsgVsLoot
			{
				job = item.id,
				service = item.service,
				outcome = flag ? "nothing" : "done"
			});
		}
	}

	// ---- Host: on to the buyer

	internal static void ServerLoot(int from, MsgVsLoot m)
	{
		if (m == null)
		{
			return;
		}
		JObject jObject = VersusFixer.HireRecord(m.job);
		if (jObject == null || ((int?)jObject["targetId"]) != from)
		{
			Log.Warn("versus: loot for an unknown job " + m.job + " from " + Net.PlayerName(from));
			return;
		}
		int num = ((int?)jObject["buyerId"]) ?? 0;
		ulong.TryParse(((string)jObject["buyerSteam"]) ?? "", out var result);
		m.buyer = num;
		m.target = ((string)jObject["target"]) ?? "";
		int num2 = ((m.extra as JObject)?["customers"] as JArray)?.Count ?? 0;
		if (m.outcome == UnderWay)
		{
			// Not the outcome yet: the record's outcome, the mood and the gossip wait for it.
			jObject["sentSoFar"] = (((int?)jObject["sentSoFar"]) ?? 0) + num2;
			Versus.RunChanged();
			Log.Info("versus: job " + m.job + " (" + m.service + ") against " + m.target + " is under way: " + num2 + " customer(s) for " + jObject["buyer"]);
		}
		else
		{
			jObject["outcome"] = m.outcome;
			jObject["taken"] = new JArray(m.items.Select((VsLootItem i) => i.name + " (" + i.value + ")"));
			Versus.RunChanged();
			VersusMood.JobOutcome(m.service, m.outcome);
			Log.Info("versus: job " + m.job + " (" + m.service + ") against " + m.target + ": " + m.outcome + ((m.items.Count > 0) ? (", " + m.items.Count + " item(s) for " + jObject["buyer"]) : "") + ((num2 > 0) ? (", " + num2 + " customer(s) for " + jObject["buyer"]) : ""));
		}
		if (Server.ByPlayer.ContainsKey(num))
		{
			Versus.ToPlayer(num, KLoot, m);
		}
		else
		{
			if (!held.TryGetValue(result, out var value))
			{
				value = new List<MsgVsLoot>();
				held[result] = value;
			}
			value.Add(m);
		}
	}

	internal static void OnJoined(PlayerInfo p)
	{
		if (p != null && held.TryGetValue(p.SteamId, out var value))
		{
			held.Remove(p.SteamId);
			foreach (MsgVsLoot item in value)
			{
				item.buyer = p.Id;
				Versus.ToPlayer(p.Id, KLoot, item);
			}
		}
	}

	// ---- Buyer: the counter at the next opening

	internal static void OnLoot(MsgVsLoot m)
	{
		if (m == null)
		{
			return;
		}
		FixerService fixerService = VersusFixer.Find(m.service);
		string text = Lang.Tr(fixerService?.title ?? m.service);
		if (m.outcome == "stolen" && m.items.Count > 0)
		{
			waiting.Add(m);
			SaveWaiting();
			ProbablyTogether.UI.Notices.Show(Lang.Trf("{0}: the job against {1} paid off. It will be on your counter when you open.", text, m.target), "versus");
		}
		else if (m.outcome.StartsWith("stopped", StringComparison.Ordinal))
		{
			ProbablyTogether.UI.Notices.Show(Lang.Trf("{0}: the job against {1} was stopped.", text, m.target), "versus");
		}
		else if (m.outcome == "nothing")
		{
			ProbablyTogether.UI.Notices.Show(Lang.Trf("{0}: the job against {1} came to nothing.", text, m.target), "versus");
		}
		else if (m.outcome == PartlyDone)
		{
			ProbablyTogether.UI.Notices.Show(Lang.Trf("{0}: the job against {1} ran out of time, partly done.", text, m.target), "versus");
		}
		// A job under way says nothing here: what it passed on has its own notice.
		else if (m.outcome != UnderWay)
		{
			ProbablyTogether.UI.Notices.Show(Lang.Trf("{0}: the job against {1} is done.", text, m.target), "versus");
		}
		if (buyerEffects.TryGetValue(m.service ?? "", out var value2))
		{
			try
			{
				value2(m);
			}
			catch (Exception ex)
			{
				Log.Error("versus: our side of " + m.service + " threw: " + ex);
			}
		}
		LastOutcome = "buyer: " + m.outcome;
		Log.Info("versus: our job " + m.job + " (" + m.service + ") against " + m.target + ": " + m.outcome);
		PlayerStore store = Game.Store;
		if (store != null && (int)store.storeState == 1)
		{
			Deliver(store);
		}
	}

	private static readonly List<KeyValuePair<string, int>> replacements = new List<KeyValuePair<string, int>>();

	private static string ReplacementsFile => (Versus.RunFolder != null) ? (Versus.RunFolder + "/replacements.json") : null;

	/// The insurer's replacement for an item lost in the night, put on the counter at the next opening.
	internal static void Replace(string identifier, int value)
	{
		replacements.Add(new KeyValuePair<string, int>(identifier, value));
		SaveReplacements();
	}

	private static void SaveReplacements()
	{
		try
		{
			if (ReplacementsFile != null)
			{
				File.WriteAllText(ReplacementsFile, new JArray(replacements.Select((KeyValuePair<string, int> r) => new JObject
				{
					["id"] = r.Key,
					["value"] = r.Value
				}).Concat(placedReplacements.Select((KeyValuePair<string, int> r) => new JObject
				{
					["id"] = r.Key,
					["value"] = r.Value,
					["placed"] = true
				}))).ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the insurer's replacements could not be kept: " + ex.Message);
		}
	}

	internal static void LoadReplacements()
	{
		replacements.Clear();
		placedReplacements.Clear();
		committingReplacements.Clear();
		try
		{
			if (ReplacementsFile != null && File.Exists(ReplacementsFile))
			{
				foreach (JToken item in JArray.Parse(File.ReadAllText(ReplacementsFile)))
				{
					KeyValuePair<string, int> r = new KeyValuePair<string, int>((string)item["id"], ((int?)item["value"]) ?? 0);
					if (((bool?)item["placed"]) ?? false)
					{
						placedReplacements.Add(r);
					}
					else
					{
						replacements.Add(r);
					}
				}
			}
			replacementsFor = ReplacementsFile;
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the insurer's replacements could not be read: " + ex.Message);
		}
	}

	internal static int ReplacementsWaiting => replacements.Count;

	internal static int ReplacementsDelivered;

	private static void DeliverReplacements(PlayerStore ps)
	{
		if (replacements.Count == 0)
		{
			return;
		}
		foreach (KeyValuePair<string, int> item in replacements.ToList())
		{
			try
			{
				ps.AddDirectSellingItemToTable(item.Key, isOwend: true);
				ReplacementsDelivered++;
				Log.Info("versus: the insurer's " + item.Key + " is on our counter");
			}
			catch (Exception ex)
			{
				ps.playerCash += item.Value;
				Log.Warn("versus: the insurer could not replace " + item.Key + " (" + ex.Message + "); paid " + item.Value);
			}
		}
		placedReplacements.AddRange(replacements);
		replacements.Clear();
		SaveReplacements();
	}

	/// The shutter opens: hired loot lands on the counter, marked stolen; the insurer's replacements too.
	internal static void Deliver(PlayerStore ps)
	{
		CheckLoad();
		if (ps != null)
		{
			DeliverReplacements(ps);
		}
		if (waiting.Count == 0 || ps == null)
		{
			return;
		}
		foreach (MsgVsLoot item in waiting.ToList())
		{
			foreach (VsLootItem item2 in item.items)
			{
				try
				{
					GameItem gameItem = Items.Decode(item2.item);
					if (gameItem == null)
					{
						ps.playerCash += item2.value;
						Log.Warn("versus: " + item2.name + " did not unpack; its value " + item2.value + " instead");
						continue;
					}
					Outings.Renumber(gameItem);
					ps.AddDirectSellingItemToTable(gameItem, isOwend: true, isStolen: true, ignorePerk: false, item2.heat);
					StolenHelper.SetHeat(gameItem, item2.heat);
					Delivered++;
					Log.Info("versus: " + item2.name + " is on our counter (hot " + item2.heat + ")");
				}
				catch (Exception ex)
				{
					ps.playerCash += item2.value;
					Log.Error("versus: putting " + item2.name + " on our counter threw (its value " + item2.value + " instead): " + ex);
				}
			}
			waiting.Remove(item);
			placedLoot.Add(item);
		}
		SaveWaiting();
	}

	private static string WaitingFile => (Versus.RunFolder != null) ? (Versus.RunFolder + "/loot.json") : null;

	private static void SaveWaiting()
	{
		try
		{
			if (WaitingFile != null)
			{
				File.WriteAllText(WaitingFile, new JObject
				{
					["waiting"] = JArray.FromObject(waiting, Wire.Serializer),
					["placed"] = JArray.FromObject(placedLoot, Wire.Serializer)
				}.ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the loot waiting for our counter could not be kept: " + ex.Message);
		}
	}

	internal static void LoadWaiting()
	{
		waiting.Clear();
		placedLoot.Clear();
		committingLoot.Clear();
		try
		{
			if (WaitingFile != null && File.Exists(WaitingFile))
			{
				// An array is the file before placed loot was kept.
				JToken jToken = JToken.Parse(File.ReadAllText(WaitingFile));
				JArray jArray = (jToken as JArray) ?? (jToken["waiting"] as JArray);
				waiting.AddRange(jArray?.ToObject<List<MsgVsLoot>>(Wire.Serializer) ?? new List<MsgVsLoot>());
				placedLoot.AddRange((jToken is JObject) ? ((jToken["placed"] as JArray)?.ToObject<List<MsgVsLoot>>(Wire.Serializer) ?? new List<MsgVsLoot>()) : new List<MsgVsLoot>());
			}
			waitingFor = WaitingFile;
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the loot waiting for our counter could not be read: " + ex.Message);
		}
	}

	internal static int Waiting => waiting.Sum((MsgVsLoot l) => l.items.Count);

	/// Loot and replacements put on the counter since the game's last save.
	internal static int Placed => placedLoot.Sum((MsgVsLoot l) => l.items.Count) + placedReplacements.Count;

	// ---- The game's save holds what was placed

	private static readonly List<MsgVsLoot> placedLoot = new List<MsgVsLoot>();

	private static readonly List<KeyValuePair<string, int>> placedReplacements = new List<KeyValuePair<string, int>>();

	private static readonly List<MsgVsLoot> committingLoot = new List<MsgVsLoot>();

	private static readonly List<KeyValuePair<string, int>> committingReplacements = new List<KeyValuePair<string, int>>();

	private static string waitingFor;

	private static string replacementsFor;

	private static int placedLoads;

	private static void EnsureLoaded()
	{
		if (WaitingFile != null && waitingFor != WaitingFile)
		{
			LoadWaiting();
		}
		if (ReplacementsFile != null && replacementsFor != ReplacementsFile)
		{
			LoadReplacements();
		}
	}

	/// After a game load: loot and replacements placed since the last save are not in the save loaded, so they wait again.
	internal static void CheckLoad()
	{
		if (placedLoads == VersusUnsaved.Loads)
		{
			return;
		}
		placedLoads = VersusUnsaved.Loads;
		EnsureLoaded();
		if (placedLoot.Count > 0)
		{
			Log.Info("versus: the game loaded a save from before " + placedLoot.Count + " job(s)' loot was saved (" + string.Join(", ", placedLoot.Select((MsgVsLoot l) => l.job)) + "); it waits for our next opening again");
			waiting.InsertRange(0, placedLoot);
			placedLoot.Clear();
			SaveWaiting();
		}
		if (placedReplacements.Count > 0)
		{
			Log.Info("versus: the game loaded a save from before " + placedReplacements.Count + " of the insurer's replacements were saved; they wait for our next opening again");
			replacements.InsertRange(0, placedReplacements);
			placedReplacements.Clear();
			SaveReplacements();
		}
	}

	internal static void SaveStarting()
	{
		CheckLoad();
		if (placedLoot.Count > 0)
		{
			committingLoot.AddRange(placedLoot);
			placedLoot.Clear();
			SaveWaiting();
		}
		if (placedReplacements.Count > 0)
		{
			committingReplacements.AddRange(placedReplacements);
			placedReplacements.Clear();
			SaveReplacements();
		}
		if (committingLoot.Count > 0 || committingReplacements.Count > 0)
		{
			Log.Info("versus: the game's save holds " + committingLoot.Count + " job(s)' loot and " + committingReplacements.Count + " of the insurer's replacements; they are delivered");
		}
	}

	internal static void SaveFailed()
	{
		if (committingLoot.Count > 0)
		{
			placedLoot.AddRange(committingLoot);
			committingLoot.Clear();
			SaveWaiting();
			Log.Warn("versus: the game's save failed; the loot placed stays unsaved");
		}
		if (committingReplacements.Count > 0)
		{
			placedReplacements.AddRange(committingReplacements);
			committingReplacements.Clear();
			SaveReplacements();
			Log.Warn("versus: the game's save failed; the insurer's replacements placed stay unsaved");
		}
	}

	internal static void SaveDone()
	{
		committingLoot.Clear();
		committingReplacements.Clear();
	}

	internal static void Reset()
	{
		tonight.Clear();
		later.Clear();
		powerCut = false;
		held.Clear();
		waiting.Clear();
		replacements.Clear();
		placedLoot.Clear();
		placedReplacements.Clear();
		committingLoot.Clear();
		committingReplacements.Clear();
		waitingFor = null;
		replacementsFor = null;
		LastOutcome = "";
	}
}

[HarmonyPatch(typeof(PlayerStore), "HandleInsurance")]
internal static class VersusTheftPatch
{
	private static void Prefix(PlayerStore __instance)
	{
		if (Net.Versus)
		{
			VersusEffects.RunThefts(__instance);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "HandleVandalism")]
internal static class VersusVandalPatch
{
	private static void Postfix(PlayerStore __instance)
	{
		if (Net.Versus)
		{
			VersusEffects.RunVandal(__instance);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "UpdatePowerState")]
internal static class VersusPowerStatePatch
{
	private static void Postfix(PlayerStore __instance)
	{
		if (Net.Versus && VersusEffects.PowerCutTonight)
		{
			VersusEffects.ApplyPowerCut(__instance);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "HandlePower")]
internal static class VersusPowerReportPatch
{
	private static void Postfix(PlayerStore __instance)
	{
		if (Net.Versus && VersusEffects.PowerCutTonight)
		{
			VersusEffects.ReportPowerCut(__instance);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "BeginDay")]
internal static class VersusDayBeginsPatch
{
	private static void Postfix(PlayerStore __instance)
	{
		if (Net.Versus)
		{
			VersusEffects.DayStarts(__instance);
		}
	}
}

[HarmonyPatch(typeof(StoreShutterButton), "OnShutterDoorOpenMorning")]
internal static class VersusLootDeliveryPatch
{
	private static void Postfix()
	{
		if (Net.Versus)
		{
			VersusEffects.Deliver(Game.Store);
			VersusEffects.Opened(Game.Store);
		}
	}
}
