using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// The district's mood as the host has it, sent to every copy. The windows are lobby days, both ends counted (0: none).
public sealed class MsgVsMood
{
	/// From Min (turmoil) to Max (prosperity).
	public int mood;

	/// turmoil, neutral, prosperity
	public string state = "neutral";

	public int turmoilFrom;

	public int turmoilUntil;

	public int prosperityFrom;

	public int prosperityUntil;

	public int crackdownFrom;

	public int crackdownUntil;

	public int unrestFrom;

	public int unrestUntil;

	public int turmoilEvents;

	public int prosperityEvents;

	public int crackdowns;

	public int unrests;
}

/// The host's record, kept in the run folder.
public sealed class VsMoodRecord
{
	public MsgVsMood now = new MsgVsMood();

	/// The lobby day the mood was last on: a later one means that many nights are due.
	public int day;

	/// Lobby days of hired thefts and raids that got in, for the crackdown and the unrest.
	public List<int> thefts = new List<int>();

	public List<int> raids = new List<int>();

	/// By Steam id: the game day whose previous day's profit was counted.
	public Dictionary<string, int> profitDay = new Dictionary<string, int>();

	/// The last lobby day a mood price shift was started for.
	public int shiftDay;
}

public sealed class MsgVsMoodAsk
{
	public int lobbyDay;
}

public sealed class MsgVsMoodPush
{
	public string kind = "";
}

/// Versus: the district mood. Feuds (fixer jobs, raids, thefts, walk-outs) push it toward turmoil; trade between the
/// shops (filled requests, each shop's daily profit) toward prosperity; every night it settles toward neutral. Crossing a
/// threshold starts a market event for every shop and makes the news. A run of hired thefts brings a Security crackdown;
/// a run of raids makes the Revolution bolder.
public static class VersusMood
{
	internal const string KState = "vs.mood.state";

	internal const string KAsk = "vs.mood.ask";

	internal const string KPush = "vs.mood.push";

	public const int Min = -100;

	public const int Max = 100;

	public const int TurmoilAt = -40;

	public const int TurmoilEndsAt = -15;


	public const int ProsperityAt = 40;

	public const int ProsperityEndsAt = 15;


	public const int TheftWeight = -12;

	public const int RaidWeight = -12;

	public const int JobWeight = -6;

	/// A job that was stopped or came to nothing.
	public const int FailedJobWeight = -2;

	public const int WalkOutWeight = -8;

	public const int RequestWeight = 20;

	/// One point for this much of a shop's daily profit, up to ProfitDayMax a shop a day; losses count nothing.
	public const int ProfitPerPoint = 250;

	public const int ProfitDayMax = 6;

	/// Points the mood moves toward neutral each night.
	public const int Decay = 2;

	/// Lobby days the turmoil or prosperity market event runs.
	public const int EventDays = 1;

	public const int WeekDays = 7;

	public const int CrackdownThefts = 3;

	public const int CrackdownDays = 3;

	public const int UnrestRaids = 2;

	public const int UnrestDays = 3;

	/// Turmoil: nights without insurance added to the game's count for its theft roll (5% each).
	public const int TurmoilTheftNights = 3;

	public const int ProsperityBudgetPercent = 10;

	/// Crackdown: the crime a trade adds, in percent.
	public const int CrackdownCrimePercent = 150;

	public const int UnrestRevolutionFactor = 2;

	// Host
	private static VsMoodRecord kept = new VsMoodRecord();

	private static string loadedFor;

	// This copy: the mood the host last sent.
	private static MsgVsMood view = new MsgVsMood();

	private static string viewRun;

	private static PlayerStore seenStore;

	private static string inspectedFor = "";

	public static int StatesReceived;

	public static int Pushes;

	public static int TheftsRaised;

	public static int BudgetsRaised;

	public static int CrimeBoosts;

	public static int RevolutionBoosts;

	public static int CrackdownInspectors;

	public static string LastChange = "";

	public static int Mood => View.mood;

	public static string MoodState => View.state;

	public static int TurmoilEvents => View.turmoilEvents;

	public static int ProsperityEvents => View.prosperityEvents;

	public static int Crackdowns => View.crackdowns;

	public static int Unrests => View.unrests;

	public static int NewsPosted => VersusNews.NewsPosted;

	public static int NewsShown => VersusNews.NewsShown;

	public static string LastNews => VersusNews.LastNews;

	internal static MsgVsMood View
	{
		get
		{
			string text = Versus.Rules?.run ?? "";
			if (text != viewRun)
			{
				viewRun = text;
				view = new MsgVsMood();
			}
			return view;
		}
	}

	/// The mood's market event for one lobby day, as VersusMarket names a price shift from its source and first goods.
	public static string TurmoilEventId(int lobbyDay)
	{
		return VersusMarket.CustomPrefix + "mood" + lobbyDay + "_weapon_up";
	}

	public static string ProsperityEventId(int lobbyDay)
	{
		return VersusMarket.CustomPrefix + "mood" + lobbyDay + "_treat_up";
	}

	[SystemInit]
	private static void Init()
	{
		Versus.RegisterKind(KAsk, ServerAsk, null);
		Versus.RegisterKind(KPush, ServerPush, null);
		Versus.RegisterKind(KState, null, ClientState);
	}

	private static int LobbyToday => Versus.Rules?.lobbyDay ?? 1;

	/// The weakest and strongest price change of a mood, at its threshold and at the end of the scale.
	public const int WeakestPercent = 10;

	public const int StrongestPercent = 25;

	/// How hard a mood moves prices: the weakest at its threshold, the strongest at the end of the scale.
	public static int Percent(int mood)
	{
		int num = Math.Abs(mood);
		int num2 = Math.Abs(TurmoilAt);
		if (num <= num2)
		{
			return WeakestPercent;
		}
		return WeakestPercent + (int)Math.Round((double)((StrongestPercent - WeakestPercent) * Math.Min(num - num2, Max - num2)) / (double)(Max - num2));
	}

	public static int LastPercent;

	private static List<VsMarketNeg> TurmoilShifts(int p)
	{
		return new List<VsMarketNeg>
		{
			new VsMarketNeg { type = "WEAPON", value = p },
			new VsMarketNeg { type = "AMMUNITION", value = p },
			new VsMarketNeg { type = "MEDICAL", value = p },
			new VsMarketNeg { type = "FOOD", value = -p },
			new VsMarketNeg { type = "HOUSEHOLD_GOOD", value = -p }
		};
	}

	private static List<VsMarketNeg> ProsperityShifts(int p)
	{
		return new List<VsMarketNeg>
		{
			new VsMarketNeg { type = "TREAT", value = p },
			new VsMarketNeg { type = "HOUSEHOLD_GOOD", value = p },
			new VsMarketNeg { type = "FOOD", value = p },
			new VsMarketNeg { type = "WATER", value = p }
		};
	}

	// ---- Host: what moves the mood

	/// Lobby days from now to the next morning: 0 while the host's own shop is still in the night after a bedtime.
	private static int NextMorningIn()
	{
		if (Game.ShopLoaded && VersusMarket.LobbyDayOf(Game.Day) < LobbyToday)
		{
			return 0;
		}
		return 1;
	}

	private static bool Hosting => Net.Versus && Net.LinkServer && Versus.Rules != null && !Versus.Ended;

	/// Host: a fixer job's outcome came in (VersusEffects.ServerLoot).
	internal static void JobOutcome(string service, string outcome)
	{
		if (!Hosting || string.IsNullOrEmpty(service))
		{
			return;
		}
		Load();
		bool flag = (outcome ?? "").StartsWith("stopped", StringComparison.Ordinal);
		int delta;
		string why;
		if (VersusEffects.IsTheft(service))
		{
			delta = flag ? FailedJobWeight : TheftWeight;
			why = flag ? "a hired theft was stopped" : "a hired break-in";
			if (!flag)
			{
				kept.thefts.Add(LobbyToday);
			}
		}
		else if (service == VersusEffectsRaid.Service)
		{
			delta = flag ? FailedJobWeight : RaidWeight;
			why = flag ? "a raid was stopped" : "a raid";
			if (!flag)
			{
				kept.raids.Add(LobbyToday);
			}
		}
		else if (flag || outcome == "nothing")
		{
			delta = FailedJobWeight;
			why = "a fixer job came to nothing";
		}
		else
		{
			delta = JobWeight;
			why = "a fixer job landed";
		}
		Change(delta, why, NextMorningIn());
	}

	/// Host: a cheated customer walked out (VersusWalkOuts.ServerOut).
	internal static void WalkOut()
	{
		if (Hosting)
		{
			Load();
			Change(WalkOutWeight, "a walk-out", NextMorningIn());
		}
	}

	/// Host: one shop filled another's request (VersusRequests.ServerFill).
	internal static void RequestFilled()
	{
		if (Hosting)
		{
			Load();
			Change(RequestWeight, "a request filled between rivals", NextMorningIn());
		}
	}

	/// Host: a shop owns its shop outright (Versus.ServerStatus).
	internal static void Buyout(string name)
	{
		if (!Net.Versus || !Net.LinkServer || Versus.Rules == null)
		{
			return;
		}
		string text = (name ?? "").Replace("<", "").Replace(">", "").Trim();
		VersusNews.Post(Lang.Trf("{0} buys out their shop", text), Lang.Trf("{0} has paid off their shop and owns it outright. The rest of the district takes note.", text), now: true);
	}

	/// Test only (a bot run): the host takes the push as if the thing had happened.
	internal static void Push(string kind)
	{
		if (Args.Bot != null && Net.Versus && Versus.Rules != null)
		{
			Versus.ToHost(KPush, new MsgVsMoodPush
			{
				kind = kind ?? ""
			});
		}
	}

	private static void ServerPush(int player, JToken d)
	{
		MsgVsMoodPush msgVsMoodPush = Wire.To<MsgVsMoodPush>(d);
		if (Args.Bot == null || msgVsMoodPush == null || !Hosting)
		{
			return;
		}
		Pushes++;
		Log.Info("versus: a test push from " + Net.PlayerName(player) + ": " + msgVsMoodPush.kind);
		switch (msgVsMoodPush.kind)
		{
		case "theft":
			JobOutcome("bm_petty_thief", "stolen");
			break;
		case "raid":
			JobOutcome(VersusEffectsRaid.Service, "done");
			break;
		case "job":
			JobOutcome("bm_vandal", "done");
			break;
		case "walkout":
			WalkOut();
			break;
		case "request":
			RequestFilled();
			break;
		case "profit":
			Load();
			Change(ProfitDayMax, "a profitable day", NextMorningIn());
			break;
		}
	}

	private static void Change(int delta, string why, int startIn)
	{
		MsgVsMood now = kept.now;
		int mood = now.mood;
		now.mood = Math.Max(Min, Math.Min(Max, now.mood + delta));
		LastChange = why + " (" + ((delta >= 0) ? "+" : "") + delta + ")";
		Log.Info("versus: the district mood " + mood + " -> " + now.mood + ": " + LastChange);
		Evaluate(startIn);
		Save();
		Send();
	}

	/// The thresholds, the crackdown and the unrest; whatever starts runs from the next morning.
	private static void Evaluate(int startIn)
	{
		MsgVsMood now = kept.now;
		int num = LobbyToday + startIn;
		string state = now.state;
		if (now.state == "turmoil" && now.mood > TurmoilEndsAt)
		{
			now.state = "neutral";
			now.turmoilUntil = Math.Min(now.turmoilUntil, num - 1);
			Log.Info("versus: the district is out of turmoil (" + now.mood + ")");
			VersusNews.Post(Lang.Tr("The district calms down"), Lang.Tr("The break-ins and feuds have quieted. Shopkeepers are opening their shutters a little wider again."));
		}
		else if (now.state == "prosperity" && now.mood < ProsperityEndsAt)
		{
			now.state = "neutral";
			now.prosperityUntil = Math.Min(now.prosperityUntil, num - 1);
			Log.Info("versus: the district's boom is over (" + now.mood + ")");
			VersusNews.Post(Lang.Tr("The boom cools off"), Lang.Tr("Trade in the district has settled back to its usual pace."));
		}
		if (now.state != "turmoil" && now.mood <= TurmoilAt)
		{
			now.state = "turmoil";
			now.turmoilFrom = num;
			now.turmoilUntil = num;
			if (now.prosperityUntil >= num)
			{
				now.prosperityUntil = num - 1;
			}
			now.turmoilEvents++;
			Log.Info("versus: the district falls into turmoil (" + now.mood + ") from lobby day " + num);
			VersusNews.Post(Lang.Tr("District in turmoil"), Lang.Tr("Break-ins and feuds between shopkeepers have the district on edge. Weapons and medicine are in demand, food and household goods go cheap, and thieves are out at night. Lock your doors."));
		}
		else if (now.state != "prosperity" && now.mood >= ProsperityAt)
		{
			now.state = "prosperity";
			now.prosperityFrom = num;
			now.prosperityUntil = num;
			if (now.turmoilUntil >= num)
			{
				now.turmoilUntil = num - 1;
			}
			now.prosperityEvents++;
			Log.Info("versus: the district booms (" + now.mood + ") from lobby day " + num);
			VersusNews.Post(Lang.Tr("Good times in the district"), Lang.Tr("Trade between the shops is booming. Customers have a little more to spend, and household goods, food, water and treats are in demand."));
		}
		// One shift a day: set at the night before, or when the district has just changed.
		if (startIn == 0 || now.state != state)
		{
			Shift(startIn);
		}
		int oldest = LobbyToday - (WeekDays - 1);
		kept.thefts.RemoveAll((int d) => d < oldest);
		kept.raids.RemoveAll((int d) => d < oldest);
		if (kept.thefts.Count >= CrackdownThefts && now.crackdownUntil < num)
		{
			now.crackdownFrom = num;
			now.crackdownUntil = num + CrackdownDays - 1;
			now.crackdowns++;
			Log.Info("versus: " + kept.thefts.Count + " hired thefts this week: a Security crackdown from lobby day " + num + " to " + now.crackdownUntil);
			kept.thefts.Clear();
			VersusNews.Post(Lang.Tr("Security cracks down"), Lang.Tr("A string of break-ins has Security out in force. For the next few days every shop draws more attention, and inspectors are making the rounds."));
		}
		if (kept.raids.Count >= UnrestRaids && now.unrestUntil < num)
		{
			now.unrestFrom = num;
			now.unrestUntil = num + UnrestDays - 1;
			now.unrests++;
			Log.Info("versus: " + kept.raids.Count + " raids this week: the Revolution is bolder from lobby day " + num + " to " + now.unrestUntil);
			kept.raids.Clear();
			VersusNews.Post(Lang.Tr("The Revolution grows bolder"), Lang.Tr("After a run of raids, revolutionaries walk the district openly. Expect more of them at your counter for the next few days."));
		}
	}

	/// While the district is in turmoil or booming, each lobby day gets its own price shift, as strong as the mood is then.
	private static void Shift(int startIn)
	{
		MsgVsMood now = kept.now;
		int num = LobbyToday + startIn;
		if (now.state == "neutral" || kept.shiftDay >= num)
		{
			return;
		}
		kept.shiftDay = num;
		int p = Percent(now.mood);
		LastPercent = p;
		if (now.state == "turmoil")
		{
			now.turmoilUntil = Math.Max(now.turmoilUntil, num);
			VersusMarket.PriceShiftForAll(TurmoilShifts(p), startIn, EventDays, known: true, name: Lang.Tr("District in turmoil"), source: "mood" + num + "_");
		}
		else
		{
			now.prosperityUntil = Math.Max(now.prosperityUntil, num);
			VersusMarket.PriceShiftForAll(ProsperityShifts(p), startIn, EventDays, known: true, name: Lang.Tr("District boom"), source: "mood" + num + "_");
		}
		Log.Info("versus: the district's " + now.state + " moves prices " + p + "% on lobby day " + num + " (mood " + now.mood + ")");
	}

	/// Each night: every shop's profit of its last full day, then the settling toward neutral.
	private static void Night()
	{
		MsgVsMood now = kept.now;
		int mood = now.mood;
		int num = 0;
		foreach (VsRow item in Versus.Board.ToList())
		{
			if (item == null || item.steam == 0L || item.retired || item.day <= 0 || item.state == "starting" || item.state == "loading")
			{
				continue;
			}
			string key = item.steam.ToString(CultureInfo.InvariantCulture);
			if (kept.profitDay.TryGetValue(key, out var value) && value >= item.day)
			{
				continue;
			}
			kept.profitDay[key] = item.day;
			num += Math.Max(0, Math.Min(ProfitDayMax, item.pnlYesterday / ProfitPerPoint));
		}
		now.mood = Math.Max(Min, Math.Min(Max, now.mood + num));
		if (now.mood > 0)
		{
			now.mood = Math.Max(0, now.mood - Decay);
		}
		else if (now.mood < 0)
		{
			now.mood = Math.Min(0, now.mood + Decay);
		}
		LastChange = "the night (profit +" + num + ", settling " + Decay + ")";
		Log.Info("versus: the night of lobby day " + (LobbyToday - 1) + ": the district mood " + mood + " -> " + now.mood + " (profit +" + num + ")");
		Evaluate(0);
	}

	private static void ServerAsk(int player, JToken d)
	{
		if (Net.LinkServer && Versus.Rules != null)
		{
			Load();
			Versus.ToPlayer(player, KState, kept.now);
		}
	}

	private static void Send()
	{
		Versus.Broadcast(KState, kept.now);
	}

	/// Host: a bedtime moved the lobby day.
	private static void HostTick()
	{
		if (!Hosting)
		{
			return;
		}
		Load();
		if (kept.day <= 0)
		{
			kept.day = LobbyToday;
			Save();
			return;
		}
		if (LobbyToday <= kept.day)
		{
			return;
		}
		kept.day = LobbyToday;
		Night();
		Save();
		Send();
	}

	// ---- Every copy

	private static void ClientState(JToken d)
	{
		MsgVsMood msgVsMood = Wire.To<MsgVsMood>(d);
		if (msgVsMood == null)
		{
			return;
		}
		MsgVsMood msgVsMood2 = View;
		view = msgVsMood;
		StatesReceived++;
		if (msgVsMood2.state != msgVsMood.state || msgVsMood2.crackdowns != msgVsMood.crackdowns || msgVsMood2.unrests != msgVsMood.unrests)
		{
			Log.Info("versus: the district mood is " + msgVsMood.mood + " (" + msgVsMood.state + ")" + Describe(msgVsMood));
		}
	}

	private static string Describe(MsgVsMood m)
	{
		return ((m.turmoilFrom > 0) ? (", turmoil " + m.turmoilFrom + "-" + m.turmoilUntil) : "") + ((m.prosperityFrom > 0) ? (", prosperity " + m.prosperityFrom + "-" + m.prosperityUntil) : "") + ((m.crackdownFrom > 0) ? (", crackdown " + m.crackdownFrom + "-" + m.crackdownUntil) : "") + ((m.unrestFrom > 0) ? (", unrest " + m.unrestFrom + "-" + m.unrestUntil) : "");
	}

	internal static void Ask()
	{
		if (Net.Versus && Versus.Rules != null)
		{
			Versus.ToHost(KAsk, new MsgVsMoodAsk
			{
				lobbyDay = LobbyToday
			});
		}
	}

	private static bool In(int from, int until, int day)
	{
		return from > 0 && day >= from && day <= until;
	}

	/// The lobby day whose night it is (after a bedtime the lobby day has already moved on).
	private static int NightDay => (Versus.NightLobbyDay > 0) ? Versus.NightLobbyDay : LobbyToday;

	public static bool TurmoilActive => Net.Versus && In(View.turmoilFrom, View.turmoilUntil, LobbyToday);

	public static bool TurmoilTonight => Net.Versus && In(View.turmoilFrom, View.turmoilUntil, NightDay);

	public static bool ProsperityActive => Net.Versus && In(View.prosperityFrom, View.prosperityUntil, LobbyToday);

	public static bool CrackdownActive => Net.Versus && In(View.crackdownFrom, View.crackdownUntil, LobbyToday);

	public static bool UnrestActive => Net.Versus && In(View.unrestFrom, View.unrestUntil, LobbyToday);

	/// Turmoil: the game's nightly theft roll for an uninsured shop counts more nights without insurance.
	internal static int RaiseTheft(PlayerStore ps)
	{
		if (ps == null || !TurmoilTonight)
		{
			return 0;
		}
		ps.dayWithoutInsurance += TurmoilTheftNights;
		TheftsRaised++;
		return TurmoilTheftNights;
	}

	internal static void LowerTheft(PlayerStore ps, int raised)
	{
		if (ps != null && raised > 0 && ps.dayWithoutInsurance >= raised)
		{
			ps.dayWithoutInsurance -= raised;
		}
	}

	/// Prosperity: a little more on what the game gave a customer to spend.
	internal static void RaiseBudget(StoreClient c, int before)
	{
		if (c == null || !c.useClientBudget || before <= 0 || !ProsperityActive)
		{
			return;
		}
		c.ModBudget((int)Math.Round(before * ProsperityBudgetPercent / 100.0));
		BudgetsRaised++;
	}

	internal static int Crime(int amount)
	{
		if (amount <= 0 || !CrackdownActive)
		{
			return amount;
		}
		CrimeBoosts++;
		return amount * CrackdownCrimePercent / 100;
	}

	internal static int RevolutionChance(int chance)
	{
		if (chance <= 0 || !UnrestActive)
		{
			return chance;
		}
		RevolutionBoosts++;
		return chance * UnrestRevolutionFactor;
	}

	/// The shutter opens on a crackdown's first day: the game's own inspector is first in line.
	internal static void Opened(PlayerStore ps)
	{
		if (ps?.storeClientManager?.clientStack == null || !CrackdownActive || LobbyToday != View.crackdownFrom)
		{
			return;
		}
		string text = (Versus.Rules?.run ?? "") + "-" + LobbyToday;
		if (inspectedFor == text)
		{
			return;
		}
		inspectedFor = text;
		StoreClientManager storeClientManager = ps.storeClientManager;
		if (storeClientManager.clientStack.Any((StoreClient c) => c != null && c.identifier == VersusEffectsSecurity.InspectorId))
		{
			Log.Info("versus: the crackdown's inspector was already in our line");
			return;
		}
		StoreClient storeClient = StoreClientList.CreateInspectionClient(1);
		storeClientManager.AddNextClient(storeClient);
		if (storeClientManager.clientStack.Contains(storeClient))
		{
			CrackdownInspectors++;
			Log.Info("versus: the crackdown puts an inspector first in our line");
		}
	}

	[SystemTick]
	private static void Tick()
	{
		if (!Net.Versus || Versus.Rules == null)
		{
			return;
		}
		HostTick();
		PlayerStore store = Game.Store;
		if (Game.ShopLoaded && store != null && store != seenStore)
		{
			seenStore = store;
			Ask();
		}
	}

	internal static void Morning()
	{
		Ask();
	}

	private static string File0 => (Versus.RunFolder != null) ? (Versus.RunFolder + "/mood.json") : null;

	private static void Load()
	{
		if (loadedFor == Versus.RunFolder)
		{
			return;
		}
		loadedFor = Versus.RunFolder;
		kept = new VsMoodRecord();
		try
		{
			if (File0 != null && File.Exists(File0))
			{
				kept = JObject.Parse(File.ReadAllText(File0)).ToObject<VsMoodRecord>() ?? new VsMoodRecord();
				kept.now = kept.now ?? new MsgVsMood();
				kept.thefts = kept.thefts ?? new List<int>();
				kept.raids = kept.raids ?? new List<int>();
				kept.profitDay = kept.profitDay ?? new Dictionary<string, int>();
				Log.Info("versus: the district mood is back at " + kept.now.mood + " (" + kept.now.state + ") on lobby day " + kept.day);
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the district mood could not be read: " + ex.Message);
		}
	}

	private static void Save()
	{
		try
		{
			if (File0 != null)
			{
				File.WriteAllText(File0, JObject.FromObject(kept).ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the district mood could not be kept: " + ex.Message);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "HandleInsurance")]
internal static class VersusMoodTheftPatch
{
	private static void Prefix(PlayerStore __instance, out int __state)
	{
		__state = Net.Versus ? VersusMood.RaiseTheft(__instance) : 0;
	}

	private static void Postfix(PlayerStore __instance, int __state)
	{
		VersusMood.LowerTheft(__instance, __state);
	}
}

[HarmonyPatch(typeof(StoreClient), "ApplyBudgetModifier")]
internal static class VersusMoodBudgetPatch
{
	private static void Prefix(StoreClient __instance, out int __state)
	{
		__state = __instance.GetBudget();
	}

	private static void Postfix(StoreClient __instance, int __state)
	{
		if (Net.Versus)
		{
			VersusMood.RaiseBudget(__instance, __state);
		}
	}
}

[HarmonyPatch(typeof(SecData), "CommitCrime")]
internal static class VersusMoodCrimePatch
{
	private static void Prefix(ref int amount)
	{
		if (Net.Versus)
		{
			amount = VersusMood.Crime(amount);
		}
	}
}

[HarmonyPatch(typeof(StoreClientManager), "GetRevolutionClientChance")]
internal static class VersusMoodRevolutionPatch
{
	private static void Postfix(ref int __result)
	{
		if (Net.Versus)
		{
			__result = VersusMood.RevolutionChance(__result);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "OnShutterOpened")]
internal static class VersusMoodOpenPatch
{
	private static void Postfix(PlayerStore __instance)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusMood.Opened(__instance);
		}
		catch (Exception ex)
		{
			Log.Error("versus: the crackdown's inspector threw: " + ex);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "BeginDay")]
internal static class VersusMoodMorningPatch
{
	private static void Postfix()
	{
		if (Net.Versus)
		{
			VersusMood.Morning();
		}
	}
}
