using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// One service the fixer sells: a faction's job against a rival, behind a standing and a price.
public sealed class FixerService
{
	public string id = "";

	public string faction = "";

	/// Column in the faction's card (0 cheap, 1 mid, 2 expensive); row for a faction with more than three.
	public int column;

	public int row;

	public int standing;

	public int price;

	public string icon = "";

	public string title = "";

	public string effect = "";

	/// Aimed at the whole district, not one rival: no target, no grace, no once-per-rival rule; the buyer picks an option.
	public bool district;

	/// Trade with one rival, not a job against them (the parcel service): no weekly cap, no standing gained, one a day
	/// per rival; VersusParcels carries it out.
	public bool trade;
}

public sealed class MsgVsHire
{
	public string service = "";

	public int target;

	public int price;

	/// A district service's pick (a market category, for instance).
	public string option = "";
}

public sealed class MsgVsHired
{
	public string service = "";

	public int target;

	public int price;

	public bool ok;

	public string why = "";

	public int lobbyDay;

	public string option = "";
}

/// A job hired against this copy's shop, carried out at its next night.
public sealed class MsgVsJob
{
	public string id = "";

	public string service = "";

	public int lobbyDay;

	/// What a job that runs over several openings has done so far (tourists taken by an advert).
	public int taken;
}

/// Versus: the fixer's catalogue and its rules. The host decides every hire; the buyer's copy pays up front and is
/// refunded when the host refuses; the target's copy keeps the job for its next night.
public static class VersusFixer
{
	internal const string KHire = "vs.fx.hire";

	internal const string KHired = "vs.fx.hired";

	internal const string KJob = "vs.fx.job";

	internal const string BlackMarket = "FACTION_BLACK_MARKET";

	internal const string Security = "FACTION_SECURITY";

	internal const string LowerLevel = "FACTION_LOWER_LEVEL";

	internal const string UpperLevel = "FACTION_UPPER_LEVEL";

	internal const string Revolution = "FACTION_REVOLUTION";

	/// Not a faction of the game: the fixer's own couriers, with no standing to keep.
	internal const string Couriers = "FIXER_COURIERS";

	/// A shop is safe from the fixer in its first days.
	internal const int GraceDays = 3;

	/// A service is sold once per this many lobby days, whichever rival it targets.
	internal const int ServiceCooldownDays = 7;

	/// The buyer's standing with the faction goes up by this much per hire.
	internal const int StandingGain = 2;

	internal static readonly string[] Factions = new string[6] { BlackMarket, Security, LowerLevel, UpperLevel, Revolution, Couriers };

	internal static readonly List<FixerService> Services = new List<FixerService>
	{
		S("bm_vandal", BlackMarket, 0, 0, -100, 200, "RUINED_MACHINE1", "Vandal", "Your rival's shop is vandalised tonight."),
		S("bm_petty_thief", BlackMarket, 1, 0, 20, 200, "CRIMINEL_NETWORK", "Petty thief", "Send a thief to steal one item (<70 est. value) and leave it on your counter the next morning. Cartel protection or an alarm system can stop the thief."),
		S("bm_burglar", BlackMarket, 2, 0, 40, 750, "HYPERTECH_SMUGGLER", "Burglar", "Send a burglar to steal one item (<400 est. value) and leave it on your counter the next morning. The burglar is more likely to get past an alarm than the petty thief."),
		S("bm_crew", BlackMarket, 0, 1, 60, 2000, "UNDERGROUND_EXCHANGE_ACCESS", "Crew job", "Send a crew to steal two or three items from your rival tonight (<1000 total est. value) and leave them on your counter in the morning. An alarm is unlikely to stop the crew."),
		S("sec_tip", Security, 0, 0, 0, 250, "SEC_INFORMANT", "Anonymous tip", "A lazy inspector visits your rival tomorrow. They can be bribed."),
		S("sec_complaint", Security, 1, 0, 40, 750, "INSPECTION_INFORMANT", "Formal complaint", "An inspector who goes by the book visits your rival tomorrow and cannot be bribed."),
		S("sec_watchlist", Security, 2, 0, 60, 1000, "SEC_GRACE", "Watchlist", "For a few days, every stolen item or contraband trade a rival shop makes draws more attention from security. Their trades generate 50% additional crime and their investigations progress faster."),
		S("ll_discount", LowerLevel, 0, 0, 0, 100, "BUY_REFERAL", "Discount hunter", "Bribe one of your rival's customers to demand donations or a discount tomorrow."),
		S("ll_timewasters", LowerLevel, 1, 0, 40, 200, "MARKETPLACE_REQUESTS", "Time-wasters", "Send low-value hagglers to slow down your rival's queue tomorrow."),
		S("ll_poach", LowerLevel, 2, 0, 60, 400, "SELL_REFERAL", "Poach a regular", "Convince one of your rival's wealthier lower-level customers to come to your shop tomorrow instead."),
		S("ul_advert", UpperLevel, 0, 0, 20, 300, "ENDORSEMENT1", "Aggressive Advertising", "Attract the attention of the next few tourists bound for your rival's shop and bring them to yours instead."),
		S("ul_poach", UpperLevel, 1, 0, 40, 500, "ENDORSEMENT2", "Poach a patron", "Convince one of your rival's wealthier upper-level customers to come to your shop tomorrow instead."),
		// Upper Levels (2,0) is kept free for a later service. The informant keeps its ul_ id for saved jobs.
		S(VersusEffectsInformant.Service, BlackMarket, 1, 1, 60, 600, "DOSSIER_UPGRADE", "False informant", "The next information dealer that visits your rival's shop reverses the intel. The correct market event is revealed to them on the day it begins."),
		D(VersusEffectsTrading.Insider, UpperLevel, 0, 1, VersusEffectsTrading.InsiderStanding, VersusEffectsTrading.InsiderPrice, "JACKSON_SPECIAL_STOCK", "Insider trading", VersusEffectsTrading.InsiderEffect),
		D(VersusEffectsTrading.Outsider, LowerLevel, 0, 1, VersusEffectsTrading.OutsiderStanding, VersusEffectsTrading.OutsiderPrice, "GUTTERFLOW_TAP", "Outsider trading", VersusEffectsTrading.OutsiderEffect),
		S("rev_power", Revolution, 0, 0, 40, 800, "POWER_HIJACK", "Power cut", "Your rival's grid power fails tonight: their machines on the grid do not run. A shop on its own reactor is not affected."),
		S("rev_raid", Revolution, 1, 0, 60, 1500, "TRASHCAN_UPGRADE", "Raid", "Your rival's shop is trashed tonight: items thrown about, worn down, a mod now and then broken. An alarm or cartel protection stops the raid; insurance does not."),
		T(VersusParcels.Service, Couriers, 0, 0, "MARKETPLACE_REQUESTS", "Parcel service", "A courier comes to your counter and takes up to 6 of the goods on it to your rival's shop, each at the price you ask. Their courier offers them at their next opening; you are paid for what they buy, and the rest is back on your counter the day after. The courier's cut is 15% of the asking total, at least 50, paid at the counter. Your rival sees who sent it.")
	};

	// Host: what each buyer last hired, by lobby day.
	private static readonly Dictionary<int, Dictionary<int, int>> targetDay = new Dictionary<int, Dictionary<int, int>>();

	private static readonly Dictionary<int, Dictionary<string, int>> serviceDay = new Dictionary<int, Dictionary<string, int>>();

	private static readonly List<JObject> hires = new List<JObject>();

	// This copy: its own hires as the host answered them, and the jobs against it.
	private static readonly Dictionary<int, int> myTargetDay = new Dictionary<int, int>();

	private static readonly Dictionary<string, int> myServiceDay = new Dictionary<string, int>(StringComparer.Ordinal);

	private static readonly List<MsgVsJob> jobs = new List<MsgVsJob>();

	private static readonly Dictionary<string, int> waiting = new Dictionary<string, int>(StringComparer.Ordinal);

	internal static int HiresOk;

	internal static int HiresRefused;

	internal static int JobsReceived;

	internal static string LastAnswer = "";

	internal static IReadOnlyList<MsgVsJob> Jobs => jobs;

	private static FixerService S(string id, string faction, int column, int row, int standing, int price, string icon, string title, string effect)
	{
		return new FixerService
		{
			id = id,
			faction = faction,
			column = column,
			row = row,
			standing = standing,
			price = price,
			icon = icon,
			title = title,
			effect = effect
		};
	}

	private static FixerService D(string id, string faction, int column, int row, int standing, int price, string icon, string title, string effect)
	{
		FixerService fixerService = S(id, faction, column, row, standing, price, icon, title, effect);
		fixerService.district = true;
		return fixerService;
	}

	private static FixerService T(string id, string faction, int column, int row, string icon, string title, string effect)
	{
		FixerService fixerService = S(id, faction, column, row, -100, 0, icon, title, effect);
		fixerService.trade = true;
		return fixerService;
	}

	/// What a district hire shows as its target in the host's record and the dealers' talk.
	internal const string DistrictTarget = "the whole district";

	internal static FixerService Find(string id)
	{
		return Services.FirstOrDefault((FixerService s) => s.id == id);
	}

	internal static bool Owns(string kind)
	{
		return kind != null && kind.StartsWith("vs.fx.", StringComparison.Ordinal);
	}

	internal static string FactionName(string faction)
	{
		switch (faction)
		{
		case BlackMarket:
			return Lang.Tr("Black Market");
		case Security:
			return Lang.Tr("Security");
		case LowerLevel:
			return Lang.Tr("Lower Levels");
		case UpperLevel:
			return Lang.Tr("Upper Levels");
		case Revolution:
			return Lang.Tr("Revolution");
		case Couriers:
			return Lang.Tr("Couriers");
		default:
			return faction ?? "";
		}
	}

	/// This copy's standing with a faction, as the game keeps it.
	internal static int Standing(string faction)
	{
		PlayerStore store = Game.Store;
		StoreReputation storeReputation = store?.storeReputations?.FirstOrDefault((StoreReputation r) => r != null && r.factionId == faction);
		return storeReputation?.GetReputation() ?? 0;
	}

	private static int LobbyDay => Versus.Rules?.lobbyDay ?? 1;

	/// Why this copy cannot hire the service against the target now, or null. The host checks again.
	internal static string LocalRefusal(FixerService s, VsRow target)
	{
		if (s == null)
		{
			return Lang.Tr("No such service.");
		}
		if (Versus.Ended)
		{
			return Lang.Tr("The run is over.");
		}
		string text = s.district ? null : TargetRefusal(target);
		if (text != null)
		{
			return text;
		}
		if (s.trade)
		{
			return VersusParcels.LocalHireRefusal(target) ?? (waiting.ContainsKey(s.id) ? Lang.Tr("Waiting for the Back Channel's answer.") : null);
		}
		int num = Standing(s.faction);
		if (num < s.standing)
		{
			return Lang.Trf("Needs {0} standing with the {1} (you have {2}).", s.standing.ToString(CultureInfo.InvariantCulture), FactionName(s.faction), num.ToString(CultureInfo.InvariantCulture));
		}
		if (!s.district && myTargetDay.TryGetValue(target.player, out var value) && value == LobbyDay)
		{
			return Lang.Trf("You already hired someone against {0} today.", target.name);
		}
		if (myServiceDay.TryGetValue(s.id, out var value2) && LobbyDay - value2 < ServiceCooldownDays)
		{
			return Lang.Trf("Available again in {0} day(s).", (ServiceCooldownDays - (LobbyDay - value2)).ToString(CultureInfo.InvariantCulture));
		}
		if (waiting.ContainsKey(s.id))
		{
			return Lang.Tr("Waiting for the Back Channel's answer.");
		}
		PlayerStore store = Game.Store;
		if (store == null || store.playerCash < s.price)
		{
			return Lang.Trf("Costs {0}; you have {1}.", s.price.ToString(CultureInfo.InvariantCulture), (store?.playerCash ?? 0).ToString(CultureInfo.InvariantCulture));
		}
		return null;
	}

	/// Why a rival cannot be targeted at all now, or null.
	internal static string TargetRefusal(VsRow target)
	{
		if (target == null)
		{
			return Lang.Tr("Pick a rival.");
		}
		if (target.player == Net.LocalPlayer)
		{
			return Lang.Tr("That is your own shop.");
		}
		if (target.state == "offline")
		{
			return Lang.Trf("{0} is not connected.", target.name);
		}
		if (target.state == "starting" || target.state == "loading")
		{
			return Lang.Trf("{0} has no shop yet.", target.name);
		}
		if (target.state == "over")
		{
			return Lang.Trf("{0}'s run is over.", target.name);
		}
		if (target.day <= GraceDays)
		{
			return Lang.Trf("{0}'s shop is in its first {1} days.", target.name, GraceDays.ToString(CultureInfo.InvariantCulture));
		}
		return null;
	}

	/// The buyer pays now; the host's refusal pays it back. A district service takes no target (-1) and an option.
	internal static string Hire(string serviceId, int target, string option = null)
	{
		FixerService fixerService = Find(serviceId);
		string text = LocalRefusal(fixerService, Versus.Row(target));
		if (text == null && fixerService.district)
		{
			target = -1;
			text = VersusEffectsTrading.OptionRefusal(fixerService.id, option);
		}
		if (text != null)
		{
			LastAnswer = text;
			return text;
		}
		PlayerStore store = Game.Store;
		store.playerCash -= fixerService.price;
		waiting[fixerService.id] = target;
		// The host judges the hire by this copy's status: it goes first, with today's standing in it.
		Versus.SendStatus(force: true);
		Log.Info("versus: hiring " + fixerService.id + (fixerService.district ? (" on " + option) : (" against " + Net.PlayerName(target))) + " for " + fixerService.price + "; cash now " + store.playerCash);
		Versus.ToHost(KHire, new MsgVsHire
		{
			service = fixerService.id,
			target = target,
			price = fixerService.price,
			option = fixerService.district ? (option ?? "") : ""
		});
		return null;
	}

	internal static void OnServerFrame(int player, string kind, JToken d)
	{
		if (kind == KHire)
		{
			ServerHire(player, Wire.To<MsgVsHire>(d));
		}
		else if (kind == VersusEffects.KLoot)
		{
			VersusEffects.ServerLoot(player, Wire.To<MsgVsLoot>(d));
		}
	}

	internal static void OnClientFrame(string kind, JToken d)
	{
		switch (kind)
		{
		case KHired:
			OnHired(Wire.To<MsgVsHired>(d));
			break;
		case KJob:
			OnJob(Wire.To<MsgVsJob>(d));
			break;
		case VersusEffects.KLoot:
			VersusEffects.OnLoot(Wire.To<MsgVsLoot>(d));
			break;
		}
	}

	private static void ServerHire(int buyer, MsgVsHire m)
	{
		if (m == null)
		{
			return;
		}
		FixerService fixerService = Find(m.service);
		VsRow vsRow = Versus.Row(buyer);
		VsRow vsRow2 = Versus.Row(m.target);
		string text = ServerRefusal(fixerService, vsRow, vsRow2, buyer, m);
		int lobbyDay = LobbyDay;
		if (text != null)
		{
			HiresRefused++;
			Log.Info("versus: " + Net.PlayerName(buyer) + " may not hire " + m.service + " against " + Net.PlayerName(m.target) + ": " + text);
			Versus.ToPlayer(buyer, KHired, new MsgVsHired
			{
				service = m.service,
				target = m.target,
				price = m.price,
				ok = false,
				why = text,
				lobbyDay = lobbyDay,
				option = m.option ?? ""
			});
			return;
		}
		if (fixerService.district)
		{
			ServerHireDistrict(buyer, fixerService, vsRow, m.option, lobbyDay);
			return;
		}
		if (fixerService.trade)
		{
			HiresOk++;
			Versus.ToPlayer(buyer, KHired, new MsgVsHired
			{
				service = fixerService.id,
				target = m.target,
				price = fixerService.price,
				ok = true,
				lobbyDay = lobbyDay
			});
			VersusParcels.ServerHired(buyer, vsRow, vsRow2, lobbyDay);
			return;
		}
		Map(targetDay, buyer)[m.target] = lobbyDay;
		Map(serviceDay, buyer)[fixerService.id] = lobbyDay;
		string text2 = Versus.Rules.run + "-" + hires.Count.ToString(CultureInfo.InvariantCulture);
		hires.Add(new JObject
		{
			["id"] = text2,
			["lobbyDay"] = lobbyDay,
			["service"] = fixerService.id,
			["buyer"] = vsRow.name,
			["buyerId"] = buyer,
			["buyerSteam"] = vsRow.steam.ToString(CultureInfo.InvariantCulture),
			["target"] = vsRow2.name,
			["targetId"] = vsRow2.player,
			["price"] = fixerService.price
		});
		HiresOk++;
		Log.Info("versus: " + vsRow.name + " hired " + fixerService.id + " against " + vsRow2.name + " for " + fixerService.price + " on lobby day " + lobbyDay);
		Versus.ToPlayer(buyer, KHired, new MsgVsHired
		{
			service = fixerService.id,
			target = m.target,
			price = fixerService.price,
			ok = true,
			lobbyDay = lobbyDay
		});
		Versus.ToPlayer(m.target, KJob, new MsgVsJob
		{
			id = text2,
			service = fixerService.id,
			lobbyDay = lobbyDay
		});
		Versus.RunChanged();
	}

	/// A district hire: in the record with the whole district as its target and the option, no job for any shop;
	/// its effect starts on the host now.
	private static void ServerHireDistrict(int buyer, FixerService s, VsRow buyerRow, string option, int lobbyDay)
	{
		Map(serviceDay, buyer)[s.id] = lobbyDay;
		string text = Versus.Rules.run + "-" + hires.Count.ToString(CultureInfo.InvariantCulture);
		hires.Add(new JObject
		{
			["id"] = text,
			["lobbyDay"] = lobbyDay,
			["service"] = s.id,
			["buyer"] = buyerRow.name,
			["buyerId"] = buyer,
			["buyerSteam"] = buyerRow.steam.ToString(CultureInfo.InvariantCulture),
			["target"] = DistrictTarget,
			["targetId"] = -1,
			["price"] = s.price,
			["option"] = option ?? ""
		});
		HiresOk++;
		Log.Info("versus: " + buyerRow.name + " hired " + s.id + " on " + option + " for " + s.price + " on lobby day " + lobbyDay);
		VersusEffectsTrading.ServerHired(buyerRow, s.id, option, lobbyDay);
		Versus.ToPlayer(buyer, KHired, new MsgVsHired
		{
			service = s.id,
			target = -1,
			price = s.price,
			ok = true,
			lobbyDay = lobbyDay,
			option = option ?? ""
		});
		Versus.RunChanged();
	}

	private static string ServerRefusal(FixerService s, VsRow buyer, VsRow target, int buyerId, MsgVsHire m)
	{
		if (s == null)
		{
			return "no such service";
		}
		if (Versus.Ended)
		{
			return "the run is over";
		}
		if (buyer == null || buyer.state == "starting" || buyer.state == "loading" || buyer.state == "over")
		{
			return "the buyer has no shop up";
		}
		if (m.price != s.price)
		{
			return "the price is " + s.price;
		}
		if (s.district)
		{
			return DistrictRefusal(s, buyer, buyerId, m);
		}
		if (target == null || !Server.ByPlayer.ContainsKey(target.player))
		{
			return "that rival is not connected";
		}
		if (target.player == buyerId)
		{
			return "that is the buyer's own shop";
		}
		if (target.state == "starting" || target.state == "loading" || target.state == "over" || target.state == "offline")
		{
			return "that rival has no shop up";
		}
		if (target.day <= GraceDays)
		{
			return "that rival's shop is in its first " + GraceDays + " days";
		}
		if (s.trade)
		{
			return VersusParcels.ServerHireRefusal(buyer, target);
		}
		int value;
		int num = (buyer.rep != null && buyer.rep.TryGetValue(s.faction, out value)) ? value : 0;
		if (num < s.standing)
		{
			return "needs " + s.standing + " standing with " + s.faction + " (has " + num + ")";
		}
		int lobbyDay = LobbyDay;
		if (Map(targetDay, buyerId).TryGetValue(target.player, out var value2) && value2 == lobbyDay)
		{
			return "already hired against that rival today";
		}
		if (Map(serviceDay, buyerId).TryGetValue(s.id, out var value3) && lobbyDay - value3 < ServiceCooldownDays)
		{
			return "that service is on its weekly cooldown";
		}
		return null;
	}

	private static string DistrictRefusal(FixerService s, VsRow buyer, int buyerId, MsgVsHire m)
	{
		if (VersusEffectsTrading.Category(m.option) == null)
		{
			return "no such market";
		}
		int value;
		int num = (buyer.rep != null && buyer.rep.TryGetValue(s.faction, out value)) ? value : 0;
		if (num < s.standing)
		{
			return "needs " + s.standing + " standing with " + s.faction + " (has " + num + ")";
		}
		if (Map(serviceDay, buyerId).TryGetValue(s.id, out var value2) && LobbyDay - value2 < ServiceCooldownDays)
		{
			return "that service is on its weekly cooldown";
		}
		return null;
	}

	private static Dictionary<TK, int> Map<TK>(Dictionary<int, Dictionary<TK, int>> all, int player)
	{
		if (!all.TryGetValue(player, out var value))
		{
			value = new Dictionary<TK, int>();
			all[player] = value;
		}
		return value;
	}

	private static void OnHired(MsgVsHired m)
	{
		if (m == null)
		{
			return;
		}
		waiting.Remove(m.service ?? "");
		FixerService fixerService = Find(m.service);
		PlayerStore store = Game.Store;
		if (!m.ok)
		{
			HiresRefused++;
			if (store != null)
			{
				store.playerCash += Math.Max(0, m.price);
			}
			LastAnswer = m.why;
			Log.Info("versus: the fixer turned down " + m.service + " (" + m.why + "); " + m.price + " paid back");
			ProbablyTogether.UI.Notices.Show(Lang.Trf("The Back Channel turned it down: {0}. Your money is back.", m.why), "versus");
			ProbablyTogether.UI.VersusFixerWindow.Refresh();
			return;
		}
		HiresOk++;
		LastAnswer = "ok";
		if (fixerService != null && fixerService.trade)
		{
			VersusParcels.Hired(m);
			ProbablyTogether.UI.VersusFixerWindow.Refresh();
			return;
		}
		myServiceDay[m.service] = m.lobbyDay;
		RaiseStanding(fixerService?.faction);
		LastAnswer = "ok";
		if (fixerService != null && fixerService.district)
		{
			VersusEffectsTrading.BuyerHired(m);
			ProbablyTogether.UI.VersusFixerWindow.Refresh();
			return;
		}
		myTargetDay[m.target] = m.lobbyDay;
		Log.Info("versus: the fixer took " + m.service + " against " + Net.PlayerName(m.target));
		ProbablyTogether.UI.Notices.Show(Lang.Trf("The Back Channel took the job against {0}.", Net.PlayerName(m.target)), "versus");
		ProbablyTogether.UI.VersusFixerWindow.Refresh();
	}

	private static void RaiseStanding(string faction)
	{
		PlayerStore store = Game.Store;
		StoreReputation storeReputation = store?.storeReputations?.FirstOrDefault((StoreReputation r) => r != null && r.factionId == faction);
		if (storeReputation != null)
		{
			storeReputation.ModReputationRaw(Math.Max(0, Math.Min(StandingGain, 100 - storeReputation.GetReputation())));
		}
	}

	private static void OnJob(MsgVsJob m)
	{
		if (m == null || string.IsNullOrEmpty(m.service) || jobs.Any((MsgVsJob j) => j.id == m.id))
		{
			return;
		}
		jobs.Add(m);
		JobsReceived++;
		SaveJobs();
		Log.Info("versus: a job against our shop: " + m.service + " (" + m.id + ")");
	}

	private static string JobsFile => (Versus.RunFolder != null) ? (Versus.RunFolder + "/jobs.json") : null;

	private static void SaveJobs()
	{
		try
		{
			if (JobsFile != null)
			{
				File.WriteAllText(JobsFile, JArray.FromObject(jobs, Wire.Serializer).ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the jobs against us could not be kept: " + ex.Message);
		}
	}

	internal static void LoadJobs()
	{
		jobs.Clear();
		try
		{
			if (JobsFile != null && File.Exists(JobsFile))
			{
				jobs.AddRange(JArray.Parse(File.ReadAllText(JobsFile)).ToObject<List<MsgVsJob>>(Wire.Serializer) ?? new List<MsgVsJob>());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the jobs against us could not be read: " + ex.Message);
		}
	}

	/// The jobs against this shop so far, for tonight; they leave the list.
	internal static List<MsgVsJob> TakeJobs()
	{
		List<MsgVsJob> result = new List<MsgVsJob>(jobs);
		jobs.Clear();
		SaveJobs();
		return result;
	}

	/// A job back on the list, for a later night.
	internal static void KeepJob(MsgVsJob job)
	{
		if (job != null && !jobs.Any((MsgVsJob j) => j.id == job.id))
		{
			jobs.Add(job);
			SaveJobs();
		}
	}

	/// A job kept with what it has done so far, written now: its progress must not wait for the game's save.
	internal static void KeepProgress(MsgVsJob job)
	{
		if (job == null)
		{
			return;
		}
		jobs.RemoveAll((MsgVsJob j) => j.id == job.id);
		jobs.Add(job);
		SaveJobs();
	}

	internal static JObject HireRecord(string id)
	{
		return hires.FirstOrDefault((JObject h) => (string)h["id"] == id);
	}

	/// Host: a player came back under a new id; their hires, the jobs against them and the cooldowns go with them.
	internal static void PlayerMoved(int was, int now)
	{
		foreach (JObject hire in hires)
		{
			if (((int?)hire["buyerId"]) == was)
			{
				hire["buyerId"] = now;
			}
			if (((int?)hire["targetId"]) == was)
			{
				hire["targetId"] = now;
			}
		}
		if (targetDay.TryGetValue(was, out var value))
		{
			targetDay.Remove(was);
			targetDay[now] = value;
		}
		if (serviceDay.TryGetValue(was, out var value2))
		{
			serviceDay.Remove(was);
			serviceDay[now] = value2;
		}
		foreach (Dictionary<int, int> item in targetDay.Values)
		{
			if (item.TryGetValue(was, out var value3))
			{
				item.Remove(was);
				item[now] = value3;
			}
		}
	}

	internal static JArray HiresRecord()
	{
		return new JArray(hires);
	}

	internal static void Reset()
	{
		targetDay.Clear();
		serviceDay.Clear();
		hires.Clear();
		myTargetDay.Clear();
		myServiceDay.Clear();
		jobs.Clear();
		waiting.Clear();
		LastAnswer = "";
	}
}
