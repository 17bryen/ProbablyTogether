using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// An item in a parcel as it travels through the host, with the sender's asking price.
public sealed class VsParcelItem
{
	public Subtree item;

	public string id = "";

	public string name = "";

	public int value;

	/// The item's heat when it was stolen, or -1.
	public int heat = -1;

	public int price;
}

/// A parcel on the host's list (parcels.json).
public sealed class VsParcel
{
	public string id = "";

	public int lobbyDay;

	public int sender;

	public string senderName = "";

	public ulong senderSteam;

	public int recipient;

	public string recipientName = "";

	public ulong recipientSteam;

	/// hired, picked, settled, cancelled.
	public string state = "hired";

	public int fee;

	public List<VsParcelItem> items = new List<VsParcelItem>();

	/// The items the recipient bought, by place in the parcel.
	public List<int> sold = new List<int>();

	public int paid;

	/// The settlement reached the sender's copy.
	public bool done;
}

/// Host to the sender: a courier comes for this parcel.
public sealed class MsgVsParcelPickup
{
	public string id = "";

	public int recipient;

	public string recipientName = "";

	public int lobbyDay;
}

/// Sender to the host: the goods and the fee, or the parcel called off.
public sealed class MsgVsParcelHandOver
{
	public string id = "";

	public bool cancel;

	public int fee;

	public List<VsParcelItem> items = new List<VsParcelItem>();
}

/// Host to the sender: the courier left with the goods, or they come back with the fee.
public sealed class MsgVsParcelTaken
{
	public string id = "";

	public bool ok;

	public string why = "";

	public int fee;

	public string recipientName = "";

	public List<VsParcelItem> items = new List<VsParcelItem>();
}

/// Host to the recipient: a parcel its courier offers at the next opening.
public sealed class MsgVsParcelDeliver
{
	public string id = "";

	public string from = "";

	public List<VsParcelItem> items = new List<VsParcelItem>();

	/// This copy: the game day its courier first joined the queue, 0 before.
	public int queuedDay;
}

/// Recipient to the host: what it bought.
public sealed class MsgVsParcelResult
{
	public string id = "";

	public List<int> bought = new List<int>();

	/// What the recipient's game charged for an item it bought on its own, by place; the rest go at their asking prices.
	public Dictionary<int, int> paid = new Dictionary<int, int>();
}

/// Host to the sender: the money for what was bought, and what comes back.
public sealed class MsgVsParcelSettle
{
	public string id = "";

	public string recipientName = "";

	public int paid;

	public List<string> sold = new List<string>();

	public List<VsParcelItem> back = new List<VsParcelItem>();

	/// This copy: the game day it came, the money is in the till, the goods are back on the counter.
	public int day;

	public bool credited;

	public bool returned;
}

public sealed class MsgVsParcelAsk
{
	public int n;
}

/// This copy's side of the parcels (parcels-here.json).
public sealed class VsParcelHere
{
	public List<MsgVsParcelPickup> pickups = new List<MsgVsParcelPickup>();

	public List<MsgVsParcelDeliver> incoming = new List<MsgVsParcelDeliver>();

	public List<MsgVsParcelSettle> settles = new List<MsgVsParcelSettle>();

	public List<string> seen = new List<string>();

	/// Settles credited ("credit:" id) or returned ("return:" id) since the game's last save.
	public List<string> unsaved = new List<string>();

	/// Goods bought from a courier since the game's last save, and those a load took away, placed again at the next opening.
	public List<VsParcelBuy> bought = new List<VsParcelBuy>();

	public List<VsParcelBuy> rebuy = new List<VsParcelBuy>();
}

/// What this copy bought from a parcel, and what it paid.
public sealed class VsParcelBuy
{
	public string id;

	public string from;

	public List<VsParcelItem> items = new List<VsParcelItem>();

	public int paid;
}

/// Versus: the fixer's parcel service, trade between rival shops from the first week. The sender hires it against a
/// rival; a courier comes to the sender's counter and takes up to six of the goods on it, each at an asking price, for a
/// fee. At the recipient's next opening a courier is first in line and sells the parcel like the game's own sellers, at
/// those prices; the host pays the sender for what was bought, and the rest is back on the sender's counter at their next
/// opening. Stolen goods keep their heat both ways.
public static class VersusParcels
{
	internal const string Service = "parcel";

	internal const string KAsk = "vs.pc.ask";

	internal const string KPickup = "vs.pc.pickup";

	internal const string KHandOver = "vs.pc.handover";

	internal const string KTaken = "vs.pc.taken";

	internal const string KDeliver = "vs.pc.deliver";

	internal const string KResult = "vs.pc.result";

	internal const string KSettle = "vs.pc.settle";

	internal const string PickupId = "bellunVsParcelPickup";

	internal const string CourierId = "bellunVsParcelCourier";

	internal const int MaxItems = 6;

	/// The pickup courier's answers, in order.
	internal const int ChoiceTheseItems = 0;

	internal const int ChoiceNeverMind = 1;

	/// The fee: this percent of the asking total, at least MinFee. Dearer than the request board on purpose.
	internal const int FeePercent = 15;

	internal const int MinFee = 50;

	/// The asking price of a piece, whatever it is worth.
	internal const int MinPrice = 1;

	internal const int MaxPrice = 999999;

	private sealed class Visit
	{
		public string Id = "";

		public bool Pickup;

		public string Other = "";

		public MsgVsParcelDeliver Parcel;

		public bool Unpacked;

		public bool Done;

		/// The pickup courier's open question to the player; the trade tablet shows the goods from then on.
		public Dialogue Question;

		public readonly Dictionary<GameItem, int> Places = new Dictionary<GameItem, int>();

		public readonly List<int> Bought = new List<int>();

		public readonly Dictionary<int, int> Paid = new Dictionary<int, int>();
	}

	// Host
	private static readonly List<VsParcel> parcels = new List<VsParcel>();

	private static string runId;

	// This copy
	private static VsParcelHere here = new VsParcelHere();

	private static string loadedFor;

	private static readonly Dictionary<int, int> myDay = new Dictionary<int, int>();

	private static readonly ConditionalWeakTable<StoreClient, Visit> visits = new ConditionalWeakTable<StoreClient, Visit>();

	private static readonly Dictionary<string, StoreClient> live = new Dictionary<string, StoreClient>(StringComparer.Ordinal);

	/// The parcel goods on this copy's counter, at their asking price while not bought.
	private static readonly Dictionary<GameItem, int> prices = new Dictionary<GameItem, int>();

	private static bool wasUp;

	public static int ParcelsHired;

	public static int ParcelsPickedUp;

	public static int ParcelsDelivered;

	/// This copy's parcel goods a rival bought.
	public static int ItemsSold;

	/// This copy's parcel goods back on its counter.
	public static int ItemsReturned;

	public static int FeesPaid;

	/// Goods this copy bought from a rival's parcel, and what it paid.
	public static int ItemsBought;

	public static int SpentOnParcels;

	/// What this copy was paid for its parcels.
	public static int PaidIn;

	public static int Declined;

	/// Times the player said the goods were out with nothing on the counter that could go.
	public static int EmptyCalls;

	/// What the courier said when called to an empty counter (for bots).
	public static string EmptyLines = "";

	public static int HostPicked;

	public static int HostSettled;

	public static string LastParcel = "";

	/// The last courier this copy put in its queue.
	public static StoreClient LastCourier;

	private static int LobbyDay => Versus.Rules?.lobbyDay ?? 1;

	private static int Today => StoreStation.Instance?.dayCounter ?? 0;

	internal static int Priced => prices.Count;

	[SystemInit]
	internal static void Init()
	{
		Versus.RegisterKind(KAsk, ServerAsk, null);
		Versus.RegisterKind(KPickup, null, ClientPickup);
		Versus.RegisterKind(KHandOver, ServerHandOver, null);
		Versus.RegisterKind(KTaken, null, ClientTaken);
		Versus.RegisterKind(KDeliver, null, ClientDeliver);
		Versus.RegisterKind(KResult, ServerResult, null);
		Versus.RegisterKind(KSettle, null, ClientSettle);
	}

	private static void EnsureRun()
	{
		string text = Versus.RunKey;
		if (text == runId)
		{
			return;
		}
		runId = text;
		parcels.Clear();
		myDay.Clear();
		live.Clear();
		prices.Clear();
		wasUp = false;
		if (Net.LinkServer)
		{
			LoadHost();
		}
	}

	internal static int Fee(int askingTotal)
	{
		return Math.Max(MinFee, (int)Math.Round((double)askingTotal * (double)FeePercent / 100.0, MidpointRounding.AwayFromZero));
	}

	internal static int ValueOf(GameItem item)
	{
		return (int)Math.Max(0L, Math.Min(100000L, item.GetCurrentValue(useRetailMarkup: false, withChild: true, includeEvents: true, forceMarkup: false, 0L)));
	}

	private static string Who(string name)
	{
		return (name ?? "").Replace("<", "").Replace(">", "").Trim();
	}

	private static string Credits(int v)
	{
		return v.ToString(CultureInfo.InvariantCulture);
	}

	// ---- The hire (VersusFixer asks)

	/// Why this copy cannot send a parcel to the target now, or null; the usual target rules are checked before.
	internal static string LocalHireRefusal(VsRow target)
	{
		if (!Versus.ShopUp || Game.Store == null)
		{
			return Lang.Tr("Your shop is not up.");
		}
		if (myDay.TryGetValue(target.player, out var value) && value == LobbyDay)
		{
			return Lang.Trf("A parcel for {0} already went out today.", target.name);
		}
		return null;
	}

	/// Host: one parcel per sender and rival a lobby day; a called-off one does not count.
	internal static string ServerHireRefusal(VsRow buyer, VsRow target)
	{
		EnsureRun();
		int lobbyDay = LobbyDay;
		if (parcels.Any((VsParcel p) => p.lobbyDay == lobbyDay && p.state != "cancelled" && SameSteam(p.sender, p.senderSteam, buyer) && SameSteam(p.recipient, p.recipientSteam, target)))
		{
			return "a parcel for that rival already went out today";
		}
		return null;
	}

	private static bool SameSteam(int player, ulong steam, VsRow row)
	{
		return row != null && (player == row.player || (steam != 0L && row.steam == steam));
	}

	/// Host: the fixer took the hire; the parcel is on the list and a courier goes to the sender.
	internal static void ServerHired(int buyer, VsRow buyerRow, VsRow targetRow, int lobbyDay)
	{
		EnsureRun();
		VsParcel vsParcel = new VsParcel
		{
			id = Versus.Rules.run + "-p" + parcels.Count.ToString(CultureInfo.InvariantCulture),
			lobbyDay = lobbyDay,
			sender = buyer,
			senderName = buyerRow.name,
			senderSteam = buyerRow.steam,
			recipient = targetRow.player,
			recipientName = targetRow.name,
			recipientSteam = targetRow.steam
		};
		parcels.Add(vsParcel);
		SaveHost();
		Log.Info("versus: " + buyerRow.name + " hired the parcel service to " + targetRow.name + " (" + vsParcel.id + ") on lobby day " + lobbyDay);
		SendPickup(vsParcel);
	}

	/// The host took this copy's hire: a courier is on the way.
	internal static void Hired(MsgVsHired m)
	{
		myDay[m.target] = m.lobbyDay;
		ParcelsHired++;
		LastParcel = "hired to " + Net.PlayerName(m.target);
		Log.Info("versus: the fixer sends a courier for our parcel to " + Net.PlayerName(m.target));
	}

	// ---- Host: the list

	private static string HostFile => (Versus.RunFolder != null) ? (Versus.RunFolder + "/parcels.json") : null;

	private static void SaveHost()
	{
		try
		{
			if (HostFile != null)
			{
				File.WriteAllText(HostFile, JArray.FromObject(parcels, Wire.Serializer).ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: parcels.json could not be written: " + ex.Message);
		}
	}

	private static void LoadHost()
	{
		parcels.Clear();
		try
		{
			if (HostFile != null && File.Exists(HostFile))
			{
				parcels.AddRange(JArray.Parse(File.ReadAllText(HostFile)).ToObject<List<VsParcel>>(Wire.Serializer) ?? new List<VsParcel>());
				Log.Info("versus: " + parcels.Count((VsParcel p) => p.state == "hired" || p.state == "picked" || (p.state == "settled" && !p.done)) + " parcel(s) under way read back from parcels.json");
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: parcels.json could not be read: " + ex.Message);
		}
	}

	private static bool Connected(int player)
	{
		return player == Net.LocalPlayer || Server.ByPlayer.ContainsKey(player);
	}

	/// A shop's player id now (it changes on a rejoin), or -1 while they are away.
	private static int Now(ref int player, ulong steam)
	{
		if (Connected(player))
		{
			VsRow vsRow = Versus.Row(player);
			if (vsRow == null || steam == 0L || vsRow.steam == steam)
			{
				return player;
			}
		}
		if (steam != 0L)
		{
			VsRow vsRow2 = Versus.Board.FirstOrDefault((VsRow r) => r.steam == steam && Connected(r.player));
			if (vsRow2 != null)
			{
				player = vsRow2.player;
				return player;
			}
		}
		return -1;
	}

	private static void SendPickup(VsParcel p)
	{
		int num = Now(ref p.sender, p.senderSteam);
		if (num < 0)
		{
			Log.Info("versus: " + p.senderName + " is away; the courier for parcel " + p.id + " waits for them");
			return;
		}
		Versus.ToPlayer(num, KPickup, new MsgVsParcelPickup
		{
			id = p.id,
			recipient = p.recipient,
			recipientName = p.recipientName,
			lobbyDay = p.lobbyDay
		});
	}

	private static void Deliver(VsParcel p)
	{
		int num = Now(ref p.recipient, p.recipientSteam);
		if (num < 0)
		{
			Log.Info("versus: " + p.recipientName + " is away; parcel " + p.id + " waits for them");
			return;
		}
		Versus.ToPlayer(num, KDeliver, new MsgVsParcelDeliver
		{
			id = p.id,
			from = p.senderName,
			items = p.items
		});
	}

	private static void Settle(VsParcel p)
	{
		int num = Now(ref p.sender, p.senderSteam);
		if (num < 0)
		{
			Log.Info("versus: " + p.senderName + " is away; the money and goods of parcel " + p.id + " wait for them");
			return;
		}
		Versus.ToPlayer(num, KSettle, new MsgVsParcelSettle
		{
			id = p.id,
			recipientName = p.recipientName,
			paid = p.paid,
			sold = p.sold.Select((int i) => p.items[i].name).ToList(),
			back = p.items.Where((VsParcelItem it, int i) => !p.sold.Contains(i)).ToList()
		});
		p.done = true;
		SaveHost();
	}

	private static void ServerAsk(int from, JToken d)
	{
		EnsureRun();
		VsRow vsRow = Versus.Row(from);
		if (vsRow == null)
		{
			return;
		}
		foreach (VsParcel item in parcels.ToList())
		{
			if (SameSteam(item.sender, item.senderSteam, vsRow))
			{
				item.sender = from;
				if (item.state == "hired")
				{
					SendPickup(item);
				}
				else if (item.state == "settled" && !item.done)
				{
					Settle(item);
				}
			}
			if (SameSteam(item.recipient, item.recipientSteam, vsRow))
			{
				item.recipient = from;
				if (item.state == "picked")
				{
					Deliver(item);
				}
			}
		}
	}

	private static string HandOverRefusal(VsParcel p, MsgVsParcelHandOver m)
	{
		List<VsParcelItem> list = m.items ?? new List<VsParcelItem>();
		if (list.Count < 1 || list.Count > MaxItems)
		{
			return "a parcel takes 1 to " + MaxItems + " items";
		}
		foreach (VsParcelItem item in list)
		{
			if (item == null || item.item == null)
			{
				return "an item did not travel";
			}
			if (item.value <= 0 || item.price < MinPrice || item.price > MaxPrice)
			{
				return "the asking price of " + (item?.name ?? "an item") + " must be " + MinPrice + " to " + MaxPrice;
			}
		}
		int num = Fee(list.Sum((VsParcelItem i) => i.price));
		if (m.fee != num)
		{
			return "the fee is " + num;
		}
		if (Versus.Ended)
		{
			return "the run is over";
		}
		return null;
	}

	private static void ServerHandOver(int from, JToken d)
	{
		EnsureRun();
		MsgVsParcelHandOver m = Wire.To<MsgVsParcelHandOver>(d);
		if (m == null)
		{
			return;
		}
		VsParcel vsParcel = parcels.FirstOrDefault((VsParcel p) => p.id == m.id);
		VsRow row = Versus.Row(from);
		string text = null;
		if (vsParcel == null)
		{
			text = "no such parcel";
		}
		else if (!SameSteam(vsParcel.sender, vsParcel.senderSteam, row))
		{
			text = "that is not your parcel";
		}
		else if (vsParcel.state != "hired")
		{
			text = "the courier has gone";
		}
		if (m.cancel)
		{
			if (text == null)
			{
				vsParcel.state = "cancelled";
				SaveHost();
				Log.Info("versus: " + vsParcel.senderName + " called off parcel " + vsParcel.id + " to " + vsParcel.recipientName);
			}
			return;
		}
		text = text ?? HandOverRefusal(vsParcel, m);
		if (text != null)
		{
			Log.Info("versus: " + Net.PlayerName(from) + " may not hand over parcel " + m.id + ": " + text + "; the goods and the fee go back");
			Versus.ToPlayer(from, KTaken, new MsgVsParcelTaken
			{
				id = m.id,
				ok = false,
				why = text,
				fee = m.fee,
				recipientName = vsParcel?.recipientName ?? "",
				items = m.items ?? new List<VsParcelItem>()
			});
			return;
		}
		vsParcel.sender = from;
		vsParcel.state = "picked";
		vsParcel.items = m.items;
		vsParcel.fee = m.fee;
		HostPicked++;
		SaveHost();
		Log.Info("versus: the courier took parcel " + vsParcel.id + " from " + vsParcel.senderName + " for " + vsParcel.recipientName + ": " + string.Join(", ", vsParcel.items.Select((VsParcelItem i) => i.name + " at " + i.price + ((i.heat >= 0) ? (" hot " + i.heat) : ""))) + "; fee " + vsParcel.fee);
		Versus.ToPlayer(from, KTaken, new MsgVsParcelTaken
		{
			id = vsParcel.id,
			ok = true,
			fee = vsParcel.fee,
			recipientName = vsParcel.recipientName,
			items = new List<VsParcelItem>()
		});
		Deliver(vsParcel);
	}

	private static void ServerResult(int from, JToken d)
	{
		EnsureRun();
		MsgVsParcelResult m = Wire.To<MsgVsParcelResult>(d);
		if (m == null)
		{
			return;
		}
		VsParcel vsParcel = parcels.FirstOrDefault((VsParcel p) => p.id == m.id);
		if (vsParcel == null || vsParcel.state != "picked" || !SameSteam(vsParcel.recipient, vsParcel.recipientSteam, Versus.Row(from)))
		{
			Log.Info("versus: a parcel result from " + Net.PlayerName(from) + " for " + m.id + " is not for a parcel under way; ignored");
			return;
		}
		vsParcel.sold = (m.bought ?? new List<int>()).Where((int i) => i >= 0 && i < vsParcel.items.Count).Distinct().OrderBy((int i) => i).ToList();
		Dictionary<int, int> charged = m.paid ?? new Dictionary<int, int>();
		vsParcel.paid = vsParcel.sold.Sum((int i) => (charged.TryGetValue(i, out var value) && value >= 0) ? Math.Min(value, vsParcel.items[i].price) : vsParcel.items[i].price);
		vsParcel.state = "settled";
		HostSettled++;
		SaveHost();
		Log.Info("versus: " + vsParcel.recipientName + " bought " + vsParcel.sold.Count + " of " + vsParcel.items.Count + " from parcel " + vsParcel.id + " for " + vsParcel.paid + "; " + vsParcel.senderName + " is paid that, the rest goes back");
		Settle(vsParcel);
	}

	// ---- This copy: its own record

	private static string HereFile => (Versus.RunFolder != null) ? (Versus.RunFolder + "/parcels-here.json") : null;

	private static VsParcelHere Here
	{
		get
		{
			if (loadedFor != Versus.FolderKey)
			{
				loadedFor = Versus.FolderKey;
				here = new VsParcelHere();
				try
				{
					if (HereFile != null && File.Exists(HereFile))
					{
						here = JObject.Parse(File.ReadAllText(HereFile)).ToObject<VsParcelHere>(Wire.Serializer) ?? new VsParcelHere();
					}
				}
				catch (Exception ex)
				{
					Log.Warn("versus: our parcels could not be read: " + ex.Message);
				}
			}
			return here;
		}
	}

	private static void SaveHere()
	{
		try
		{
			if (here.seen.Count > 128)
			{
				here.seen.RemoveRange(0, here.seen.Count - 128);
			}
			if (HereFile != null)
			{
				File.WriteAllText(HereFile, JObject.FromObject(here, Wire.Serializer).ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: our parcels could not be kept: " + ex.Message);
		}
	}

	internal static IReadOnlyList<MsgVsParcelPickup> Pickups => Here.pickups;

	internal static IReadOnlyList<MsgVsParcelDeliver> Incoming => Here.incoming;

	/// Goods of this copy's parcels waiting for its next opening.
	internal static int Returning => Here.settles.Where((MsgVsParcelSettle s) => !s.returned).Sum((MsgVsParcelSettle s) => s.back.Count);

	// ---- Sender: the courier who takes the parcel

	private static void ClientPickup(JToken d)
	{
		EnsureRun();
		MsgVsParcelPickup m = Wire.To<MsgVsParcelPickup>(d);
		if (m == null || Here.seen.Contains("pick:" + m.id) || Here.pickups.Any((MsgVsParcelPickup p) => p.id == m.id))
		{
			return;
		}
		Here.pickups.Add(m);
		SaveHere();
		PlayerStore store = Game.Store;
		bool flag = store != null && store.storeState == PlayerStore.StoreState.OPEN;
		Log.Info("versus: a courier comes for our parcel " + m.id + " to " + m.recipientName + (flag ? " now" : " at our next opening"));
		ProbablyTogether.UI.Notices.Show(flag ? Lang.Trf("A courier is on the way for your goods to {0}. Put them on your counter.", Who(m.recipientName)) : Lang.Trf("A courier comes for your goods to {0} when you open. Have them on your counter.", Who(m.recipientName)), "versus");
		if (flag)
		{
			QueueAll(store, couriers: false);
		}
	}

	private static StoreClient Person(string identifier)
	{
		StoreClient storeClient = new StoreClient();
		storeClient.identifier = identifier;
		storeClient.displayName = Lang.Tr("Courier");
		try
		{
			storeClient.spriteName = SpriteDict.GetRandomMerchantSpriteName() ?? "";
		}
		catch (Exception ex)
		{
			Log.Warn("versus: no look for the parcel courier (" + ex.Message + ")");
			storeClient.spriteName = "";
		}
		storeClient.nonShootable = true;
		storeClient.arrestable = false;
		storeClient.dismissable = true;
		storeClient.CanReturn = false;
		return storeClient;
	}

	private static StoreClient MakePickup(MsgVsParcelPickup p)
	{
		StoreClient c = Person(PickupId);
		c.clientIntent = StoreClient.ClientIntent.DIALOGUE;
		Visit visit = new Visit
		{
			Id = p.id,
			Pickup = true,
			Other = p.recipientName
		};
		visits.Remove(c);
		visits.Add(c, visit);
		string displayName = c.displayName;
		Dialogue dialogue = c.mainDialogue.SetText(displayName, Lang.Tr("Parcel service, the Back Channel sent me.")).NextDialogue().SetText(displayName, Lang.Trf("I've got a run to {0}'s shop with room for your goods.", Who(p.recipientName)))
			.NextDialogue()
			.SetText(displayName, Lang.Trf("I take up to {0} pieces off your counter, each at your asking price.", MaxItems.ToString(CultureInfo.InvariantCulture)))
			.NextDialogue()
			.SetText(displayName, Lang.Trf("My cut is {0}% of the asking total, {1} credits at least, paid up front.", FeePercent.ToString(CultureInfo.InvariantCulture), MinFee.ToString(CultureInfo.InvariantCulture)))
			.NextDialogue()
			.SetText(displayName, Lang.Tr("Whatever they don't take, I bring back the day after."))
			.NextDialogue()
			.SetText(displayName, Lang.Tr("Put the goods on your counter and tell me when."));
		Choices(c, visit, dialogue);
		c.OnDismiss = delegate
		{
			PickupLeft(c);
		};
		return c;
	}

	/// The courier waits on this line for the player: the goods on the counter go in the window, or he is sent away.
	/// The trade tablet opens with the line. Each call makes new answers, as a line's end action runs only once.
	private static Dialogue Choices(StoreClient c, Visit visit, Dialogue line)
	{
		string name = c.displayName;
		line.SetStartAction(delegate
		{
			visit.Question = line;
			NegociationUIManager.Instance?.OpenUI();
		});
		Dialogue these = new Dialogue();
		these.SetText("PLAYER", Lang.Tr("These are the items."));
		Dialogue never = new Dialogue();
		never.SetText("PLAYER", Lang.Tr("Never mind."));
		line.AddChoice(DirectoryMaster.Item("$"), "", "", these, delegate
		{
			if (CounterGoods().Count == 0 && TradeArea().Count > 0)
			{
				Choices(c, visit, these.NextDialogue().SetText(name, Lang.Tr("I can't carry any of that. Your tablet shows what I'll take.")));
			}
			else if (CounterGoods().Count == 0 && FrontGoods().Count > 0)
			{
				Choices(c, visit, these.NextDialogue().SetText(name, Lang.Tr("Lay them out for me like you would for a customer, so I can look them over.")));
			}
			else if (CounterGoods().Count == 0)
			{
				EmptyCalls++;
				EmptyLines = Lang.Tr("What? Why'd you call if you have nothing to deliver?") + " | " + Lang.Tr("Don't waste my time again.");
				Log.Info("versus: nothing on our counter can go in parcel " + visit.Id + "; the courier leaves without it, no fee");
				these.NextDialogue().SetText(name, Lang.Tr("What? Why'd you call if you have nothing to deliver?")).NextDialogue()
					.SetText(name, Lang.Tr("Don't waste my time again."))
					.SetEndAction(delegate
					{
						Decline(visit.Id);
					});
			}
			else
			{
				these.NextDialogue().SetText(name, Lang.Tr("Let's see what you've got.")).SetEndAction(delegate
				{
					OpenPickup(c);
				});
			}
		}).AddChoice(DirectoryMaster.Item("$"), "", "", never, delegate
		{
			never.NextDialogue().SetText(name, Lang.Tr("Suit yourself.")).SetEndAction(delegate
			{
				Decline(visit.Id);
			});
		});
		return line;
	}

	private static void OpenPickup(StoreClient c)
	{
		if (!visits.TryGetValue(c, out var value) || value.Done)
		{
			return;
		}
		value.Question = null;
		CloseTablet();
		ProbablyTogether.UI.VersusParcelWindow.Open(value.Id, value.Other);
		if (!ProbablyTogether.UI.VersusParcelWindow.IsOpen && DialogUIManager.Instance?.currentDialog == null)
		{
			AskAgain(value.Id);
		}
	}

	/// The parcel window closed unsent: the courier at the counter asks again, and the player can change the goods.
	internal static void AskAgain(string id)
	{
		StoreClient storeClient = AtCounter(id);
		DialogUIManager instance = DialogUIManager.Instance;
		if (storeClient == null || instance == null || !visits.TryGetValue(storeClient, out var value) || value.Done)
		{
			return;
		}
		Log.Info("versus: the courier for parcel " + id + " waits at our counter for the goods");
		Dialogue dialogue = new Dialogue();
		dialogue.SetText(storeClient.displayName, Lang.Tr("Take your time, I'll wait right here."));
		instance.StartDialogue(Choices(storeClient, value, dialogue), forcedStart: true);
	}

	/// The courier at this copy's counter for a parcel, or null.
	internal static StoreClient AtCounter(string id)
	{
		StoreClient storeClient = Game.Store?.currentClientInstance?.GetClientBlueprint();
		if (storeClient != null && visits.TryGetValue(storeClient, out var value) && value.Id == id)
		{
			return storeClient;
		}
		return null;
	}

	/// True while the trade tablet draws the pickup courier.
	internal static bool TabletDrawing;

	/// The pickup courier who waits at this copy's counter for the goods, or null.
	internal static StoreClient Asking()
	{
		StoreClient storeClient = Net.Versus ? Game.Store?.currentClientInstance?.GetClientBlueprint() : null;
		if (storeClient != null && storeClient.identifier == PickupId && visits.TryGetValue(storeClient, out var value) && !value.Done && value.Question != null)
		{
			return storeClient;
		}
		return null;
	}

	/// The tablet's button: the same as telling the courier these are the items.
	internal static void TabletSend()
	{
		StoreClient storeClient = Asking();
		DialogUIManager instance = DialogUIManager.Instance;
		if (storeClient == null || instance == null || NegociationUIManager.IsTradeLocked() || CounterGoods().Count == 0 || !visits.TryGetValue(storeClient, out var value))
		{
			return;
		}
		if (instance.currentDialog == value.Question && !DialogueSystem.Counter.LineUnfinished)
		{
			instance.SelectChoice(ChoiceTheseItems);
		}
		else if (instance.currentDialog == value.Question || instance.currentDialog == null)
		{
			instance.InterruptDialog();
			OpenPickup(storeClient);
		}
	}

	private static void CloseTablet()
	{
		NegociationUIManager.Instance?.CloseUI();
	}

	/// This copy's goods a parcel may take, from where a customer looks at goods for sale.
	internal static List<GameItem> CounterGoods()
	{
		return TradeArea().Where((GameItem i) => !ItemPinHelper.IsPinned(i) && GoodsRefusal(i) == null).ToList();
	}

	/// What this copy owns where a customer looks at goods for sale.
	private static List<GameItem> TradeArea()
	{
		return Owned(EmporiumEntry.Instance?.backInvinvElement);
	}

	/// Goods a parcel may take that lie on the rest of the counter.
	internal static List<GameItem> FrontGoods()
	{
		return Owned(EmporiumEntry.Instance?.frontInvinvElement).Where((GameItem i) => !ItemPinHelper.IsPinned(i) && GoodsRefusal(i) == null).ToList();
	}

	private static List<GameItem> Owned(GameGridInventory inventory)
	{
		return inventory?.childItems?.Where((GameItem i) => i != null && GeneralHelper.IsItemOwned(i)).ToList() ?? new List<GameItem>();
	}

	/// Goods with the same key are the same to a buyer: kind, labels, true qualities, contents, heat and value. Serial
	/// numbers and temperatures do not count, and a sealed crate does not tell what is in it.
	internal static string KindKey(GameItem item)
	{
		StringBuilder stringBuilder = new StringBuilder();
		bool sealedCrate = SealedCrate(item);
		stringBuilder.Append(ValueOf(item)).Append('|').Append(StolenHelper.IsStolenItem(item) ? StolenHelper.GetFoundChance(item) : (-1));
		foreach (GameItem gameItem in sealedCrate ? new List<GameItem> { item } : Machines.Subtree(item).OrderBy((GameItem i) => i.identifier, StringComparer.Ordinal).ToList())
		{
			stringBuilder.Append("\n#").Append(gameItem.identifier).Append('|').Append(gameItem.GetDisplayName()).Append('|').Append(gameItem.unitCount);
			foreach (ItemFeature f in gameItem.itemFeatures.Where((ItemFeature x) => x.featureType != ItemFeature.FeatureType.Event).OrderBy((ItemFeature x) => x.category + "/" + x.identifier, StringComparer.Ordinal))
			{
				stringBuilder.Append("\n~").Append(f.category).Append('|').Append(f.identifier).Append('|').Append(f.GetBaseFakeDisplay()).Append('|').Append(f.GetBaseRealDisplay()).Append('|').Append(f.GetFakeValueModifier()).Append('|').Append(f.GetActualValueModifier()).Append('|').Append(f.customIntValue1).Append('|').Append(f.IsExposed()).Append('|').Append(f.isDisabled);
			}
			Dictionary<string, TagState> dictionary = sealedCrate ? null : gameItem.state?.dict;
			if (dictionary == null)
			{
				continue;
			}
			foreach (string item2 in dictionary.Keys.Where((string k) => !Machines.Volatile(k) && (!k.Contains("SERIAL") || k.StartsWith("ISSUE_", StringComparison.Ordinal))).OrderBy((string k) => k, StringComparer.Ordinal))
			{
				TagState tagState = dictionary[item2];
				if (tagState != null && tagState.valueEnabled)
				{
					stringBuilder.Append("\n.").Append(item2).Append('|').Append(tagState.valueInt).Append('|').Append(tagState.valueLong).Append('|').Append(tagState.valueBool).Append('|').Append(Math.Round(tagState.valueFloat, 2).ToString(CultureInfo.InvariantCulture)).Append('|').Append(Math.Round(tagState.valueDouble, 2).ToString(CultureInfo.InvariantCulture)).Append('|').Append(tagState.valueString);
				}
			}
		}
		return stringBuilder.ToString();
	}

	/// Why a parcel may not take this item, or null: no machines, documents or containers, as requests, but a
	/// crate still sealed goes, with what is in it.
	internal static string GoodsRefusal(GameItem item)
	{
		// The item itself, not an empty one of its kind: a bottle is worth its water.
		if (!SealedCrate(item) && VersusRequests.Disallowed(item) != null)
		{
			return Lang.Tr("The courier takes no machines, documents or containers, except crates still sealed.");
		}
		if (ValueOf(item) <= 0)
		{
			return Lang.Tr("It has no value to ask for.");
		}
		return null;
	}

	/// The game's locked supply crates; an opened one is a plain container.
	private static bool SealedCrate(GameItem item)
	{
		return item.IsTag("SUPPLY_CRATE") && LockHelper.IsCurrentlyLocked(item) && !item.IsTag("IMPORTANT_TAG");
	}

	/// The courier takes the goods at the asking prices and the fee is paid; null when the parcel went to the host.
	internal static string HandOver(string id, List<KeyValuePair<GameItem, int>> picks)
	{
		EnsureRun();
		PlayerStore store = Game.Store;
		MsgVsParcelPickup pickup = Here.pickups.FirstOrDefault((MsgVsParcelPickup p) => p.id == id);
		string text = null;
		List<GameItem> list = CounterGoods();
		if (store == null || pickup == null)
		{
			text = Lang.Tr("The courier has gone.");
		}
		else if (picks == null || picks.Count < 1 || picks.Count > MaxItems)
		{
			text = Lang.Trf("Pick 1 to {0} pieces from your counter.", MaxItems.ToString(CultureInfo.InvariantCulture));
		}
		else if (Versus.Ended)
		{
			text = Lang.Tr("The run is over.");
		}
		else
		{
			foreach (KeyValuePair<GameItem, int> pick in picks)
			{
				if (pick.Key == null || !list.Contains(pick.Key))
				{
					text = Lang.Tr("Only goods on your counter can go.");
					break;
				}
				if (pick.Value < MinPrice || pick.Value > MaxPrice)
				{
					text = Lang.Trf("The asking price of {0} must be {1} to {2}.", pick.Key.GetDisplayName(), MinPrice.ToString(CultureInfo.InvariantCulture), MaxPrice.ToString(CultureInfo.InvariantCulture));
					break;
				}
			}
		}
		int num2 = (text == null) ? Fee(picks.Sum((KeyValuePair<GameItem, int> p) => p.Value)) : 0;
		if (text == null && store.playerCash < num2)
		{
			text = Lang.Trf("The courier's cut is {0}; you have {1}.", Credits(num2), Credits(store.playerCash));
		}
		List<VsParcelItem> list2 = new List<VsParcelItem>();
		if (text == null)
		{
			foreach (KeyValuePair<GameItem, int> pick2 in picks)
			{
				GameItem key = pick2.Key;
				// Its market price changes are this shop's; the rival's game adds its own.
				key.RemoveFeatureRelatedToEvent();
				Subtree subtree = Items.Encode(key);
				if (subtree == null)
				{
					text = Lang.Trf("{0} could not be packed for the trip.", key.GetDisplayName());
					break;
				}
				list2.Add(new VsParcelItem
				{
					item = subtree,
					id = key.identifier,
					name = key.GetDisplayName(),
					value = ValueOf(key),
					heat = StolenHelper.IsStolenItem(key) ? StolenHelper.GetFoundChance(key) : (-1),
					price = pick2.Value
				});
			}
		}
		if (text != null)
		{
			LastParcel = text;
			Log.Info("versus: handing over parcel " + id + " stopped: " + text);
			return text;
		}
		foreach (KeyValuePair<GameItem, int> pick3 in picks)
		{
			pick3.Key.CloseContentWindow(true);
			pick3.Key.Destroy();
		}
		store.playerCash -= num2;
		Here.pickups.Remove(pickup);
		Here.seen.Add("pick:" + id);
		SaveHere();
		LastParcel = "handed over " + list2.Count + " to " + pickup.recipientName;
		Log.Info("versus: the courier takes parcel " + id + " to " + pickup.recipientName + ": " + string.Join(", ", list2.Select((VsParcelItem i) => i.name + " (worth " + i.value + ") at " + i.price + ((i.heat >= 0) ? (" hot " + i.heat) : ""))) + "; fee " + num2 + ", cash now " + store.playerCash);
		Versus.ToHost(KHandOver, new MsgVsParcelHandOver
		{
			id = id,
			fee = num2,
			items = list2
		});
		Leave(id);
		return null;
	}

	/// The courier leaves without a parcel; the rival may be sent one again today.
	internal static void Decline(string id)
	{
		MsgVsParcelPickup pickup = Here.pickups.FirstOrDefault((MsgVsParcelPickup p) => p.id == id);
		if (pickup == null)
		{
			return;
		}
		Here.pickups.Remove(pickup);
		Here.seen.Add("pick:" + id);
		SaveHere();
		myDay.Remove(pickup.recipient);
		Declined++;
		LastParcel = "declined " + id;
		Log.Info("versus: we sent the courier for parcel " + id + " to " + pickup.recipientName + " away empty-handed");
		ProbablyTogether.UI.Notices.Show(Lang.Trf("The courier left without a parcel for {0}. Call the Back Channel again when your goods are ready.", Who(pickup.recipientName)), "versus");
		Versus.ToHost(KHandOver, new MsgVsParcelHandOver
		{
			id = id,
			cancel = true
		});
		Leave(id);
	}

	/// The courier of this parcel goes, if still at the counter and not already leaving.
	private static void Leave(string id)
	{
		StoreClient storeClient = AtCounter(id);
		live.Remove(id);
		if (storeClient != null && visits.TryGetValue(storeClient, out var value) && !value.Done)
		{
			value.Done = true;
			CloseTablet();
			Game.Store.DismissCurrentClient(callNextWhenPossible: false);
		}
	}

	private static void PickupLeft(StoreClient c)
	{
		if (!visits.TryGetValue(c, out var value) || value.Done)
		{
			return;
		}
		value.Done = true;
		live.Remove(value.Id);
		CloseTablet();
		ProbablyTogether.UI.VersusParcelWindow.Close();
		Decline(value.Id);
	}

	private static void ClientTaken(JToken d)
	{
		MsgVsParcelTaken m = Wire.To<MsgVsParcelTaken>(d);
		if (m == null || Here.seen.Contains("taken:" + m.id))
		{
			return;
		}
		Here.seen.Add("taken:" + m.id);
		SaveHere();
		if (m.ok)
		{
			ParcelsPickedUp++;
			FeesPaid += m.fee;
			LastParcel = "picked up " + m.id;
			Log.Info("versus: the host has our parcel " + m.id + " for " + m.recipientName + "; fee " + m.fee + " paid");
			ProbablyTogether.UI.Notices.Show(Lang.Trf("The courier left with your parcel for {0}. They see it at their next opening.", Who(m.recipientName)), "versus");
			return;
		}
		PlayerStore store = Game.Store;
		if (store != null)
		{
			store.playerCash += Math.Max(0, m.fee);
			foreach (VsParcelItem item in m.items ?? new List<VsParcelItem>())
			{
				PutOnCounter(store, item, owned: true);
			}
		}
		LastParcel = m.why;
		Log.Info("versus: the host refused our parcel " + m.id + " (" + m.why + "); the fee of " + m.fee + " and " + (m.items?.Count ?? 0) + " item(s) are back");
		ProbablyTogether.UI.Notices.Show(Lang.Trf("The parcel could not go: {0}. Your goods are back on your counter and the fee is returned.", m.why), "versus");
	}

	// ---- Recipient: the courier who sells the parcel

	private static void ClientDeliver(JToken d)
	{
		EnsureRun();
		MsgVsParcelDeliver m = Wire.To<MsgVsParcelDeliver>(d);
		if (m == null || Here.seen.Contains("in:" + m.id) || Here.incoming.Any((MsgVsParcelDeliver p) => p.id == m.id))
		{
			return;
		}
		m.queuedDay = 0;
		Here.incoming.Add(m);
		Here.seen.Add("in:" + m.id);
		SaveHere();
		Log.Info("versus: " + m.from + " sends us parcel " + m.id + " (" + m.items.Count + " item(s)); its courier comes at our next opening");
		ProbablyTogether.UI.Notices.Show(Lang.Trf("{0} sent you a parcel. Its courier comes at your next opening.", Who(m.from)), "versus");
	}

	private static StoreClient MakeCourier(MsgVsParcelDeliver p)
	{
		StoreClient c = Person(CourierId);
		c.clientIntent = StoreClient.ClientIntent.SELL;
		c.isBargainAvailable = false;
		c.isOfferWholesale = false;
		visits.Remove(c);
		visits.Add(c, new Visit
		{
			Id = p.id,
			Other = p.from,
			Parcel = p
		});
		string displayName = c.displayName;
		c.mainDialogue.SetText(displayName, Lang.Trf("Parcel service, sent over from {0}'s shop.", Who(p.from))).NextDialogue().SetText(displayName, Lang.Tr("Their asking price is on every piece, no haggling."))
			.NextDialogue()
			.SetText(displayName, Lang.Tr("Take what you want, and the rest goes back to them tomorrow."))
			.SetEndAction(delegate
			{
				Unpack(c);
			});
		c.onItemSold = delegate(GameItem item, int cost)
		{
			Bought(c, item, cost);
		};
		c.OnDismiss = delegate
		{
			CourierLeft(c);
		};
		c.AddBasicDialog();
		c.CompleteClientCreation();
		return c;
	}

	/// The courier's goods on this copy's counter, not owned, at their asking prices.
	internal static void Unpack(StoreClient c)
	{
		PlayerStore store = Game.Store;
		if (store == null || !visits.TryGetValue(c, out var value) || value.Unpacked || value.Done)
		{
			return;
		}
		value.Unpacked = true;
		for (int i = 0; i < value.Parcel.items.Count; i++)
		{
			long playerCash = store.playerCash;
			GameItem gameItem = PutOnCounter(store, value.Parcel.items[i], owned: false, unknown: true);
			if (gameItem != null && GeneralHelper.IsItemOwned(gameItem))
			{
				// Gambling Addiction buys lottery tickets as they land, at the game's own price.
				int num = (int)Math.Max(0L, Math.Min(100000L, playerCash - store.playerCash));
				value.Bought.Add(i);
				value.Paid[i] = num;
				ItemsBought++;
				SpentOnParcels += num;
				LastParcel = "bought " + gameItem.identifier + " for " + num;
				Log.Info("versus: our game bought " + gameItem.GetDisplayName() + " from " + value.Other + "'s parcel as it landed, for " + num);
			}
			else if (gameItem != null)
			{
				value.Places[gameItem] = i;
				prices[gameItem] = value.Parcel.items[i].price;
			}
		}
		ParcelsDelivered++;
		LastParcel = "offered " + value.Id;
		Log.Info("versus: the courier offers " + value.Places.Count + " of " + value.Parcel.items.Count + " item(s) of " + value.Other + "'s parcel " + value.Id + ": " + string.Join(", ", value.Parcel.items.Select((VsParcelItem it) => it.name + " at " + it.price)));
	}

	private static void Bought(StoreClient c, GameItem item, int cost)
	{
		if (item == null || !visits.TryGetValue(c, out var value) || !value.Places.TryGetValue(item, out var place) || value.Bought.Contains(place))
		{
			return;
		}
		value.Bought.Add(place);
		prices.Remove(item);
		ItemsBought++;
		SpentOnParcels += cost;
		LastParcel = "bought " + item.identifier + " for " + cost;
		Log.Info("versus: we bought " + item.GetDisplayName() + " from " + value.Other + "'s parcel for " + cost);
	}

	private static void CourierLeft(StoreClient c)
	{
		if (!visits.TryGetValue(c, out var value) || value.Done)
		{
			return;
		}
		value.Done = true;
		foreach (GameItem key in value.Places.Keys)
		{
			prices.Remove(key);
		}
		live.Remove(value.Id);
		Finish(value.Parcel, value.Bought, value.Paid);
	}

	/// Tells the host what was bought from a parcel; the rest goes back to its sender.
	private static void Finish(MsgVsParcelDeliver p, List<int> bought, Dictionary<int, int> paid = null)
	{
		Here.incoming.RemoveAll((MsgVsParcelDeliver x) => x.id == p.id);
		if (bought.Count > 0)
		{
			CheckLoad();
			VsParcelBuy vsParcelBuy = new VsParcelBuy
			{
				id = p.id,
				from = p.from
			};
			foreach (int i in bought.Where((int j) => j >= 0 && j < p.items.Count).Distinct())
			{
				int price = p.items[i].price;
				vsParcelBuy.items.Add(p.items[i]);
				vsParcelBuy.paid += (paid != null && paid.TryGetValue(i, out int value) && value >= 0) ? Math.Min(value, price) : price;
			}
			Here.bought.Add(vsParcelBuy);
		}
		SaveHere();
		int num = p.items.Count - bought.Count;
		LastParcel = "settled " + p.id + ": bought " + bought.Count;
		Log.Info("versus: we took " + bought.Count + " of " + p.items.Count + " from " + p.from + "'s parcel " + p.id + "; " + num + " go back");
		if (num > 0)
		{
			ProbablyTogether.UI.Notices.Show(Lang.Trf("The courier takes the rest of {0}'s parcel back to them.", Who(p.from)), "versus");
		}
		Versus.ToHost(KResult, new MsgVsParcelResult
		{
			id = p.id,
			bought = bought.ToList(),
			paid = ((paid != null) ? new Dictionary<int, int>(paid) : new Dictionary<int, int>())
		});
	}

	/// The asking price of a parcel item on this copy's counter, while it is not bought.
	/// Whether this is what the delivery courier at this copy's counter has for sale.
	internal static bool CourierSells(GameItem item)
	{
		return Net.Versus && item != null && Game.Store?.currentClientInstance?.GetClientBlueprint()?.identifier == CourierId && !GeneralHelper.IsItemOwned(item);
	}

	/// What the courier says when the player catches a wrong label, in place of a seller's lines.
	internal static void MiddlemanLines(Dialogue dialogue)
	{
		string text = Lang.Tr("Oh, looks like that one's mislabeled.");
		string text2 = Lang.Tr("I only make the delivery, so the price stays as it is. Take it or leave it.");
		List<Dialogue> list = new List<Dialogue>();
		for (Dialogue d = dialogue; d != null; d = d.nextDialogue)
		{
			if (d.title == "CLIENT")
			{
				list.Add(d);
			}
		}
		for (int i = 0; i < list.Count; i++)
		{
			list[i].SetText("CLIENT", (list.Count == 1) ? (text + " " + text2) : ((i == 0) ? text : text2));
		}
	}

	internal static bool AskingPrice(GameItem item, out int price)
	{
		if (prices.TryGetValue(item, out price) && !GeneralHelper.IsItemOwned(item))
		{
			return true;
		}
		price = 0;
		return false;
	}

	// ---- Sender: what comes back

	private static void ClientSettle(JToken d)
	{
		EnsureRun();
		MsgVsParcelSettle m = Wire.To<MsgVsParcelSettle>(d);
		if (m == null || Here.seen.Contains("settle:" + m.id))
		{
			return;
		}
		Here.seen.Add("settle:" + m.id);
		m.day = Today;
		m.credited = false;
		m.returned = m.back == null || m.back.Count == 0;
		m.back = m.back ?? new List<VsParcelItem>();
		m.sold = m.sold ?? new List<string>();
		Here.settles.Add(m);
		ItemsSold += m.sold.Count;
		SaveHere();
		Log.Info("versus: " + m.recipientName + " bought " + m.sold.Count + " from our parcel " + m.id + " for " + m.paid + "; " + m.back.Count + " come back at our first opening after today");
		ProbablyTogether.UI.Notices.Show((m.sold.Count == 0) ? Lang.Trf("{0} bought nothing from your parcel. The courier brings it all back tomorrow.", Who(m.recipientName)) : ((m.back.Count == 0) ? Lang.Trf("{0} bought your whole parcel for {1}.", Who(m.recipientName), Credits(m.paid)) : Lang.Trf("{0} bought {1} from your parcel for {2}. The rest comes back to your counter tomorrow.", Who(m.recipientName), string.Join(", ", m.sold), Credits(m.paid))), "versus");
		Credit();
	}

	/// The money for this copy's parcels goes in the till as soon as the shop is up.
	private static void Credit()
	{
		PlayerStore store = Game.Store;
		if (store == null || !Game.ShopLoaded)
		{
			return;
		}
		CheckLoad();
		bool flag = false;
		foreach (MsgVsParcelSettle item in Here.settles.Where((MsgVsParcelSettle s) => !s.credited))
		{
			item.credited = true;
			Here.unsaved.Add("credit:" + item.id);
			store.playerCash += item.paid;
			PaidIn += item.paid;
			flag = true;
			Log.Info("versus: " + item.paid + " for our parcel " + item.id + " is in the till; cash now " + store.playerCash);
		}
		if (flag)
		{
			DropSettled();
			SaveHere();
		}
	}

	/// Settles credited and returned in a save of the game are done with.
	private static void DropSettled()
	{
		Here.settles.RemoveAll((MsgVsParcelSettle s) => s.credited && s.returned && !Here.unsaved.Contains("credit:" + s.id) && !Here.unsaved.Contains("return:" + s.id));
	}

	/// The goods of a parcel come back at the first opening on a later day than the settlement.
	private static void ReturnGoods(PlayerStore ps)
	{
		CheckLoad();
		bool flag = false;
		int today = Today;
		foreach (MsgVsParcelSettle item in Here.settles.Where((MsgVsParcelSettle s) => !s.returned && s.day < today).ToList())
		{
			item.returned = true;
			Here.unsaved.Add("return:" + item.id);
			flag = true;
			foreach (VsParcelItem item2 in item.back)
			{
				PutOnCounter(ps, item2, owned: true);
				ItemsReturned++;
			}
			Note(Lang.Tr("Parcel service"), (item.sold.Count == 0) ? Lang.Trf("{0} took nothing. Everything is back on your counter.", Who(item.recipientName)) : Lang.Trf("{0} took {1} for {2} credits. The rest is back on your counter.", Who(item.recipientName), string.Join(", ", item.sold), Credits(item.paid)));
			LastParcel = "returned " + item.back.Count + " of " + item.id;
			Log.Info("versus: " + item.back.Count + " item(s) of our parcel " + item.id + " are back on our counter");
		}
		if (flag)
		{
			DropSettled();
			SaveHere();
		}
	}

	/// What a load took away of this copy's purchases from couriers is back on its counter at the opening, paid for again
	/// (the save loaded holds the cash from before the purchase).
	private static void Rebuy(PlayerStore ps)
	{
		CheckLoad();
		if (Here.rebuy.Count == 0)
		{
			return;
		}
		foreach (VsParcelBuy item in Here.rebuy.ToList())
		{
			ps.playerCash -= item.paid;
			foreach (VsParcelItem item2 in item.items)
			{
				PutOnCounter(ps, item2, owned: true, unknown: true);
			}
			Here.rebuy.Remove(item);
			Here.bought.Add(item);
			Log.Info("versus: the " + item.items.Count + " item(s) we bought from " + item.from + "'s parcel " + item.id + " are back on our counter, paid " + item.paid + " again; cash now " + ps.playerCash);
		}
		SaveHere();
	}

	// ---- The game's save holds what was placed

	private static readonly List<string> committingKeys = new List<string>();

	private static readonly List<VsParcelBuy> committingBuys = new List<VsParcelBuy>();

	private static int hereLoads;

	/// After a game load: settles and purchases placed since the last save are not in the save loaded, so they wait again.
	private static void CheckLoad()
	{
		if (hereLoads == VersusUnsaved.Loads)
		{
			return;
		}
		hereLoads = VersusUnsaved.Loads;
		if (Here.unsaved.Count == 0 && Here.bought.Count == 0)
		{
			return;
		}
		foreach (string item in Here.unsaved)
		{
			string id = item.Substring(item.IndexOf(':') + 1);
			MsgVsParcelSettle s = Here.settles.FirstOrDefault((MsgVsParcelSettle x) => x.id == id);
			if (s != null && item.StartsWith("credit:", StringComparison.Ordinal))
			{
				s.credited = false;
			}
			else if (s != null)
			{
				s.returned = false;
			}
		}
		Log.Info("versus: the game loaded a save from before " + Here.unsaved.Count + " parcel settle(s) and " + Here.bought.Count + " purchase(s) were saved (" + string.Join(", ", Here.unsaved.Concat(Here.bought.Select((VsParcelBuy b) => "bought:" + b.id))) + "); they come again");
		Here.unsaved.Clear();
		Here.rebuy.AddRange(Here.bought);
		Here.bought.Clear();
		SaveHere();
	}

	internal static void SaveStarting()
	{
		CheckLoad();
		if (Here.unsaved.Count == 0 && Here.bought.Count == 0)
		{
			return;
		}
		committingKeys.AddRange(Here.unsaved);
		committingBuys.AddRange(Here.bought);
		Here.unsaved.Clear();
		Here.bought.Clear();
		DropSettled();
		SaveHere();
		Log.Info("versus: the game's save holds " + committingKeys.Count + " parcel settle(s) and " + committingBuys.Count + " purchase(s); they are delivered");
	}

	internal static void SaveFailed()
	{
		if (committingKeys.Count == 0 && committingBuys.Count == 0)
		{
			return;
		}
		Log.Warn("versus: the game's save failed; " + committingKeys.Count + " parcel settle(s) and " + committingBuys.Count + " purchase(s) stay unsaved");
		Here.unsaved.AddRange(committingKeys);
		Here.bought.AddRange(committingBuys);
		committingKeys.Clear();
		committingBuys.Clear();
		SaveHere();
	}

	internal static void SaveDone()
	{
		committingKeys.Clear();
		committingBuys.Clear();
	}

	/// A parcel item on this copy's counter; a stolen one keeps its heat. Null when it did not unpack or fit (an owned
	/// one is paid back at its value then). An unknown one arrives as labelled, without what its sender found out.
	private static GameItem PutOnCounter(PlayerStore ps, VsParcelItem it, bool owned, bool unknown = false)
	{
		try
		{
			GameItem gameItem = Items.Decode(it.item);
			if (gameItem == null)
			{
				if (owned)
				{
					ps.playerCash += it.value;
				}
				Log.Warn("versus: " + it.name + " of a parcel did not unpack" + (owned ? ("; its value " + it.value + " instead") : ""));
				return null;
			}
			Outings.Renumber(gameItem);
			if (unknown)
			{
				Forget(gameItem);
			}
			bool flag = it.heat >= 0;
			if (!ps.TryAddDirectSellingItemToTable(gameItem, isOwend: owned, isStolen: flag, ignorePerk: true, forcedHeat: flag ? it.heat : 0))
			{
				if (owned)
				{
					ps.playerCash += it.value;
				}
				Log.Warn("versus: " + it.name + " of a parcel did not fit on our counter" + (owned ? ("; its value " + it.value + " instead") : ""));
				return null;
			}
			if (flag)
			{
				StolenHelper.SetHeat(gameItem, it.heat);
			}
			return gameItem;
		}
		catch (Exception ex)
		{
			if (owned)
			{
				ps.playerCash += it.value;
			}
			Log.Error("versus: putting " + it.name + " of a parcel on our counter threw: " + ex);
			return null;
		}
	}

	/// The labels stay as the sender left them; whether they are true is for the new shop to find out.
	private static void Forget(GameItem item)
	{
		foreach (GameItem gameItem in Machines.Subtree(item))
		{
			gameItem.DisableTag("ALREADY_CONFRONTED_TAG");
			gameItem.DisableTag("STRIP_TESTED_TAG");
			foreach (ItemFeature itemFeature in gameItem.itemFeatures)
			{
				itemFeature.SetFeatureDiscovered(false);
				itemFeature.isExposing = false;
			}
		}
	}

	private static void Note(string title, string body)
	{
		try
		{
			GameItem gameItem = DirectoryMaster.Item("slip");
			gameItem.name = title;
			gameItem.ModifyTag("SLIP_TITLE", delegate(TagState s)
			{
				s.Enable().SetString(title);
			});
			gameItem.ModifyTag("SLIP_BODY", delegate(TagState s)
			{
				s.Enable().SetString(body);
			});
			PlayerStore.Instance.AddDirectSellingItemToTable(gameItem, isOwend: true);
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the parcel's note could not be put on the counter: " + ex.Message);
		}
	}

	// ---- The queue

	private static bool IsLive(PlayerStore ps, string id)
	{
		if (!live.TryGetValue(id, out var value))
		{
			return false;
		}
		return (ps.storeClientManager?.clientStack?.Contains(value) ?? false) || ps.currentClientInstance?.GetClientBlueprint() == value;
	}

	private static void Queue(PlayerStore ps, StoreClient c, string id)
	{
		ps.storeClientManager.clientStack.Insert(0, c);
		ps.storeClientManager.TrackClient(c);
		live[id] = c;
		LastCourier = c;
	}

	/// The couriers this copy waits for join the front of its queue: those who pick up, and (at an opening) those who sell.
	private static void QueueAll(PlayerStore ps, bool couriers)
	{
		if (ps?.storeClientManager?.clientStack == null || Versus.Ended)
		{
			return;
		}
		bool flag = false;
		if (couriers)
		{
			foreach (MsgVsParcelDeliver item in Here.incoming)
			{
				if (!IsLive(ps, item.id))
				{
					if (item.queuedDay == 0)
					{
						item.queuedDay = Math.Max(1, Today);
						flag = true;
					}
					Queue(ps, MakeCourier(item), item.id);
					Log.Info("versus: the courier with " + item.from + "'s parcel " + item.id + " is first in our queue");
				}
			}
		}
		foreach (MsgVsParcelPickup item2 in Here.pickups)
		{
			if (!IsLive(ps, item2.id))
			{
				Queue(ps, MakePickup(item2), item2.id);
				Log.Info("versus: the courier for our parcel " + item2.id + " to " + item2.recipientName + " is first in our queue");
			}
		}
		if (flag)
		{
			SaveHere();
		}
	}

	/// The shop opens: goods come back from yesterday's parcels and the couriers join the queue.
	internal static void Opened(PlayerStore ps)
	{
		EnsureRun();
		Credit();
		ReturnGoods(ps);
		Rebuy(ps);
		QueueAll(ps, couriers: true);
	}

	/// A new day: a parcel whose courier came on an earlier day and was never served goes back whole.
	internal static void Morning()
	{
		EnsureRun();
		int today = Today;
		foreach (MsgVsParcelDeliver item in Here.incoming.Where((MsgVsParcelDeliver p) => p.queuedDay > 0 && p.queuedDay < today).ToList())
		{
			live.Remove(item.id);
			Log.Info("versus: nobody served the courier with " + item.from + "'s parcel " + item.id + "; it goes back");
			Finish(item, new List<int>());
		}
		Ask();
	}

	internal static void Ask()
	{
		if (Net.Versus && Versus.Rules != null)
		{
			EnsureRun();
			Versus.ToHost(KAsk, new MsgVsParcelAsk());
		}
	}

	[SystemTick]
	private static void Tick()
	{
		if (!Net.Versus || Versus.Rules == null)
		{
			wasUp = false;
			return;
		}
		try
		{
			EnsureRun();
			bool flag = Versus.ShopUp && Game.ShopLoaded && Game.Store != null;
			if (flag && !wasUp)
			{
				prices.Clear();
				live.Clear();
				Ask();
				Credit();
			}
			wasUp = flag;
			if (flag)
			{
				CheckLoad();
			}
		}
		catch (Exception ex)
		{
			if (Log.Allow("versus|parcels", 10000L, out var skipped))
			{
				Log.Error("versus: the parcels' tick threw" + Log.More(skipped) + ": " + ex);
			}
		}
	}

	internal static string Describe()
	{
		return "parcels: hired " + ParcelsHired + ", picked up " + ParcelsPickedUp + ", delivered " + ParcelsDelivered + ", sold " + ItemsSold + ", returned " + ItemsReturned + ", fees " + FeesPaid + ", paid in " + PaidIn + ", bought " + ItemsBought + " (" + SpentOnParcels + "), declined " + Declined + " (empty " + EmptyCalls + "), priced " + prices.Count + ", last '" + LastParcel + "'; here: pickups " + Here.pickups.Count + ", incoming " + Here.incoming.Count + ", returning " + Returning + ", unsaved settles " + Here.unsaved.Count + ", unsaved purchases " + Here.bought.Count + ", to buy again " + Here.rebuy.Count + "; host: picked " + HostPicked + ", settled " + HostSettled;
	}
}

[HarmonyPatch(typeof(GameItem), "GetNegociatedValue")]
internal static class VersusParcelPricePatch
{
	private static void Postfix(GameItem __instance, ref long __result)
	{
		if (VersusParcels.TabletDrawing)
		{
			__result = VersusParcels.ValueOf(__instance);
			return;
		}
		if (VersusParcels.Priced > 0 && VersusParcels.AskingPrice(__instance, out var price))
		{
			__result = price;
		}
	}
}

/// The delivery courier is not the seller: caught with a wrong label, he neither owns up nor lowers the price.
[HarmonyPatch]
internal static class VersusParcelConfrontPatch
{
	private static IEnumerable<MethodBase> TargetMethods()
	{
		yield return AccessTools.Method(typeof(InsInjectorHelper), "CreateConfrontDialogue");
		yield return AccessTools.Method(typeof(InsCigaretteHelper), "CreateConfrontDialogue");
		yield return AccessTools.Method(typeof(InsStampHelper), "CreateConfrontDialogue");
	}

	private static void Postfix(string reason, GameItem gameItem, Dialogue __result)
	{
		if (VersusParcels.CourierSells(gameItem) && gameItem.IsTag(reason))
		{
			VersusParcels.MiddlemanLines(__result);
		}
	}
}

/// The same for water, chemicals and durability.
[HarmonyPatch(typeof(ItemFeature), "GetExposeDialog")]
internal static class VersusParcelExposePatch
{
	private static void Postfix(ItemFeature __instance, Dialogue __result)
	{
		if (__result != null && VersusParcels.CourierSells(__instance.GetParentItem()))
		{
			VersusParcels.MiddlemanLines(__result);
		}
	}
}

/// The game's discount for a good inspection would show on the item without changing its fixed price.
[HarmonyPatch(typeof(InspectableHelper), "OnConfrontSuccess")]
internal static class VersusParcelDiscountPatch
{
	private static bool Prefix(GameItem gameItem)
	{
		if (!VersusParcels.CourierSells(gameItem))
		{
			return true;
		}
		gameItem.EnableTag("ALREADY_CONFRONTED_TAG");
		InspectionUIManager.Instance?.OnConfrontSuccess();
		return false;
	}
}

/// The trade tablet draws the pickup courier as a customer who buys; everywhere else he stays a visitor who talks, so
/// the game's own sales, markups and checks leave the goods alone.
[HarmonyPatch(typeof(NegociationUIManager), "RefreshNow")]
internal static class VersusParcelTabletPatch
{
	private static void Prefix(out StoreClient __state)
	{
		__state = VersusParcels.Asking();
		if (__state != null)
		{
			__state.clientIntent = StoreClient.ClientIntent.BUY;
			VersusParcels.TabletDrawing = true;
		}
	}

	private static void Postfix(StoreClient __state, TabletButton ___primaryButton)
	{
		if (__state != null && ___primaryButton != null)
		{
			___primaryButton.SetLabel(Lang.Trf("Set prices ({0})", VersusParcels.CounterGoods().Count.ToString(CultureInfo.InvariantCulture)));
		}
	}

	private static void Finalizer(StoreClient __state)
	{
		if (__state != null)
		{
			__state.clientIntent = StoreClient.ClientIntent.DIALOGUE;
			VersusParcels.TabletDrawing = false;
		}
	}
}

[HarmonyPatch(typeof(NegociationUIManager), "OnSellAllClick")]
internal static class VersusParcelTabletSendPatch
{
	private static bool Prefix()
	{
		if (VersusParcels.Asking() == null)
		{
			return true;
		}
		VersusParcels.TabletSend();
		return false;
	}
}

[HarmonyPatch(typeof(NegociationUIManager), "GetNotBuyingReason")]
internal static class VersusParcelTabletReasonPatch
{
	private static void Postfix(GameItem gameItem, ref string __result)
	{
		if (!string.IsNullOrEmpty(__result) && !ItemPinHelper.IsPinned(gameItem) && VersusParcels.Asking() != null)
		{
			__result = VersusParcels.GoodsRefusal(gameItem) ?? __result;
		}
	}
}

[HarmonyPatch(typeof(StoreClient), "IsClientBuyingThisItem", new Type[] { typeof(GameItem), typeof(bool) })]
internal static class VersusParcelTakesPatch
{
	private static bool Prefix(StoreClient __instance, GameItem gameItem, ref bool __result)
	{
		if (__instance.identifier != VersusParcels.PickupId)
		{
			return true;
		}
		__result = VersusParcels.GoodsRefusal(gameItem) == null;
		return false;
	}
}

/// The game has made the day's line; the courier goes first, ahead of what the other systems put in front.
[HarmonyPatch(typeof(PlayerStore), "OnShutterOpened")]
internal static class VersusParcelOpenPatch
{
	[HarmonyPriority(Priority.Last)]
	private static void Postfix(PlayerStore __instance)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusParcels.Opened(__instance);
		}
		catch (Exception ex)
		{
			Log.Error("versus: the parcels at our opening threw: " + ex);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "BeginDay")]
internal static class VersusParcelDayPatch
{
	private static void Postfix()
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusParcels.Morning();
		}
		catch (Exception ex)
		{
			Log.Error("versus: the parcels' morning threw: " + ex);
		}
	}
}
