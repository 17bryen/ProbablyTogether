using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// A fixer hire as the host's record has it, passed to a copy for its dealers to sell.
public sealed class VsIntelHire
{
	public string buyer = "";

	public int buyerId = -1;

	public string target = "";

	public int targetId = -1;

	public string service = "";

	public int lobbyDay;
}

/// A tip about something coming (a later fixer service's market event), sold by a dealer on one lobby day.
public sealed class VsIntelTip
{
	public string id = "";

	/// The buyer's Steam id: their copy gets no dealer.
	public string exclude = "";

	public int lobbyDay;

	public string offer = "";

	public string tip = "";

	/// What the dealer says when an armed False informant makes the tip false; empty for a stock line.
	public string falseTip = "";

	public int price;
}

public sealed class MsgVsIntelAsk
{
	public int n;
}

/// Host to a copy: the recent hires it may hear of (none by or against itself) and the tips meant for it.
public sealed class MsgVsIntelNews
{
	public int lobbyDay;

	public List<VsIntelHire> hires = new List<VsIntelHire>();

	public List<VsIntelTip> tips = new List<VsIntelTip>();
}

/// A job against this shop whose buyer a dealer can sell.
public sealed class VsIntelOffer
{
	public string job = "";

	public string buyer = "";

	public string service = "";

	/// What the buyer paid the fixer.
	public int paid;

	public int lobbyDay;
}

/// False intel this copy bought, until the morning report exposes it.
public sealed class VsIntelLie
{
	public string kind = "";

	public string job = "";

	public string rival = "";

	public string real = "";

	public string fake = "";

	public string service = "";

	public int exposeDay;

	public bool exposed;
}

public sealed class VsIntelState
{
	public List<VsIntelOffer> offers = new List<VsIntelOffer>();

	public List<VsIntelTip> tips = new List<VsIntelTip>();

	public List<string> done = new List<string>();

	public List<VsIntelLie> lies = new List<VsIntelLie>();

	/// The game day a dealer last came to name a buyer.
	public int dealerDay = -1;
}

/// Versus: information dealers sell intel on rivals. The morning after a fixer job against a shop, a dealer comes to
/// its opening and sells the buyer's name; now and then the game's own dealer offers a rival's figures, trade, hires or
/// requests instead of a forecast. An armed False informant against the shop makes the intel false; the next morning
/// report (or, for a buyer's name, the morning after the gossip tells the truth) says the dealer lied.
public static class VersusIntel
{
	internal const string KAsk = "vs.intel.ask";

	internal const string KNews = "vs.intel.news";

	internal const string DealerId = "bellunVsInfoDealer";

	private const string GameDealerId = "shadyCustomerInformation";

	private const string Red = "9c3738";

	/// One in this many of the game's dealers offers intel on a rival instead of a forecast.
	public static int OneIn = 3;

	/// The least a dealer asks for a buyer's name; a costly job's name costs a quarter of what it cost.
	public static int MinPrice = 50;

	/// Lobby days a buyer's name stays for sale, and hires stay in the news.
	private const int KeepDays = 3;

	/// Days a buyer's lie waits for the gossip before the morning report gives it away anyway.
	private const int BuyerLieDays = 4;

	private const int SlipDays = 2;

	private sealed class Deal
	{
		public string Kind = "";

		public int Rival = -1;

		public string RivalName = "";

		public VsIntelOffer Offer;

		public VsIntelHire Hire;

		public MsgVsReqEntry Request;

		public VsIntelTip Tip;

		public int Price;

		public string Text;

		public bool False;

		public bool Told;

		public string Real = "";

		public string Fake = "";
	}

	private static readonly ConditionalWeakTable<StoreClient, Deal> deals = new ConditionalWeakTable<StoreClient, Deal>();

	private static VsIntelState state = new VsIntelState();

	private static string loadedFor;

	// Host: the tips set by services, for this run.
	private static readonly List<VsIntelTip> hostTips = new List<VsIntelTip>();

	private static string runId;

	// This copy: the hires the host last passed on.
	private static List<VsIntelHire> news = new List<VsIntelHire>();

	private static readonly Random rng = new Random();

	private static readonly string[] Trades = new string[14] { "WATER_MERCHANT", "APPRENTICE", "SCAV", "FENCE", "MOONSHINER", "DRUG_DEALER", "ORGAN_TRADER", "PHARMACIST", "STREET_FOOD_VENDOR", "FARMER", "GUNSMITH", "ROCK_BOTTOM", "RANCHER", "AQUAFARMER" };

	public static int DealersQueued;

	public static int TipDealersQueued;

	public static int Converted;

	public static int IntelSold;

	public static int BuyersNamed;

	public static int FalseIntel;

	public static int Exposed;

	public static string LastIntel = "";

	public static string LastKind = "";

	public static bool LastFalse;

	public static int LastPrice;

	public static int LastCash;

	public static int LastPnl;

	public static string LastService = "";

	public static string LastExposed = "";

	/// The last dealer this copy put in its own queue.
	public static StoreClient QueuedDealer;

	public static int HiresKnown => news.Count;

	[SystemInit]
	private static void Init()
	{
		Versus.RegisterKind(KAsk, ServerAsk, null);
		Versus.RegisterKind(KNews, null, ClientNews);
	}

	private static int LobbyDay => Versus.Rules?.lobbyDay ?? 1;

	private static int Today => StoreStation.Instance?.dayCounter ?? 0;

	internal static bool IsIntel(StoreClient c)
	{
		return c != null && deals.TryGetValue(c, out var _);
	}

	private static void EnsureRun()
	{
		string text = Versus.Rules?.run ?? "";
		if (text != runId)
		{
			runId = text;
			hostTips.Clear();
			news = new List<VsIntelHire>();
		}
	}

	// ---- Host

	/// Host: on that lobby day's opening, every copy but the buyer's gets a dealer offering the tip for the price.
	/// An armed False informant against a copy makes its tip false (falseLine, or a stock line that nothing is coming).
	internal static void QueueTipDealer(string excludeSteamId, int lobbyDay, string offerLine, string tipLine, int price, string falseLine = null)
	{
		if (!Net.LinkServer || Versus.Rules == null)
		{
			return;
		}
		EnsureRun();
		VsIntelTip vsIntelTip = new VsIntelTip
		{
			id = Versus.Rules.run + "-tip-" + hostTips.Count.ToString(CultureInfo.InvariantCulture),
			exclude = excludeSteamId ?? "",
			lobbyDay = lobbyDay,
			offer = offerLine ?? "",
			tip = tipLine ?? "",
			falseTip = falseLine ?? "",
			price = Math.Max(0, price)
		};
		hostTips.Add(vsIntelTip);
		Log.Info("versus: a dealer will sell a tip on lobby day " + lobbyDay + " to every shop but " + vsIntelTip.exclude + " for " + vsIntelTip.price);
		foreach (VsRow item in Versus.Board.ToList())
		{
			ServeNews(item.player);
		}
	}

	private static void ServerAsk(int player, JToken d)
	{
		EnsureRun();
		ServeNews(player);
	}

	private static void ServeNews(int player)
	{
		int lobbyDay = LobbyDay;
		string text = Versus.Row(player)?.steam.ToString(CultureInfo.InvariantCulture) ?? "";
		MsgVsIntelNews msgVsIntelNews = new MsgVsIntelNews
		{
			lobbyDay = lobbyDay
		};
		foreach (JToken item in VersusFixer.HiresRecord())
		{
			int num = ((int?)item["lobbyDay"]) ?? 0;
			int num2 = ((int?)item["buyerId"]) ?? (-1);
			int num3 = ((int?)item["targetId"]) ?? (-1);
			if (lobbyDay - num <= KeepDays && num2 != player && num3 != player)
			{
				msgVsIntelNews.hires.Add(new VsIntelHire
				{
					buyer = ((string)item["buyer"]) ?? "",
					buyerId = num2,
					target = ((string)item["target"]) ?? "",
					targetId = num3,
					service = ((string)item["service"]) ?? "",
					lobbyDay = num
				});
			}
		}
		msgVsIntelNews.tips.AddRange(hostTips.Where((VsIntelTip t) => t.lobbyDay >= lobbyDay && t.exclude != text));
		Versus.ToPlayer(player, KNews, msgVsIntelNews);
	}

	// ---- This copy

	internal static void Ask()
	{
		if (Net.Versus && Versus.Rules != null)
		{
			EnsureRun();
			Versus.ToHost(KAsk, new MsgVsIntelAsk());
		}
	}

	private static void ClientNews(JToken d)
	{
		EnsureRun();
		MsgVsIntelNews msgVsIntelNews = Wire.To<MsgVsIntelNews>(d);
		if (msgVsIntelNews == null)
		{
			return;
		}
		news = msgVsIntelNews.hires ?? new List<VsIntelHire>();
		Load();
		bool flag = false;
		foreach (VsIntelTip item in msgVsIntelNews.tips ?? new List<VsIntelTip>())
		{
			if (!state.done.Contains(item.id) && !state.tips.Any((VsIntelTip t) => t.id == item.id))
			{
				state.tips.Add(item);
				flag = true;
				Log.Info("versus: a dealer will offer us a tip on lobby day " + item.lobbyDay);
			}
		}
		if (flag)
		{
			Save();
			QueueIfOpen();
		}
	}

	/// The host passed on a job against this shop with its buyer: a dealer comes to sell the name.
	internal static void OnHit(MsgVsGossipHit m)
	{
		if (m == null || string.IsNullOrEmpty(m.job) || string.IsNullOrEmpty(m.buyer))
		{
			return;
		}
		Load();
		if (state.done.Contains(m.job) || state.offers.Any((VsIntelOffer o) => o.job == m.job))
		{
			return;
		}
		state.offers.Add(new VsIntelOffer
		{
			job = m.job,
			buyer = m.buyer,
			service = m.service ?? "",
			paid = m.price,
			lobbyDay = m.lobbyDay
		});
		Save();
		Log.Info("versus: a dealer knows who hired " + m.service + " against us");
		QueueIfOpen();
	}

	private static void QueueIfOpen()
	{
		PlayerStore store = Game.Store;
		if (store != null && store.storeState == PlayerStore.StoreState.OPEN)
		{
			Queue(store);
		}
	}

	/// The shop opens: the day's tip dealers, and at most one dealer with a buyer's name.
	internal static void Opened(PlayerStore ps)
	{
		Ask();
		Queue(ps);
	}

	private static void Queue(PlayerStore ps)
	{
		List<StoreClient> list = ps?.storeClientManager?.clientStack;
		if (list == null || StoreStation.Instance == null || Versus.Ended)
		{
			return;
		}
		Load();
		int lobbyDay = LobbyDay;
		bool flag = false;
		foreach (VsIntelTip item in state.tips.ToList())
		{
			if (item.lobbyDay > lobbyDay)
			{
				continue;
			}
			state.tips.Remove(item);
			state.done.Add(item.id);
			flag = true;
			if (item.lobbyDay == lobbyDay)
			{
				Add(ps, Dealer(new Deal
				{
					Kind = "tip",
					Tip = item,
					Price = item.price
				}));
				TipDealersQueued++;
			}
		}
		flag |= state.offers.RemoveAll((VsIntelOffer o) => lobbyDay - o.lobbyDay > KeepDays) > 0;
		VsIntelOffer vsIntelOffer = state.offers.LastOrDefault();
		if (vsIntelOffer != null && state.dealerDay != Today)
		{
			state.offers.Remove(vsIntelOffer);
			state.done.Add(vsIntelOffer.job);
			state.dealerDay = Today;
			flag = true;
			Add(ps, Dealer(new Deal
			{
				Kind = "buyer",
				Offer = vsIntelOffer,
				Price = Math.Max(MinPrice, (int)Math.Round(vsIntelOffer.paid / 4.0 / 5.0) * 5)
			}));
			DealersQueued++;
		}
		if (flag)
		{
			Save();
		}
	}

	private static void Add(PlayerStore ps, StoreClient c)
	{
		List<StoreClient> clientStack = ps.storeClientManager.clientStack;
		int i = 0;
		while (i < clientStack.Count && clientStack[i] != null && clientStack[i].identifier == VersusEffectsSecurity.InspectorId)
		{
			i++;
		}
		clientStack.Insert(i, c);
		ps.storeClientManager.TrackClient(c);
		QueuedDealer = c;
		Log.Info("versus: an information dealer joins our queue (" + deals.GetOrCreateValue(c).Kind + ", " + c.serviceCost + ")");
	}

	/// The game's own dealer, made with its factory, with the deal's talk in place of a forecast.
	private static StoreClient Dealer(Deal d)
	{
		StoreClient storeClient = StoreClientListInformation.CreateShadyCustomer();
		storeClient.identifier = DealerId;
		Dress(storeClient, d);
		return storeClient;
	}

	/// The game made one of its dealers for the queue: now and then it sells intel on a rival instead.
	internal static void MaybeConvert(PlayerStore ps, int before)
	{
		List<StoreClient> list = ps?.storeClientManager?.clientStack;
		if (list == null || list.Count <= before || OneIn <= 0 || rng.Next(OneIn) != 0)
		{
			return;
		}
		StoreClient storeClient = list[list.Count - 1];
		if (storeClient == null || storeClient.identifier != GameDealerId || IsIntel(storeClient))
		{
			return;
		}
		Deal deal = General(null);
		if (deal != null)
		{
			Dress(storeClient, deal);
			Converted++;
			Log.Info("versus: today's information dealer sells " + deal.Kind + " on a rival instead of a forecast");
		}
	}

	/// A dealer selling intel of this kind (figures, trade, hires, requests; any when null), or null when there is none.
	internal static StoreClient MakeDealer(string kind)
	{
		Deal deal = General(kind);
		return (deal == null) ? null : Dealer(deal);
	}

	private static List<VsRow> Rivals()
	{
		return Versus.Board.Where((VsRow r) => r.player != Net.LocalPlayer && !string.IsNullOrEmpty(r.name) && r.state != "starting" && r.state != "loading").ToList();
	}

	private static Deal General(string kind)
	{
		List<VsRow> list = Rivals();
		List<MsgVsReqEntry> list2 = VersusRequests.Open.Where((MsgVsReqEntry e) => e.player != Net.LocalPlayer).ToList();
		List<string> list3 = new List<string>();
		if (list.Count > 0)
		{
			list3.Add("figures");
		}
		if (list.Any((VsRow r) => r.spec.Length > 0))
		{
			list3.Add("trade");
		}
		if (news.Count > 0)
		{
			list3.Add("hires");
		}
		if (list2.Count > 0)
		{
			list3.Add("requests");
		}
		if (kind != null)
		{
			list3 = list3.Where((string k) => k == kind).ToList();
		}
		if (list3.Count == 0)
		{
			return null;
		}
		Deal deal = new Deal
		{
			Kind = list3[rng.Next(list3.Count)]
		};
		switch (deal.Kind)
		{
		case "figures":
		{
			VsRow vsRow = list[rng.Next(list.Count)];
			deal.Rival = vsRow.player;
			deal.RivalName = vsRow.name;
			deal.Price = 75;
			break;
		}
		case "trade":
		{
			List<VsRow> list4 = list.Where((VsRow r) => r.spec.Length > 0).ToList();
			VsRow vsRow2 = list4[rng.Next(list4.Count)];
			deal.Rival = vsRow2.player;
			deal.RivalName = vsRow2.name;
			deal.Price = 50;
			break;
		}
		case "hires":
			deal.Hire = news[rng.Next(news.Count)];
			deal.Price = 150;
			break;
		default:
			deal.Request = list2[rng.Next(list2.Count)];
			deal.Rival = deal.Request.player;
			deal.RivalName = deal.Request.name;
			deal.Price = 50;
			break;
		}
		return deal;
	}

	private static string Who(string name)
	{
		return (name ?? "").Replace("<", "").Replace(">", "").Trim();
	}

	private static string Credits(int v)
	{
		return v.ToString("N0", CultureInfo.InvariantCulture);
	}

	private static string Title(string service)
	{
		return Lang.Tr(VersusFixer.Find(service)?.title ?? service ?? "");
	}

	/// The dealer's talk: their pitch, the price, and (once paid) the intel and the slip.
	private static void Dress(StoreClient c, Deal d)
	{
		deals.Remove(c);
		deals.Add(c, d);
		c.serviceCost = d.Price;
		string displayName = c.displayName;
		string text = Credits(d.Price);
		string text2;
		string text3;
		switch (d.Kind)
		{
		case "buyer":
			text2 = VersusTalk.Join(Lang.Tr("Rough night?"), Lang.Tr("I know who paid for it."));
			text3 = VersusTalk.Join(Lang.Tr("A name like that isn't free."), Lang.Trf("{0} credits and it's yours.", text));
			break;
		case "tip":
			text2 = string.IsNullOrEmpty(d.Tip.offer) ? Lang.Tr("Something's coming to the market, and I know what.") : d.Tip.offer;
			text3 = Lang.Trf("{0} credits and you'll hear it before it happens.", text);
			break;
		case "hires":
			text2 = VersusTalk.Join(Lang.Tr("Forget the market."), Lang.Tr("I know who's been paying the fixer lately, and who they had hit."));
			text3 = VersusTalk.Join(Lang.Tr("That kind of thing costs."), Lang.Trf("{0} credits.", text));
			break;
		default:
			text2 = VersusTalk.Join(Lang.Tr("Forget the market."), Lang.Trf("I've got word on one of your rivals: {0}.", Who(d.RivalName)));
			text3 = Lang.Trf("{0} credits and it's yours.", text);
			break;
		}
		Dialogue mainDialogue = c.mainDialogue;
		mainDialogue.nextDialogue = null;
		mainDialogue.SetEndAction(null);
		VersusTalk.Say(VersusTalk.Say(mainDialogue, displayName, text2).NextDialogue(), displayName, text3)
			.SetEndAction(delegate
			{
				c.OnIntroduced();
				NegociationUIManager.Instance.OpenUI();
			});
		Dialogue acceptDealDialogueLastLine = c.acceptDealDialogueLastLine;
		c.acceptDealDialogue.nextDialogue = null;
		c.acceptDealDialogue.SetText(displayName, Lang.Tr("Here's what I know.")).SetNextDialogue(acceptDealDialogueLastLine);
		acceptDealDialogueLastLine.nextDialogue = null;
		acceptDealDialogueLastLine.SetText(displayName, Lang.Tr("You didn't hear it from me.")).SetEndAction(delegate
		{
			Tell(c);
		});
	}

	/// Paid (StoreClient.CompleteBusiness): the intel is made now, false if an armed informant gets to it first.
	internal static void Paid(StoreClient c)
	{
		if (c == null || c.isBusinessComplete || !deals.TryGetValue(c, out var value) || value.Text != null)
		{
			return;
		}
		Compose(value);
		VersusTalk.Say(c.acceptDealDialogue, c.displayName, value.Text);
	}

	private static void Compose(Deal d)
	{
		d.False = VersusEffectsInformant.TakeForIntel(d.Kind + " " + d.RivalName);
		bool flag = d.False;
		switch (d.Kind)
		{
		case "buyer":
		{
			string text10 = flag ? FakeBuyer(d.Offer.buyer, "") : d.Offer.buyer;
			d.Real = d.Offer.buyer;
			d.Fake = text10;
			d.Text = Lang.Trf("It was {0} who paid the fixer for the {1} job on your shop.", Who(text10), Title(d.Offer.service));
			break;
		}
		case "tip":
			d.Text = !flag ? d.Tip.tip : (string.IsNullOrEmpty(d.Tip.falseTip) ? VersusTalk.Join(Lang.Tr("Nothing's coming."), Lang.Tr("The market stays as it is, mark my words.")) : d.Tip.falseTip);
			break;
		case "figures":
		{
			VsRow vsRow = Versus.Row(d.Rival);
			int num = vsRow?.cash ?? 0;
			int num2 = vsRow?.pnlYesterday ?? 0;
			if (flag)
			{
				num = FakeCash(num);
				num2 = FakePnl(num2);
			}
			LastCash = num;
			LastPnl = num2;
			d.Text = (num2 >= 0) ? Lang.Trf("{0} had {1} credits in the till when I last looked, and made {2} yesterday.", Who(d.RivalName), Credits(num), Credits(num2)) : Lang.Trf("{0} had {1} credits in the till when I last looked, and lost {2} yesterday.", Who(d.RivalName), Credits(num), Credits(-num2));
			break;
		}
		case "trade":
		{
			VsRow vsRow2 = Versus.Row(d.Rival);
			string text6 = vsRow2?.spec ?? "";
			List<string> list = vsRow2?.perks ?? new List<string>();
			if (flag)
			{
				List<string> list2 = Trades.Where((string t) => t != text6).ToList();
				text6 = list2[rng.Next(list2.Count)];
				list = FakePerks(list);
			}
			string text7 = (list.Count == 0) ? Lang.Tr("nothing special") : string.Join(", ", list.Select(Perks.NameOfPerk));
			d.Text = VersusTalk.Join(Lang.Trf("{0} runs {1}.", Who(d.RivalName), VersusGossip.Trade(text6)), Lang.Trf("They started out with {0}.", text7));
			break;
		}
		case "hires":
		{
			VsIntelHire hire = d.Hire;
			string text8 = flag ? FakeBuyer(hire.buyer, hire.target) : hire.buyer;
			d.Real = hire.buyer;
			d.Fake = text8;
			int num3 = LobbyDay - hire.lobbyDay;
			string text9 = (num3 <= 0) ? Lang.Tr("today") : ((num3 == 1) ? Lang.Tr("yesterday") : Lang.Tr("a few days back"));
			d.Text = Lang.Trf("{0} paid the fixer for the {1} job on {2}, {3}.", Who(text8), Title(hire.service), Who(hire.target), text9);
			break;
		}
		default:
		{
			MsgVsReqEntry request = d.Request;
			int num4 = flag ? (request.offer * 2 + 50) : request.offer;
			int num5 = flag ? (request.count + 1) : request.count;
			d.Text = VersusTalk.Join(Lang.Trf("{0} has a request out for {1} {2}, paying {3} credits.", Who(d.RivalName), num5.ToString(CultureInfo.InvariantCulture), request.itemName, Credits(num4)), Lang.Tr("They'll take them from anyone."));
			break;
		}
		}
	}

	/// The deal's last line: the intel is told, put on a slip, and kept if it was false.
	private static void Tell(StoreClient c)
	{
		if (!deals.TryGetValue(c, out var value) || value.Told)
		{
			return;
		}
		if (value.Text == null)
		{
			Compose(value);
		}
		value.Told = true;
		IntelSold++;
		LastIntel = VersusTalk.Flat(value.Text);
		LastKind = value.Kind;
		LastFalse = value.False;
		LastPrice = value.Price;
		LastService = value.Offer?.service ?? value.Hire?.service ?? "";
		if (value.Kind == "buyer")
		{
			BuyersNamed++;
		}
		if (value.False)
		{
			FalseIntel++;
			Load();
			state.lies.Add(new VsIntelLie
			{
				kind = value.Kind,
				job = value.Offer?.job ?? "",
				rival = value.RivalName ?? "",
				real = value.Real,
				fake = value.Fake,
				service = LastService,
				exposeDay = Today + ((value.Kind == "buyer") ? BuyerLieDays : 1)
			});
			Save();
		}
		Slip(LastIntel);
		Log.Info("versus: we bought " + value.Kind + " intel for " + value.Price + (value.False ? " (false)" : "") + ": \"" + LastIntel + "\"");
	}

	private static void Slip(string body)
	{
		try
		{
			GameItem gameItem = DirectoryMaster.Item("slip");
			gameItem.name = Lang.Tr("Dealer's note");
			gameItem.ModifyTag("SLIP_TITLE", delegate(TagState s)
			{
				s.Enable().SetString(Lang.Tr("What the dealer said"));
			});
			gameItem.ModifyTag("SLIP_BODY", delegate(TagState s)
			{
				s.Enable().SetString(body);
			});
			gameItem.ModifyTag("SLIP_DATA", delegate(TagState s)
			{
				s.Enable().SetInt(SlipDays);
			});
			gameItem.onCycleEndSlotItemFunc = delegate(GameItem cur, GameInventory inv, SlotMarker slot)
			{
				int left = cur.GetTagReadonly("SLIP_DATA").GetInt() - 1;
				if (left < 0)
				{
					cur.Destroy();
					return;
				}
				cur.ModifyTag("SLIP_DATA", delegate(TagState s)
				{
					s.Enable().SetInt(left);
				});
			};
			PlayerStore.Instance.AddDirectSellingItemToTable(gameItem, isOwend: true);
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the dealer's note could not be put on the counter: " + ex.Message);
		}
	}

	private static string FakeBuyer(string real, string target)
	{
		List<string> list = Rivals().Select((VsRow r) => r.name).Where((string n) => n != real && n != target).ToList();
		list.Add(Lang.Tr("a Revolution cell"));
		list.Add(Lang.Tr("a Black Market crew"));
		list.Add(Lang.Tr("an Upper Levels broker"));
		return list[rng.Next(list.Count)];
	}

	private static int FakeCash(int real)
	{
		int num = (real <= 0) ? rng.Next(500, 3000) : ((int)((double)real * ((rng.Next(2) == 0) ? (0.4 + rng.NextDouble() * 0.3) : (1.5 + rng.NextDouble() * 0.8))));
		num = num / 10 * 10;
		return (num == real) ? (num + 250) : num;
	}

	private static int FakePnl(int real)
	{
		int num = (real == 0) ? (((rng.Next(2) == 0) ? 1 : (-1)) * rng.Next(200, 1200)) : (-real - Math.Sign(real) * rng.Next(50, 400));
		num = num / 10 * 10;
		return (num == real) ? (num + 150) : num;
	}

	private static List<string> FakePerks(List<string> real)
	{
		List<string> list = new List<string>();
		try
		{
			list = (StartingPerkList.Perks ?? new List<StartingPerk>()).Where((StartingPerk p) => p != null && !real.Contains(p.id)).Select((StartingPerk p) => p.id).ToList();
		}
		catch
		{
		}
		List<string> list2 = new List<string>();
		int num = Math.Max(1, real.Count);
		while (list2.Count < num && list.Count > 0)
		{
			int index = rng.Next(list.Count);
			list2.Add(list[index]);
			list.RemoveAt(index);
		}
		return list2;
	}

	/// The gossip named the real buyer of a job: a dealer's lie about it shows in the next morning report.
	internal static void Revealed(string job)
	{
		Load();
		bool flag = false;
		foreach (VsIntelLie item in state.lies.Where((VsIntelLie l) => !l.exposed && l.job == job && job.Length > 0))
		{
			item.exposeDay = Math.Min(item.exposeDay, Today + 1);
			flag = true;
		}
		if (flag)
		{
			Save();
		}
	}

	/// The morning: lies whose day has come go in the morning report.
	internal static void Morning()
	{
		Ask();
		Load();
		int today = Today;
		bool flag = false;
		foreach (VsIntelLie item in state.lies.Where((VsIntelLie l) => !l.exposed && today >= l.exposeDay).ToList())
		{
			item.exposed = true;
			flag = true;
			Exposed++;
			string text;
			switch (item.kind)
			{
			case "buyer":
			case "hires":
				text = Lang.Trf("The information dealer lied to you: it was {0}, not {1}, who paid for the {2} job.", Who(item.real), Who(item.fake), Title(item.service));
				break;
			case "tip":
				text = Lang.Tr("The information dealer's tip was false.");
				break;
			default:
				text = Lang.Trf("The information dealer lied to you about {0}: what you paid for was made up.", Who(item.rival));
				break;
			}
			LastExposed = text;
			PlayerStore.Instance?.AddNightLog(text, Red);
			Log.Info("versus: the false " + item.kind + " intel is exposed in our morning report");
		}
		if (flag)
		{
			state.lies.RemoveAll((VsIntelLie l) => l.exposed);
			Save();
		}
	}

	private static string File0 => (Versus.RunFolder != null) ? (Versus.RunFolder + "/intel.json") : null;

	private static void Load()
	{
		if (loadedFor == Versus.RunFolder)
		{
			return;
		}
		loadedFor = Versus.RunFolder;
		state = new VsIntelState();
		try
		{
			if (File0 != null && File.Exists(File0))
			{
				state = JObject.Parse(File.ReadAllText(File0)).ToObject<VsIntelState>() ?? new VsIntelState();
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the dealers' record could not be read: " + ex.Message);
		}
	}

	private static void Save()
	{
		try
		{
			if (state.done.Count > 64)
			{
				state.done.RemoveRange(0, state.done.Count - 64);
			}
			if (File0 != null)
			{
				File.WriteAllText(File0, JObject.FromObject(state).ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the dealers' record could not be kept: " + ex.Message);
		}
	}
}

[HarmonyPatch(typeof(StoreClient), "CompleteBusiness")]
internal static class VersusIntelPaidPatch
{
	private static void Prefix(StoreClient __instance)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusIntel.Paid(__instance);
		}
		catch (Exception ex)
		{
			Log.Error("versus: a dealer's intel threw: " + ex);
		}
	}
}

[HarmonyPatch(typeof(StoreClientManager), "HandleInformationClient")]
internal static class VersusIntelGameDealerPatch
{
	private static void Prefix(StoreClientManager __instance, out int __state)
	{
		__state = __instance.clientStack?.Count ?? 0;
	}

	private static void Postfix(int __state)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusIntel.MaybeConvert(Game.Store, __state);
		}
		catch (Exception ex)
		{
			Log.Error("versus: turning a dealer to intel threw: " + ex);
		}
	}
}

/// The game has made the day's line.
[HarmonyPatch(typeof(PlayerStore), "OnShutterOpened")]
internal static class VersusIntelOpenPatch
{
	private static void Postfix(PlayerStore __instance)
	{
		if (!Net.Versus)
		{
			return;
		}
		try
		{
			VersusIntel.Opened(__instance);
		}
		catch (Exception ex)
		{
			Log.Error("versus: queueing a dealer threw: " + ex);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "BeginDay")]
internal static class VersusIntelDayPatch
{
	private static void Postfix()
	{
		if (Net.Versus)
		{
			VersusIntel.Morning();
		}
	}
}
