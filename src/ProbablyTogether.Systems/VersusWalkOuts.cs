using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// A cheated customer who walked out of a shop for a rival's, and the week their faction follows them.
public sealed class VsWalkOut
{
	public string id = "";

	public int cheater;

	public string cheaterName = "";

	public int rival;

	public string rivalName = "";

	public string faction = "";

	public string customer = "";

	public bool refunded;

	/// The lobby day of the walk-out; customers leave at the openings of the next seven.
	public int lobbyDay;

	public int until;

	/// The last opening a customer was taken for this walk-out.
	public int lastDay;
}

/// One customer of a walk-out's faction: from the cheating shop to the host, and from the host to the rival.
public sealed class VsWalkJoin
{
	public string key = "";

	public string walk = "";

	public int rival;

	public string from = "";

	public string id = "";

	public string name = "";

	public string faction = "";

	public int lobbyDay;

	public bool delivered;
}

public sealed class MsgVsWalkGot
{
	public string key = "";
}

public sealed class MsgVsWalkAsk
{
	public int n;
}

/// Versus: the game's cheated customer who comes back for a refund (the chemical feedback client) ends with a line:
/// they won't be back, and they take their business to the rival their faction likes best, never the same rival twice
/// in a row for the same shop. For seven lobby days one customer of that faction leaves the cheating shop's queue at
/// each opening and joins the rival's queue at its next opening, through the host.
public static class VersusWalkOuts
{
	internal const string KOut = "vs.walk.out";

	internal const string KLeft = "vs.walk.left";

	internal const string KJoin = "vs.walk.join";

	internal const string KGot = "vs.walk.got";

	internal const string KAsk = "vs.walk.ask";

	internal const string FeedbackId = "chemical_feedback_client";

	/// Lobby days a walk-out lasts.
	public const int Days = 7;

	// This copy: its walk-outs as the cheating shop, the customers coming its way, the keys it was told.
	private static readonly List<VsWalkOut> outs = new List<VsWalkOut>();

	private static readonly List<VsWalkJoin> incoming = new List<VsWalkJoin>();

	private static readonly List<string> got = new List<string>();

	private static int seq;

	private static int lastRival = -1;

	private static string loadedFrom;

	// Host: every walk-out of the run and the customers passed on.
	private static readonly List<VsWalkOut> records = new List<VsWalkOut>();

	private static readonly List<VsWalkJoin> joins = new List<VsWalkJoin>();

	private static string hostLoadedFrom;

	// The choice branches of the feedback clients patched, for the bots.
	private static readonly HashSet<Dialogue> refuseHeads = new HashSet<Dialogue>();

	private static readonly HashSet<Dialogue> refundHeads = new HashSet<Dialogue>();

	public static int WalkOuts;

	public static int Removed;

	public static int Received;

	public static int Told;

	public static int Patched;

	public static string LastRival = "";

	public static int LastRivalPlayer = -1;

	public static string LastLine = "";

	public static string LastRemoved = "";

	public static StoreClient LastRemovedClient;

	public static string LastRemovedFaction = "";

	public static string LastReceived = "";

	public static string LastFrom = "";

	public static int HostRecords;

	public static int HostPassed;

	public static int HostDelivered;

	public static int Waiting
	{
		get
		{
			EnsureLoaded();
			return incoming.Count;
		}
	}

	public static int Active
	{
		get
		{
			EnsureLoaded();
			int lobbyDay = LobbyDay;
			return outs.Count((VsWalkOut w) => w.until >= lobbyDay);
		}
	}

	private static int LobbyDay => Versus.Rules?.lobbyDay ?? 1;

	[SystemInit]
	internal static void Init()
	{
		Versus.RegisterKind(KOut, ServerOut, null);
		Versus.RegisterKind(KLeft, ServerLeft, null);
		Versus.RegisterKind(KGot, ServerGot, null);
		Versus.RegisterKind(KAsk, ServerAsk, null);
		Versus.RegisterKind(KJoin, null, ClientJoin);
	}

	/// The index of the refund (or the refusal) among a feedback client's choices; -1 when not there yet.
	public static int ChoiceIndex(Dialogue at, bool refund)
	{
		if (at?.choices == null)
		{
			return -1;
		}
		HashSet<Dialogue> hashSet = refund ? refundHeads : refuseHeads;
		for (int i = 0; i < at.choices.Count; i++)
		{
			if (at.choices[i].Item2 != null && hashSet.Contains(at.choices[i].Item2))
			{
				return i;
			}
		}
		return -1;
	}

	// ---- The cheated customer's line

	/// The game has made a cheated customer who comes back: each choice's last line is followed by the walk-out line,
	/// which takes over that line's end action (the refund or the reputation loss, then the customer leaves).
	internal static void OnFeedbackClient(StoreClient c, string faction)
	{
		if (c?.mainDialogue == null || string.IsNullOrEmpty(faction))
		{
			return;
		}
		Dialogue dialogue = null;
		Dialogue dialogue2 = c.mainDialogue;
		int num = 0;
		while (dialogue2 != null && dialogue2.choices.Count == 0 && num++ < 64)
		{
			dialogue = dialogue2;
			dialogue2 = dialogue2.nextDialogue;
		}
		if (dialogue2 == null || dialogue2.choices.Count == 0)
		{
			Log.Warn("versus: a cheated customer's dialogue has no choice to follow");
			return;
		}
		Dialogue last = dialogue2;
		HashSet<Dialogue> done = new HashSet<Dialogue>();
		PatchChoices(c, faction, last, done, refund: false);
		if (dialogue != null)
		{
			// The game adds the refund choice in this line's end action, once the customer has had their say.
			Action old = dialogue.endAction;
			dialogue.endAction = delegate
			{
				old?.Invoke();
				try
				{
					PatchChoices(c, faction, last, done, refund: true);
				}
				catch (Exception ex)
				{
					Log.Error("versus: adding the walk-out line to the refund threw: " + ex);
				}
			};
		}
		Patched++;
		Log.Info("versus: a cheated customer (" + c.displayName + ", " + faction + ") comes back to our shop");
	}

	private static void PatchChoices(StoreClient c, string faction, Dialogue last, HashSet<Dialogue> done, bool refund)
	{
		foreach ((GameItem, Dialogue, Action) choice in last.choices)
		{
			Dialogue item = choice.Item2;
			if (item == null || !done.Add(item))
			{
				continue;
			}
			(refund ? refundHeads : refuseHeads).Add(item);
			Dialogue dialogue = item;
			int num = 0;
			while (dialogue.nextDialogue != null && num++ < 64)
			{
				dialogue = dialogue.nextDialogue;
			}
			Dialogue line = new Dialogue();
			line.SetText(dialogue.title, Lang.Tr("I won't be coming back."));
			line.portrait = dialogue.portrait;
			line.priority = dialogue.priority;
			line.endAction = dialogue.endAction;
			line.endActionDelay = dialogue.endActionDelay;
			bool flag = refund;
			bool said = false;
			line.startAction = delegate
			{
				if (said)
				{
					return;
				}
				said = true;
				try
				{
					Speak(c, faction, line, flag);
				}
				catch (Exception ex)
				{
					Log.Error("versus: the walk-out line threw: " + ex);
				}
			};
			dialogue.endAction = null;
			dialogue.nextDialogue = line;
		}
	}

	private static bool Up(VsRow r)
	{
		return r != null && r.player != Net.LocalPlayer && !r.retired && r.spec.Length > 0 && r.state != "starting" && r.state != "loading" && r.state != "over" && r.state != "offline";
	}

	private static int Rep(VsRow r, string faction)
	{
		if (r.rep != null && r.rep.TryGetValue(faction, out var value))
		{
			return value;
		}
		return 0;
	}

	/// The rival with the best standing with the faction, not the one this shop sent the last walk-out to unless it is the
	/// only rival.
	internal static VsRow PickRival(string faction)
	{
		EnsureLoaded();
		List<VsRow> list = (from r in Versus.Board.Where(Up)
			orderby Rep(r, faction) descending, r.player
			select r).ToList();
		return list.FirstOrDefault((VsRow r) => r.player != lastRival) ?? list.FirstOrDefault();
	}

	private static string Who(string name)
	{
		return (name ?? "").Replace("<", "").Replace(">", "").Trim();
	}

	/// The walk-out line starts: the rival is picked now, the line names them and the walk-out is kept and told.
	private static void Speak(StoreClient c, string faction, Dialogue line, bool refund)
	{
		if (!Net.Versus || Versus.Rules == null)
		{
			return;
		}
		EnsureLoaded();
		VsRow vsRow = PickRival(faction);
		if (vsRow == null)
		{
			string text0 = VersusTalk.Join(Lang.Tr("I won't be coming back."), Lang.Tr("Don't expect my friends either."));
			LastLine = VersusTalk.Flat(text0);
			VersusTalk.Say(line, line.title, text0);
			Log.Info("versus: " + c.displayName + " walks out with no rival to go to");
			return;
		}
		string text = Who(vsRow.name);
		string text2 = refund ? VersusTalk.Join(Lang.Tr("Some people think they can cheat the Lower Levels and get away with it."), Lang.Tr("Credits back or not, I won't be coming back."), Lang.Trf("I'm taking my business to {0}'s shop, and I'll tell everyone I know to do the same.", text), Lang.Tr("They don't cheat their customers.")) : VersusTalk.Join(Lang.Tr("Fine, keep your credits."), Lang.Tr("I won't be coming back, and neither will my friends."), Lang.Trf("{0} runs an honest counter down the way, and they'll be getting our business from now on.", text));
		LastLine = VersusTalk.Flat(text2);
		// One bubble a sentence; the line's end action (the refund or the reputation loss) moves to the last.
		VersusTalk.Say(line, line.title, text2);
		int lobbyDay = LobbyDay;
		VsWalkOut vsWalkOut = new VsWalkOut
		{
			id = (Versus.Rules.run ?? "") + "-w" + Net.LocalPlayer + "-" + (++seq),
			cheater = Net.LocalPlayer,
			rival = vsRow.player,
			rivalName = vsRow.name,
			faction = faction,
			customer = c.displayName ?? "",
			refunded = refund,
			lobbyDay = lobbyDay,
			until = lobbyDay + Days,
			lastDay = lobbyDay
		};
		outs.Add(vsWalkOut);
		lastRival = vsRow.player;
		WalkOuts++;
		LastRival = vsRow.name;
		LastRivalPlayer = vsRow.player;
		Save();
		Versus.ToHost(KOut, vsWalkOut);
		Log.Info("versus: " + c.displayName + " walks out " + (refund ? "after a refund" : "after the reputation loss") + " for " + vsRow.name + "'s shop (" + faction + " standing " + Rep(vsRow, faction) + "); " + faction + " customers follow until lobby day " + vsWalkOut.until + ": \"" + LastLine + "\"");
	}

	// ---- This copy at its opening

	private static bool Ordinary(StoreClient c)
	{
		return OrdinaryCustomers.Is(c) && !string.IsNullOrEmpty(c.identifier) && StoreClientListDict.storeClientDict.ContainsKey(c.identifier) && !c.isSecurity && !c.isWanted && c.dismissable && c.clientIntent != StoreClient.ClientIntent.INSPECTION && c.clientIntent != StoreClient.ClientIntent.RENT && c.clientIntent != StoreClient.ClientIntent.LOAN_SHARK && c.clientIntent != StoreClient.ClientIntent.DIALOGUE;
	}

	internal static void OnOpened(PlayerStore ps)
	{
		EnsureLoaded();
		List<StoreClient> list = VersusEffectsCustomers.Queue(ps);
		if (list == null)
		{
			return;
		}
		Leave(list);
		Arrive(ps, list);
	}

	/// One customer of each walk-out's faction leaves our queue for the rival's.
	private static void Leave(List<StoreClient> list)
	{
		int lobbyDay = LobbyDay;
		bool flag = false;
		foreach (VsWalkOut item in outs)
		{
			if (lobbyDay <= item.lobbyDay || lobbyDay > item.until || item.lastDay >= lobbyDay)
			{
				continue;
			}
			item.lastDay = lobbyDay;
			flag = true;
			string faction = item.faction;
			StoreClient storeClient = (from c in list
				where Ordinary(c) && c.clientFaction == faction
				orderby VersusEffectsCustomers.Budget(c) descending
				select c).FirstOrDefault();
			if (storeClient == null)
			{
				Log.Info("versus: no " + faction + " customer in our queue today to walk out to " + item.rivalName + "'s");
				continue;
			}
			list.Remove(storeClient);
			Removed++;
			LastRemoved = storeClient.identifier;
			LastRemovedClient = storeClient;
			LastRemovedFaction = faction;
			Versus.ToHost(KLeft, new VsWalkJoin
			{
				walk = item.id,
				id = storeClient.identifier,
				name = storeClient.displayName ?? storeClient.identifier,
				faction = faction,
				lobbyDay = lobbyDay
			});
			Log.Info("versus: " + storeClient.identifier + " (" + faction + ") goes to " + item.rivalName + "'s shop instead of ours (walk-out of lobby day " + item.lobbyDay + ", until " + item.until + ")");
		}
		int num = outs.RemoveAll((VsWalkOut w) => w.until < lobbyDay);
		if (flag || num > 0)
		{
			Save();
		}
	}

	/// The customers who walked out of a rival's shop join our queue.
	private static void Arrive(PlayerStore ps, List<StoreClient> list)
	{
		if (incoming.Count == 0)
		{
			return;
		}
		foreach (VsWalkJoin item in incoming.ToList())
		{
			incoming.Remove(item);
			try
			{
				if (!StoreClientListDict.storeClientDict.ContainsKey(item.id))
				{
					Log.Warn("versus: a customer who walked out of " + item.from + "'s shop we cannot make here: " + item.id);
					continue;
				}
				StoreClient storeClient = StoreClientListDict.CreateStoreClient(item.id);
				if (storeClient == null || storeClient.identifier != item.id)
				{
					continue;
				}
				VersusVisitors.Made(storeClient);
				list.Add(storeClient);
				ps.storeClientManager.TrackClient(storeClient);
				Received++;
				LastReceived = item.id;
				LastFrom = item.from;
				ProbablyTogether.UI.Notices.Show(Lang.Trf("{0} walked out of {1}'s shop and comes to yours today.", storeClient.displayName ?? item.name, Who(item.from)), "versus");
				Log.Info("versus: " + item.id + " (" + item.faction + ") walked out of " + item.from + "'s shop and joined our queue");
			}
			catch (Exception ex)
			{
				Log.Error("versus: queueing " + item.id + " threw: " + ex);
			}
		}
		Save();
	}

	internal static void Ask()
	{
		if (Net.Versus && Versus.Rules != null)
		{
			Versus.ToHost(KAsk, new MsgVsWalkAsk());
		}
	}

	private static void ClientJoin(JToken d)
	{
		VsWalkJoin vsWalkJoin = Wire.To<VsWalkJoin>(d);
		if (vsWalkJoin == null || string.IsNullOrEmpty(vsWalkJoin.key))
		{
			return;
		}
		EnsureLoaded();
		if (!got.Contains(vsWalkJoin.key))
		{
			got.Add(vsWalkJoin.key);
			if (got.Count > 64)
			{
				got.RemoveAt(0);
			}
			incoming.Add(vsWalkJoin);
			Told++;
			Save();
			Log.Info("versus: " + vsWalkJoin.id + " walked out of " + vsWalkJoin.from + "'s shop and will come to ours at our next opening");
		}
		Versus.ToHost(KGot, new MsgVsWalkGot
		{
			key = vsWalkJoin.key
		});
	}

	// ---- Host

	private static void ServerOut(int player, JToken d)
	{
		VsWalkOut m = Wire.To<VsWalkOut>(d);
		if (m == null || string.IsNullOrEmpty(m.id))
		{
			return;
		}
		EnsureHost();
		if (records.Any((VsWalkOut r) => r.id == m.id))
		{
			return;
		}
		m.cheater = player;
		m.cheaterName = Versus.Row(player)?.name ?? Net.PlayerName(player);
		VsWalkOut vsWalkOut = records.LastOrDefault((VsWalkOut r) => r.cheater == player);
		if (vsWalkOut != null && vsWalkOut.rival == m.rival)
		{
			Log.Warn("versus: " + m.cheaterName + "'s walk-out goes to " + m.rivalName + " twice in a row");
		}
		records.Add(m);
		HostRecords++;
		SaveHost();
		VersusMood.WalkOut();
		Log.Info("versus: a cheated customer walked out of " + m.cheaterName + "'s shop for " + m.rivalName + "'s (" + m.faction + ", lobby day " + m.lobbyDay + " to " + m.until + ")");
	}

	private static void ServerLeft(int player, JToken d)
	{
		VsWalkJoin m = Wire.To<VsWalkJoin>(d);
		if (m == null)
		{
			return;
		}
		EnsureHost();
		VsWalkOut vsWalkOut = records.FirstOrDefault((VsWalkOut r) => r.id == m.walk && r.cheater == player);
		if (vsWalkOut == null)
		{
			Log.Warn("versus: a customer left " + Net.PlayerName(player) + "'s shop for a walk-out we do not know: " + m.walk);
			return;
		}
		m.key = m.walk + "-" + m.lobbyDay;
		if (joins.Any((VsWalkJoin j) => j.key == m.key))
		{
			return;
		}
		m.rival = vsWalkOut.rival;
		m.from = vsWalkOut.cheaterName;
		m.delivered = false;
		joins.Add(m);
		HostPassed++;
		SaveHost();
		Log.Info("versus: " + m.id + " leaves " + m.from + "'s shop for " + vsWalkOut.rivalName + "'s");
		Deliver(m.rival);
	}

	private static void ServerGot(int player, JToken d)
	{
		MsgVsWalkGot m = Wire.To<MsgVsWalkGot>(d);
		if (m == null)
		{
			return;
		}
		EnsureHost();
		VsWalkJoin vsWalkJoin = joins.FirstOrDefault((VsWalkJoin j) => j.key == m.key && j.rival == player);
		if (vsWalkJoin != null && !vsWalkJoin.delivered)
		{
			vsWalkJoin.delivered = true;
			HostDelivered++;
			SaveHost();
		}
	}

	private static void ServerAsk(int player, JToken d)
	{
		EnsureHost();
		Deliver(player);
	}

	private static void Deliver(int player)
	{
		if (player != Net.LocalPlayer && !Server.ByPlayer.ContainsKey(player))
		{
			return;
		}
		foreach (VsWalkJoin item in joins.Where((VsWalkJoin j) => j.rival == player && !j.delivered).ToList())
		{
			Versus.ToPlayer(player, KJoin, item);
		}
	}

	// ---- Files

	private static string CopyFile => (Versus.RunFolder != null) ? (Versus.RunFolder + "/walkouts.json") : null;

	private static string HostFile => (Versus.RunFolder != null) ? (Versus.RunFolder + "/walkouts-host.json") : null;

	private static void EnsureLoaded()
	{
		string runFolder = Versus.FolderKey;
		if (runFolder == loadedFrom)
		{
			return;
		}
		loadedFrom = runFolder;
		outs.Clear();
		incoming.Clear();
		got.Clear();
		refuseHeads.Clear();
		refundHeads.Clear();
		seq = 0;
		lastRival = -1;
		try
		{
			if (CopyFile != null && File.Exists(CopyFile))
			{
				JObject jObject = JObject.Parse(File.ReadAllText(CopyFile));
				seq = ((int?)jObject["seq"]) ?? 0;
				lastRival = ((int?)jObject["lastRival"]) ?? (-1);
				outs.AddRange((jObject["outs"] as JArray)?.ToObject<List<VsWalkOut>>(Wire.Serializer) ?? new List<VsWalkOut>());
				incoming.AddRange((jObject["incoming"] as JArray)?.ToObject<List<VsWalkJoin>>(Wire.Serializer) ?? new List<VsWalkJoin>());
				got.AddRange((jObject["got"] as JArray)?.ToObject<List<string>>(Wire.Serializer) ?? new List<string>());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the walk-outs could not be read: " + ex.Message);
		}
	}

	private static void Save()
	{
		try
		{
			if (CopyFile != null)
			{
				File.WriteAllText(CopyFile, new JObject
				{
					["seq"] = seq,
					["lastRival"] = lastRival,
					["outs"] = JArray.FromObject(outs, Wire.Serializer),
					["incoming"] = JArray.FromObject(incoming, Wire.Serializer),
					["got"] = JArray.FromObject(got, Wire.Serializer)
				}.ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the walk-outs could not be kept: " + ex.Message);
		}
	}

	private static void EnsureHost()
	{
		string runFolder = Versus.FolderKey;
		if (runFolder == hostLoadedFrom)
		{
			return;
		}
		hostLoadedFrom = runFolder;
		records.Clear();
		joins.Clear();
		try
		{
			if (HostFile != null && File.Exists(HostFile))
			{
				JObject jObject = JObject.Parse(File.ReadAllText(HostFile));
				records.AddRange((jObject["records"] as JArray)?.ToObject<List<VsWalkOut>>(Wire.Serializer) ?? new List<VsWalkOut>());
				joins.AddRange((jObject["joins"] as JArray)?.ToObject<List<VsWalkJoin>>(Wire.Serializer) ?? new List<VsWalkJoin>());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the run's walk-outs could not be read: " + ex.Message);
		}
	}

	private static void SaveHost()
	{
		int lobbyDay = LobbyDay;
		joins.RemoveAll((VsWalkJoin j) => j.delivered && lobbyDay - j.lobbyDay > Days + 1);
		try
		{
			if (HostFile != null)
			{
				File.WriteAllText(HostFile, new JObject
				{
					["records"] = JArray.FromObject(records, Wire.Serializer),
					["joins"] = JArray.FromObject(joins, Wire.Serializer)
				}.ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the run's walk-outs could not be kept: " + ex.Message);
		}
	}
}

[HarmonyPatch(typeof(StoreClientListSpec), "CreateChemicalFeedbackClient")]
internal static class VersusWalkOutsFeedbackPatch
{
	private static void Postfix(StoreClient __result, SoldItem soldItem)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusWalkOuts.OnFeedbackClient(__result, soldItem?.factionId ?? __result?.clientFaction);
		}
		catch (Exception ex)
		{
			Log.Error("versus: the walk-out line for a cheated customer threw: " + ex);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "OnShutterOpened")]
internal static class VersusWalkOutsOpenPatch
{
	private static void Postfix(PlayerStore __instance)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusWalkOuts.OnOpened(__instance);
		}
		catch (Exception ex)
		{
			Log.Error("versus: walk-outs at the opening threw: " + ex);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "BeginDay")]
internal static class VersusWalkOutsDayPatch
{
	private static void Postfix()
	{
		if (Net.Versus)
		{
			VersusWalkOuts.Ask();
		}
	}
}
