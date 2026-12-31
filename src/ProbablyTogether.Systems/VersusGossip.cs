using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// Something a shop did that its rivals' customers may talk about. A copy reports its own; the host numbers it and
/// passes it on to every other copy.
public sealed class MsgVsGossip
{
	public int seq;

	public int player;

	public string name = "";

	/// trip, wild, owned, sale.
	public string kind = "";

	/// trip: the location's id.
	public string place = "";

	/// What was brought back, bought or sold (display name; may be empty).
	public string item = "";

	public bool machine;

	public int value;

	public int lobbyDay;
}

/// Host to a job's target: who hired it, once its outcome is known.
public sealed class MsgVsGossipHit
{
	public string job = "";

	public string buyer = "";

	public string service = "";

	public string outcome = "";

	public string item = "";

	/// What the buyer paid the fixer.
	public int price;

	public int lobbyDay;
}

public sealed class MsgVsGossipAsk
{
	public int n;
}

/// Versus: now and then a customer opens with a line about a rival's doings, then carries on with their business. A
/// shop hit by a hired job hears who ordered it from its own customers, from the second day on and only from those of a
/// faction that likes the shop well enough.
public static class VersusGossip
{
	internal const string KEvent = "vs.gossip.event";

	internal const string KAsk = "vs.gossip.ask";

	internal const string KHit = "vs.gossip.hit";

	/// Chance in a hundred that a customer gossips about a rival.
	public static int Chance = 25;

	/// Lines a day, at the most (a forced one does not count against it).
	public static int MaxPerDay = 3;

	/// A sale worth talking about.
	public static int BigSale = 500;

	/// A hint about who hired a job: this chance at neutral standing with the customer's faction, a little more with more.
	public static int HitChance = 60;

	/// A hint about who hired a job needs this standing with the customer's faction.
	public static int HitMinStanding = 20;

	/// Lobby days after the outcome before customers hint at the buyer: never the morning right after.
	public static int HitWaitDays = 1;

	private const int KeepPerPlayer = 6;

	private const int KeepDays = 3;

	private const int HitTellings = 2;

	private sealed class Hit
	{
		public MsgVsGossipHit Msg;

		public int Told;
	}

	private sealed class Tag
	{
		public StoreClient Client;

		public Dialogue Head;

		public Dialogue Original;
	}

	// Host: recent events by player, what each copy was sent, and which jobs' buyers were passed on.
	private static readonly Dictionary<int, List<MsgVsGossip>> recent = new Dictionary<int, List<MsgVsGossip>>();

	private static readonly Dictionary<int, HashSet<int>> sentTo = new Dictionary<int, HashSet<int>>();

	private static readonly HashSet<string> hitsSent = new HashSet<string>(StringComparer.Ordinal);

	private static int seq;

	// This copy: what it heard about its rivals, who hit it, and today's count.
	private static readonly List<MsgVsGossip> heard = new List<MsgVsGossip>();

	private static readonly HashSet<int> spoken = new HashSet<int>();

	private static readonly List<Hit> hits = new List<Hit>();

	/// The highest growth milestone said about each rival.
	private static readonly Dictionary<int, int> grownSaid = new Dictionary<int, int>();

	/// A rival's worth (the board's score) at each milestone the customers talk about.
	internal static int[] Milestones = new int[4] { 2500, 7500, 20000, 50000 };

	private static int linesDay = -1;

	private static int linesToday;

	private static int salesDay = -1;

	private static int salesToday;

	private static bool forced;

	private static Tag pending;

	private static string runId;

	// Trip: what the shop had when it went out.
	private static Dictionary<string, int> outCounts;

	private static readonly Random rng = new Random();

	public static int EventsSent;

	public static int EventsHeard;

	public static int LinesSpoken;

	public static int GrowthLines;

	public static string LastLine = "";

	public static int HitsKnown;

	public static int HitLinesSpoken;

	public static string LastHitLine = "";

	public static string LastHeard = "";

	/// The next customer at the counter gossips whatever the chance and the day's count: a hint about a hit first.
	public static void ForceNext()
	{
		forced = true;
		Log.Info("versus: the next customer will gossip");
	}

	/// Whether this copy heard of this kind of event about that player.
	public static bool Heard(int player, string kind)
	{
		return heard.Any((MsgVsGossip g) => g.player == player && g.kind == kind);
	}

	private static int LobbyDay => Versus.Rules?.lobbyDay ?? 1;

	private static bool Hintable(Hit h)
	{
		int num = LobbyDay - h.Msg.lobbyDay;
		return h.Told < HitTellings && num >= HitWaitDays && num <= KeepDays;
	}

	/// A hint about a hit could be spoken today (to a customer of a faction that likes this shop enough).
	internal static bool HintDue => hits.Any(Hintable);

	/// Starts afresh for a new run.
	private static void EnsureRun()
	{
		string text = Versus.RunKey;
		if (text == runId)
		{
			return;
		}
		runId = text;
		recent.Clear();
		sentTo.Clear();
		hitsSent.Clear();
		seq = 0;
		heard.Clear();
		spoken.Clear();
		hits.Clear();
		grownSaid.Clear();
		linesDay = -1;
		linesToday = 0;
		salesDay = -1;
		salesToday = 0;
		forced = false;
		pending = null;
		outCounts = null;
	}

	[SystemInit]
	internal static void Init()
	{
		Versus.RegisterKind(KEvent, ServerEvent, ClientEvent);
		Versus.RegisterKind(KAsk, ServerAsk, null);
		Versus.RegisterKind(KHit, null, ClientHit);
	}

	// ---- This copy: its own doings, to the host

	internal static void Report(string kind, string place = "", string item = "", bool machine = false, int value = 0)
	{
		if (!Net.Versus || Versus.Rules == null || Versus.Ended)
		{
			return;
		}
		EnsureRun();
		EventsSent++;
		Log.Info("versus: gossip about our shop: " + kind + (string.IsNullOrEmpty(place) ? "" : (" at " + place)) + (string.IsNullOrEmpty(item) ? "" : (", " + item)) + ((value > 0) ? (" for " + value) : ""));
		Versus.ToHost(KEvent, new MsgVsGossip
		{
			kind = kind,
			place = place ?? "",
			item = item ?? "",
			machine = machine,
			value = value,
			lobbyDay = LobbyDay
		});
	}

	/// Asks the host for what it holds for this copy (events it missed, the buyers of jobs against it).
	internal static void Ask()
	{
		if (!Net.Versus || Versus.Rules == null)
		{
			return;
		}
		EnsureRun();
		Versus.ToHost(KAsk, new MsgVsGossipAsk());
	}

	internal static void Sold(GameItem item, int cost, StoreClient client)
	{
		if (item == null || cost < BigSale || (client != null && client.identifier == "businessPermitOfficial"))
		{
			return;
		}
		int dayCounter = StoreStation.Instance?.dayCounter ?? 0;
		if (salesDay != dayCounter)
		{
			salesDay = dayCounter;
			salesToday = 0;
		}
		if (salesToday >= 2)
		{
			return;
		}
		salesToday++;
		Report("sale", "", item.GetDisplayName(), item.IsGameItemType("MACHINE"), cost);
	}

	internal static void Upgrade(string id)
	{
		string text = id ?? "";
		try
		{
			PlayerStore store = Game.Store;
			if (store?.networkUpgrade != null && store.networkUpgrade.TryGetValue(id ?? "", out var value))
			{
				text = value.GetLocalizedTitle();
			}
		}
		catch
		{
		}
		Report("wild", "", text);
	}

	private static Dictionary<string, int> Counts(out Dictionary<string, GameItem> sample)
	{
		Dictionary<string, int> dictionary = new Dictionary<string, int>(StringComparer.Ordinal);
		sample = new Dictionary<string, GameItem>(StringComparer.Ordinal);
		foreach (GameItem item in EmporiumEntry.Instance.GetAllOwnedItems())
		{
			if (item == null || string.IsNullOrEmpty(item.identifier))
			{
				continue;
			}
			dictionary.TryGetValue(item.identifier, out var value);
			dictionary[item.identifier] = value + 1;
			sample[item.identifier] = item;
		}
		return dictionary;
	}

	internal static void TripOut()
	{
		try
		{
			outCounts = Counts(out var _);
		}
		catch (Exception ex)
		{
			outCounts = null;
			Log.Warn("versus: counting our goods before a trip threw: " + ex.Message);
		}
	}

	/// Back from a night trip: the most notable thing brought back (a machine first), by what the shop has now.
	internal static void TripBack(string place)
	{
		Dictionary<string, int> dictionary = outCounts;
		outCounts = null;
		if (dictionary == null || string.IsNullOrEmpty(place))
		{
			return;
		}
		string item = "";
		bool machine = false;
		try
		{
			Dictionary<string, GameItem> sample;
			Dictionary<string, int> dictionary2 = Counts(out sample);
			GameItem gameItem = null;
			long num = -1L;
			bool flag = false;
			foreach (KeyValuePair<string, int> item2 in dictionary2)
			{
				dictionary.TryGetValue(item2.Key, out var value);
				if (item2.Value <= value)
				{
					continue;
				}
				GameItem gameItem2 = sample[item2.Key];
				bool flag2 = gameItem2.IsGameItemType("MACHINE");
				long num2 = gameItem2.GetCurrentValue(useRetailMarkup: false, withChild: true, includeEvents: true, forceMarkup: false, 0L);
				if ((flag2 && !flag) || (flag2 == flag && num2 > num))
				{
					gameItem = gameItem2;
					num = num2;
					flag = flag2;
				}
			}
			if (gameItem != null && (flag || num >= 150))
			{
				item = gameItem.GetDisplayName();
				machine = flag;
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: counting what we brought back threw: " + ex.Message);
		}
		if (string.IsNullOrEmpty(item))
		{
			return;
		}
		Report("trip", place, item, machine);
	}

	// ---- Host

	private static void ServerEvent(int player, JToken d)
	{
		EnsureRun();
		MsgVsGossip msgVsGossip = Wire.To<MsgVsGossip>(d);
		if (msgVsGossip == null || string.IsNullOrEmpty(msgVsGossip.kind))
		{
			return;
		}
		msgVsGossip.seq = ++seq;
		msgVsGossip.player = player;
		msgVsGossip.name = Versus.Row(player)?.name ?? Net.PlayerName(player);
		if (!recent.TryGetValue(player, out var value))
		{
			value = new List<MsgVsGossip>();
			recent[player] = value;
		}
		value.Add(msgVsGossip);
		if (value.Count > KeepPerPlayer)
		{
			value.RemoveAt(0);
		}
		Log.Info("versus: gossip #" + msgVsGossip.seq + " about " + msgVsGossip.name + ": " + msgVsGossip.kind + " " + msgVsGossip.place + " " + msgVsGossip.item);
		foreach (VsRow item in Versus.Board.ToList())
		{
			if (item.player != player)
			{
				ServeEvents(item.player);
			}
		}
		ServeHits(player);
	}

	/// A player came back under a new id: the gossip about them goes with them, so they are not told their own doings.
	internal static void PlayerMoved(int was, int now)
	{
		EnsureRun();
		// Their copy may have been restarted: it is sent its rivals' gossip again and skips what it still has.
		sentTo.Remove(was);
		if (!recent.TryGetValue(was, out var value))
		{
			return;
		}
		recent.Remove(was);
		foreach (MsgVsGossip item in value)
		{
			item.player = now;
		}
		recent[now] = value;
	}

	/// Host: how many events it holds about this player.
	internal static int HeldAbout(int player)
	{
		return recent.TryGetValue(player, out var value) ? value.Count : 0;
	}

	private static void ServerAsk(int player, JToken d)
	{
		EnsureRun();
		ServeEvents(player);
		ServeHits(player);
	}

	private static void ServeEvents(int player)
	{
		if (player != Net.LocalPlayer && !Server.ByPlayer.ContainsKey(player))
		{
			return;
		}
		if (!sentTo.TryGetValue(player, out var value))
		{
			value = new HashSet<int>();
			sentTo[player] = value;
		}
		foreach (KeyValuePair<int, List<MsgVsGossip>> item in recent)
		{
			if (item.Key == player)
			{
				continue;
			}
			foreach (MsgVsGossip item2 in item.Value)
			{
				if (value.Add(item2.seq))
				{
					Versus.ToPlayer(player, KEvent, item2);
				}
			}
		}
	}

	/// The buyers of the jobs against this player whose outcome is in, each once.
	private static void ServeHits(int player)
	{
		string text = Versus.Rules?.run;
		if (text == null)
		{
			return;
		}
		for (int i = 0; ; i++)
		{
			string text2 = text + "-" + i.ToString(CultureInfo.InvariantCulture);
			JObject jObject = VersusFixer.HireRecord(text2);
			if (jObject == null)
			{
				break;
			}
			string text3 = (string)jObject["outcome"];
			if (((int?)jObject["targetId"]) != player || string.IsNullOrEmpty(text3) || hitsSent.Contains(text2))
			{
				continue;
			}
			hitsSent.Add(text2);
			string item = "";
			if (jObject["taken"] is JArray jArray && jArray.Count > 0)
			{
				item = (string)jArray[0] ?? "";
				int num = item.LastIndexOf(" (", StringComparison.Ordinal);
				if (num > 0)
				{
					item = item.Substring(0, num);
				}
			}
			Log.Info("versus: the customers of " + ((string)jObject["target"]) + " may hint that " + ((string)jObject["buyer"]) + " hired " + ((string)jObject["service"]) + " (" + text3 + ")");
			Versus.ToPlayer(player, KHit, new MsgVsGossipHit
			{
				job = text2,
				buyer = ((string)jObject["buyer"]) ?? "",
				service = ((string)jObject["service"]) ?? "",
				outcome = text3,
				item = item,
				price = ((int?)jObject["price"]) ?? 0,
				lobbyDay = LobbyDay
			});
		}
	}

	// ---- This copy: what reaches it

	private static void ClientEvent(JToken d)
	{
		EnsureRun();
		MsgVsGossip m = Wire.To<MsgVsGossip>(d);
		if (m == null || m.player == Net.LocalPlayer || heard.Any((MsgVsGossip g) => g.seq == m.seq))
		{
			return;
		}
		heard.Add(m);
		if (heard.Count > 16)
		{
			heard.RemoveAt(0);
		}
		EventsHeard++;
		LastHeard = m.name + " " + m.kind + " " + m.place + " " + m.item;
		Log.Info("versus: heard gossip #" + m.seq + " about " + m.name + ": " + m.kind + " " + m.place + " " + m.item);
	}

	private static void ClientHit(JToken d)
	{
		EnsureRun();
		MsgVsGossipHit m = Wire.To<MsgVsGossipHit>(d);
		if (m == null || hits.Any((Hit h) => h.Msg.job == m.job))
		{
			return;
		}
		hits.Add(new Hit
		{
			Msg = m
		});
		HitsKnown++;
		Log.Info("versus: our customers may hint who hired " + m.service + " against us (" + m.outcome + ")");
		VersusIntel.OnHit(m);
	}

	// ---- The counter

	private static bool Eligible(StoreClient c)
	{
		if (c == null || c.mainDialogue == null || c.isSecurity || !c.dismissable || !OrdinaryCustomers.Is(c))
		{
			return false;
		}
		StoreClient.ClientIntent clientIntent = c.clientIntent;
		return clientIntent == StoreClient.ClientIntent.BUY || clientIntent == StoreClient.ClientIntent.SELL || clientIntent == StoreClient.ClientIntent.SELLNBUY || clientIntent == StoreClient.ClientIntent.BARTER;
	}

	/// Right before the customer at the counter begins: maybe a line of gossip first.
	internal static void BeforeMain(StoreClient c)
	{
		EnsureRun();
		Undo();
		PlayerStore store = Game.Store;
		if (store?.currentClientInstance == null || store.currentClientInstance.GetClientBlueprint() != c || !Eligible(c))
		{
			return;
		}
		int dayCounter = StoreStation.Instance?.dayCounter ?? 0;
		if (linesDay != dayCounter)
		{
			linesDay = dayCounter;
			linesToday = 0;
		}
		bool flag = forced;
		if (!flag && linesToday >= MaxPerDay)
		{
			return;
		}
		string text = null;
		bool flag2 = false;
		Hit hit = hits.Where(Hintable).LastOrDefault();
		int num0 = VersusFixer.Standing(c.clientFaction);
		if (hit != null && num0 >= HitMinStanding)
		{
			int num = Math.Max(30, Math.Min(90, HitChance + num0 / 5));
			if (flag || rng.Next(100) < num)
			{
				text = HitLine(hit.Msg);
				hit.Told++;
				flag2 = true;
				VersusIntel.Revealed(hit.Msg.job);
			}
		}
		if (text == null && (flag || rng.Next(100) < Chance))
		{
			text = EventLine();
		}
		if (text == null)
		{
			return;
		}
		forced = false;
		linesToday++;
		LinesSpoken++;
		LastLine = VersusTalk.Flat(text);
		if (flag2)
		{
			HitLinesSpoken++;
			LastHitLine = LastLine;
		}
		Prepend(c, text);
		Log.Info("versus: " + c.identifier + " opens with gossip" + (flag ? " (forced)" : "") + ": \"" + LastLine + "\"");
	}

	private static void Prepend(StoreClient c, string line)
	{
		Dialogue mainDialogue = c.mainDialogue;
		Dialogue head = new Dialogue();
		head.portrait = mainDialogue.portrait;
		head.priority = mainDialogue.priority;
		head.SetNextDialogue(mainDialogue);
		head.isMainDialog = mainDialogue.isMainDialog;
		// One bubble a sentence; the last one leads into the customer's own first line.
		VersusTalk.Say(head, mainDialogue.title ?? c.displayName, line);
		head.startAction = delegate
		{
			if (c.mainDialogue == head)
			{
				c.mainDialogue = mainDialogue;
			}
		};
		c.mainDialogue = head;
		pending = new Tag
		{
			Client = c,
			Head = head,
			Original = mainDialogue
		};
	}

	/// Puts back the last customer's own first line if the gossip never began.
	private static void Undo()
	{
		Tag tag = pending;
		pending = null;
		if (tag?.Client != null && tag.Client.mainDialogue == tag.Head)
		{
			tag.Client.mainDialogue = tag.Original;
		}
	}

	internal static void NewDay()
	{
		Undo();
		Ask();
	}

	private static string Who(string name)
	{
		return (name ?? "").Replace("<", "").Replace(">", "").Trim();
	}

	private static string A(string item)
	{
		if (string.IsNullOrEmpty(item))
		{
			return item ?? "";
		}
		return (("AEIOUaeiou".IndexOf(item[0]) >= 0) ? "an " : "a ") + item;
	}

	private static string Place(string id)
	{
		switch (id)
		{
		case AfterhourLocation.DR_JACKSON:
			return Lang.Tr("Dr. Jackson's");
		case AfterhourLocation.DUMPING_GROUND:
			return Lang.Tr("the dump");
		case AfterhourLocation.COMMISSARY:
			return Lang.Tr("the Commissary");
		default:
			return Lang.Tr("somewhere past curfew");
		}
	}

	private static string Pick(params string[] lines)
	{
		return lines[rng.Next(lines.Length)];
	}

	/// The newest unspoken event about a rival, or how far a rival's shop has grown, once a milestone.
	private static string EventLine()
	{
		int lobbyDay = LobbyDay;
		MsgVsGossip msgVsGossip = heard.Where((MsgVsGossip g) => g.player != Net.LocalPlayer && !spoken.Contains(g.seq) && lobbyDay - g.lobbyDay <= KeepDays && !(g.kind == "trip" && string.IsNullOrEmpty(g.item))).LastOrDefault();
		if (msgVsGossip != null)
		{
			spoken.Add(msgVsGossip.seq);
			return EventText(msgVsGossip, lobbyDay);
		}
		foreach (VsRow item in Versus.Board.Where((VsRow r) => r.player != Net.LocalPlayer && !string.IsNullOrEmpty(r.name)).OrderBy((VsRow r) => rng.Next()))
		{
			int num = Milestones.Count((int m) => item.Worth >= m);
			if (num == 0 || (grownSaid.TryGetValue(item.player, out var value) && value >= num))
			{
				continue;
			}
			grownSaid[item.player] = num;
			GrowthLines++;
			return GrownLine(Who(item.name), num);
		}
		return null;
	}

	private static string GrownLine(string who, int milestone)
	{
		switch (milestone)
		{
		case 1:
			return VersusTalk.Join(Lang.Trf("{0}'s place is picking up.", who), Lang.Tr("The shelves look fuller every time I pass. Anyway..."));
		case 2:
			return VersusTalk.Join(Lang.Trf("Folks wait in line at {0}'s counter now.", who), Lang.Tr("Not bad for a shop on this street. Anyway..."));
		case 3:
			return VersusTalk.Join(Lang.Trf("Everybody's talking about {0}.", who), Lang.Tr("They say that shop takes more in a day than most make in a week. Anyway..."));
		default:
			return VersusTalk.Join(Lang.Trf("Word is {0} could buy half the district.", who), Lang.Tr("I'd stay on their good side. Anyway..."));
		}
	}

	private static string EventText(MsgVsGossip g, int lobbyDay)
	{
		string text = Who(g.name);
		string text2 = A(g.item);
		string text3 = (lobbyDay - g.lobbyDay <= 1) ? Lang.Tr("last night") : Lang.Tr("the other night");
		switch (g.kind)
		{
		case "trip":
		{
			string text4 = Place(g.place);
			if (g.machine)
			{
				return VersusTalk.Join(Lang.Trf("You know that shopkeeper {0}?", text), Lang.Trf("I saw them carrying {0} back from {1} {2}.", text2, text4, text3), Lang.Tr("You think they might be getting into a new line of business? Anyway..."));
			}
			return Pick(VersusTalk.Join(Lang.Trf("You know that shopkeeper {0}?", text), Lang.Trf("I saw them carrying {0} back from {1} {2}.", text2, text4, text3), Lang.Tr("Makes you wonder what they're planning. Anyway...")), VersusTalk.Join(Lang.Trf("Funny thing, I passed {0} coming back from {1} {2}, hauling {3}.", text, text4, text3, text2), Lang.Tr("They looked pleased with themselves. Anyway...")));
		}
		case "wild":
			return VersusTalk.Join(Lang.Trf("Word is {0} has been doing business with Joe Wild.", text), Lang.Trf("They paid for {0}, I hear.", string.IsNullOrEmpty(g.item) ? Lang.Tr("something big") : g.item), Lang.Tr("They must be doing well. Anyway..."));
		case "owned":
			return Pick(VersusTalk.Join(Lang.Tr("Did you hear?"), Lang.Trf("{0} owns their shop outright now.", text), Lang.Tr("No more debt collectors knocking on their shutter. Anyway...")), VersusTalk.Join(Lang.Trf("That shopkeeper {0} paid off their whole shop, I hear.", text), Lang.Tr("Must be nice. Anyway...")));
		case "sale":
			return VersusTalk.Join(Lang.Trf("I heard {0} sold {1} for {2} credits.", text, string.IsNullOrEmpty(g.item) ? Lang.Tr("something") : text2, g.value.ToString(CultureInfo.InvariantCulture)), Lang.Tr("Business must be good over there. Anyway..."));
		default:
			return VersusTalk.Join(Lang.Trf("I heard {0} has been busy lately.", text), Lang.Tr("Lights on at all hours over there. Anyway..."));
		}
	}

	/// A hint at who hired a job against this shop; never more than a rumour.
	private static string HitLine(MsgVsGossipHit h)
	{
		string text = Who(h.buyer);
		bool flag = (h.outcome ?? "").StartsWith("stopped", StringComparison.Ordinal) || h.outcome == "nothing";
		if (VersusEffects.IsTheft(h.service))
		{
			if (!flag && !string.IsNullOrEmpty(h.item))
			{
				return VersusTalk.Join(Lang.Trf("You know, I heard that shopkeeper {0} somehow got their hands on {1}.", text, A(h.item)), Lang.Tr("Pretty sure it wasn't legal... Anyway..."));
			}
			return VersusTalk.Join(Lang.Trf("Somebody said {0} was paying people to case your place.", text), Lang.Tr("I'd watch your locks. Anyway..."));
		}
		if (flag)
		{
			return VersusTalk.Join(Lang.Trf("I heard {0} has been paying people to make trouble for you.", text), Lang.Tr("Didn't work, from the look of it. Anyway..."));
		}
		switch (h.service)
		{
		case "bm_vandal":
			return VersusTalk.Join(Lang.Tr("That mess they made of your shop?"), Lang.Trf("I heard that shopkeeper {0} paid someone to do it.", text), Lang.Tr("You didn't hear it from me. Anyway..."));
		case "rev_power":
			return VersusTalk.Join(Lang.Tr("Your lights went out, didn't they?"), Lang.Trf("Word is {0} has friends in the Revolution who owed them a favor. Anyway...", text));
		case "rev_raid":
			return VersusTalk.Join(Lang.Tr("The state of your shop after that raid..."), Lang.Trf("I heard it was {0} who set the Revolution on you. Anyway...", text));
		case "sec_tip":
		case "sec_complaint":
			return VersusTalk.Join(Lang.Tr("That inspector poking around your shop?"), Lang.Trf("I heard {0} put a word in with Security about you. Anyway...", text));
		case "sec_watchlist":
			return VersusTalk.Join(Lang.Tr("Security has an eye on you lately."), Lang.Trf("I heard {0} is the one who got you on their list. Anyway...", text));
		case "ll_discount":
			return VersusTalk.Join(Lang.Tr("That penny-pincher the other day?"), Lang.Trf("I heard {0} sent them your way. Anyway...", text));
		case "ll_timewasters":
			return VersusTalk.Join(Lang.Tr("Those hagglers wasting your time?"), Lang.Trf("I heard {0} paid them to come and bother you. Anyway...", text));
		case "ll_poach":
		case "ul_poach":
			return VersusTalk.Join(Lang.Trf("One of your regulars has been seen at {0}'s place.", text), Lang.Tr("I hear they were paid to go there. Anyway..."));
		case "ul_advert":
			return VersusTalk.Join(Lang.Tr("Seen fewer tourists lately?"), Lang.Trf("{0} has been paying people to send them elsewhere, I hear. Anyway...", text));
		case "ul_informant":
			return VersusTalk.Join(Lang.Tr("That tip you bought from a dealer?"), Lang.Tr("I wouldn't trust it."), Lang.Trf("I hear {0} paid someone to cook it. Anyway...", text));
		default:
			return Lang.Trf("I heard {0} has been paying people to make trouble for you. Anyway...", text);
		}
	}
}

[HarmonyPatch(typeof(StoreClient), "StartMainDialogue")]
internal static class VersusGossipMainPatch
{
	private static void Prefix(StoreClient __instance)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusGossip.BeforeMain(__instance);
		}
		catch (Exception ex)
		{
			Log.Error("versus: gossip at the counter threw: " + ex);
		}
	}
}

[HarmonyPatch(typeof(RunStats), "OnItemSold")]
internal static class VersusGossipSalePatch
{
	private static void Postfix(GameItem item, int cost, StoreClient client)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusGossip.Sold(item, cost, client);
		}
		catch (Exception ex)
		{
			Log.Warn("versus: gossip about a sale threw: " + ex.Message);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "OnStoreOwned")]
internal static class VersusGossipOwnedPatch
{
	private static void Postfix()
	{
		if (Net.Versus)
		{
			VersusGossip.Report("owned");
		}
	}
}

[HarmonyPatch(typeof(EmporiumAnalytics), "TrackWildUpgradePurchased")]
internal static class VersusGossipWildPatch
{
	private static void Prefix(string upgradeId)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusGossip.Upgrade(upgradeId);
		}
		catch (Exception ex)
		{
			Log.Warn("versus: gossip about a Joe Wild upgrade threw: " + ex.Message);
		}
	}
}

[HarmonyPatch(typeof(MapUIManager), "OnGoingOutside")]
internal static class VersusGossipTripOutPatch
{
	private static void Prefix()
	{
		if (Net.Versus)
		{
			VersusGossip.TripOut();
		}
	}
}

[HarmonyPatch(typeof(MapUIManager), "OnReturning")]
internal static class VersusGossipTripBackPatch
{
	private static void Prefix(MapUIManager __instance, out string __state)
	{
		__state = Net.Versus ? __instance.Current?.Id : null;
	}

	private static void Postfix(string __state)
	{
		if (__state != null)
		{
			VersusGossip.TripBack(__state);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "BeginDay")]
internal static class VersusGossipDayPatch
{
	private static void Postfix()
	{
		if (Net.Versus)
		{
			VersusGossip.NewDay();
		}
	}
}

/// After the opening's jobs report their outcome.
[HarmonyPatch(typeof(StoreShutterButton), "OnShutterDoorOpenMorning")]
internal static class VersusGossipOpenPatch
{
	[HarmonyPriority(Priority.Low)]
	private static void Postfix()
	{
		if (Net.Versus)
		{
			VersusGossip.Ask();
		}
	}
}
