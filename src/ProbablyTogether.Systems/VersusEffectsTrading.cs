using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// One kind of goods a trading service can move: the game's type tags it shifts.
public sealed class TradeCategory
{
	public string id = "";

	/// For the picker.
	public string label = "";

	/// For the dealers' talk.
	public string noun = "";

	public string[] types = new string[0];
}

/// Versus: Insider trading (Upper Levels, a surge) and Outsider trading (Lower Levels, a boycott). The buyer picks a
/// kind of goods; the host gives every other shop an information dealer the next lobby day, and the buyer's copy asks
/// the shared market for the price shift two lobby days after the hire, on its own calendar only.
public static class VersusEffectsTrading
{
	internal const string Insider = "ul_insider";

	internal const string Outsider = "ll_boycott";

	internal const int InsiderPrice = 600;

	internal const int InsiderStanding = 30;

	internal const int OutsiderPrice = 400;

	internal const int OutsiderStanding = 30;

	internal const int SurgePercent = 40;

	internal const int SurgeDays = 2;

	internal const int DroughtPercent = -40;

	internal const int DroughtDays = 2;

	/// Lobby days from the hire to the shift; the dealers come on the day between.
	internal const int LeadDays = 2;

	internal const int TipPrice = 100;

	internal static readonly string InsiderEffect = "Pick a kind of goods. In two days its price is up " + SurgePercent + "% in every shop for " + SurgeDays + " days. Your calendar shows it; the day before, a dealer offers the others the tip.";

	internal static readonly string OutsiderEffect = "Convince the lower levels to boycott a set of goods. In two days, the price for the goods will drop " + (-DroughtPercent) + "% in every shop for two days. Other players can get early warnings through information dealers.";

	internal static readonly List<TradeCategory> Categories = new List<TradeCategory>
	{
		C("weapons", "Weapons", "weapons and ammunition", "WEAPON", "AMMUNITION"),
		C("medicine", "Medicine", "medicine", "MEDICAL"),
		C("food", "Food", "food", "FOOD"),
		C("water", "Water", "water", "WATER", "WATER_RATION"),
		C("chemicals", "Chemicals", "chemicals", "CHEMICAL_SUPPLIES"),
		C("household", "Household", "household goods", "HOUSEHOLD_GOOD"),
		C("treats", "Treats", "treats and drink", "TREAT", "ALCOHOL"),
		C("tech", "Tech", "tools and power cells", "TOOL", "ENERGY_CELL")
	};

	public static int HostTips;

	public static int BuyerShifts;

	public static string LastHire = "";

	private static TradeCategory C(string id, string label, string noun, params string[] types)
	{
		return new TradeCategory
		{
			id = id,
			label = label,
			noun = noun,
			types = types
		};
	}

	internal static bool IsTrading(string service)
	{
		return service == Insider || service == Outsider;
	}

	internal static TradeCategory Category(string id)
	{
		return Categories.FirstOrDefault((TradeCategory c) => c.id == id);
	}

	internal static int Percent(string service)
	{
		return (service == Insider) ? SurgePercent : DroughtPercent;
	}

	internal static int Days(string service)
	{
		return (service == Insider) ? SurgeDays : DroughtDays;
	}

	/// The market's event id for the pick, as VersusMarket makes it from the first type.
	internal static string EventId(string service, string option)
	{
		TradeCategory tradeCategory = Category(option);
		if (tradeCategory == null)
		{
			return "";
		}
		return VersusMarket.CustomPrefix + tradeCategory.types[0].ToLowerInvariant() + ((Percent(service) > 0) ? "_up" : "_down");
	}

	/// Why the pick is not one this service takes, or null.
	internal static string OptionRefusal(string service, string option)
	{
		if (!IsTrading(service))
		{
			return Lang.Tr("No such service.");
		}
		if (Category(option) == null)
		{
			return Lang.Tr("Pick a kind of goods.");
		}
		return null;
	}

	private static string Pct(int v)
	{
		return System.Math.Abs(v).ToString(CultureInfo.InvariantCulture);
	}

	private static string Surge(TradeCategory c)
	{
		return VersusTalk.Join(Lang.Trf("Word from upstairs: someone in the Upper Levels has a sudden taste for {0} and is buying every crate in sight.", Lang.Tr(c.noun)), Lang.Trf("From tomorrow, prices of {0} go up {1}% in every shop, for {2} days.", Lang.Tr(c.noun), Pct(SurgePercent), SurgeDays.ToString(CultureInfo.InvariantCulture)), Lang.Tr("Hold on to what you have."));
	}

	private static string Drought(TradeCategory c)
	{
		return VersusTalk.Join(Lang.Trf("The Lower Levels have had it with {0}.", Lang.Tr(c.noun)), Lang.Tr("Somebody got burned, and now half the district won't touch the stuff."), Lang.Trf("From tomorrow, prices of {0} go down {1}% in every shop, for {2} days.", Lang.Tr(c.noun), Pct(DroughtPercent), DroughtDays.ToString(CultureInfo.InvariantCulture)), Lang.Tr("Sell what you have today."));
	}

	// ---- Host

	/// The hire is taken: every shop but the buyer's gets a dealer with the tip on the day between.
	internal static void ServerHired(VsRow buyer, string service, string option, int lobbyDay)
	{
		TradeCategory tradeCategory = Category(option);
		if (tradeCategory == null || buyer == null)
		{
			return;
		}
		bool flag = service == Insider;
		string offerLine = flag ? VersusTalk.Join(Lang.Tr("Somebody up in the Upper Levels is buying up the market."), Lang.Tr("I know what they're after.")) : VersusTalk.Join(Lang.Tr("The Lower Levels are getting ready to boycott something."), Lang.Tr("I know what."));
		string tipLine = flag ? Surge(tradeCategory) : Drought(tradeCategory);
		// A false tip turns the direction around.
		string falseLine = flag ? Drought(tradeCategory) : Surge(tradeCategory);
		VersusIntel.QueueTipDealer(buyer.steam.ToString(CultureInfo.InvariantCulture), lobbyDay + LeadDays - 1, offerLine, tipLine, TipPrice, falseLine);
		HostTips++;
		LastHire = service + " " + option + " by " + buyer.name + " on lobby day " + lobbyDay;
		Log.Info("versus: " + service + " on " + option + " by " + buyer.name + ": the dealers sell the tip on lobby day " + (lobbyDay + LeadDays - 1) + ", the shift starts on lobby day " + (lobbyDay + LeadDays));
	}

	// ---- The buyer

	/// The host took the hire: the price shift for every shop, from two lobby days after the hire.
	internal static void BuyerHired(MsgVsHired m)
	{
		TradeCategory tradeCategory = Category(m?.option);
		if (tradeCategory == null || !IsTrading(m.service))
		{
			Log.Warn("versus: a trading hire with no market: " + m?.service + " " + m?.option);
			return;
		}
		int num = Percent(m.service);
		int num2 = Days(m.service);
		int startInLobbyDays = m.lobbyDay + LeadDays - (Versus.Rules?.lobbyDay ?? m.lobbyDay);
		List<VsMarketNeg> list = tradeCategory.types.Select((string t) => new VsMarketNeg
		{
			type = t,
			value = num
		}).ToList();
		VersusMarket.PriceShiftForAll(list, startInLobbyDays, num2);
		BuyerShifts++;
		LastHire = m.service + " " + m.option + " on lobby day " + m.lobbyDay;
		Log.Info("versus: our " + m.service + " on " + m.option + " is taken: " + num + "% for " + num2 + " day(s) from lobby day " + (m.lobbyDay + LeadDays));
		string text = Lang.Tr(VersusFixer.Find(m.service)?.title ?? m.service);
		ProbablyTogether.UI.Notices.Show(Lang.Trf("The Back Channel took it: {0} on {1}. It starts in {2} days.", text, Lang.Tr(tradeCategory.noun), LeadDays.ToString(CultureInfo.InvariantCulture)), "versus");
	}
}
