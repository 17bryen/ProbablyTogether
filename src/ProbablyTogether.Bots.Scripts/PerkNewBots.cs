using System.Collections.Generic;
using System.Linq;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Perk suite 8: the game's 1.0.1 perks in a shop of two. The founder is the shop's water merchant; the other
/// player is a gunsmith who holds Specialist.
public abstract class PerkNewBase : PerkSuiteBase
{
	protected static readonly string[] Founder = new string[2] { "supplier_connection", "night_eating" };

	protected static readonly string[] Friend = new string[3] { "specialist", "secret_stash", "night_eating" };

	protected static readonly string[] Suppliers = new string[4] { "BREWER", "MINER", "CHEMIST", "PHARMA" };

	protected const int Balance = 10;

	protected static string Balances => "balances: seat 1 " + Perks.LabClockOf(1, Balance) + ", seat 2 " + Perks.LabClockOf(2, Balance) + "; " + State;

	protected static string StashWhere()
	{
		return string.Join(" | ", Items.All().Where((GameItem i) => i != null && i.identifier == "smuggler_bay_mini").Select(delegate(GameItem i)
		{
			GameInventory inv = i.parentInventory;
			int seat = (inv != null) ? Bays.OwnerAround((GraphNodeStorage)(object)inv, out GameItem _) : -1;
			GameGridInventory bay = Bays.BayOf(2)?.contentWindow?.child as GameGridInventory;
			string room = (bay == null) ? "seat 2 has no bay grid" : ((bay.TryFindOneValidInventorySlot(i) != null) ? "seat 2's bay has room for it" : ("seat 2's bay has no slot for it (" + bay.inventoryShape.width + "x" + bay.inventoryShape.height + ", item " + i.shape.width + "x" + i.shape.height + ")"));
			return "#" + Ids.Of(i) + " in " + (inv?.identifier ?? inv?.GetType().Name ?? "nothing") + " (bay of seat " + seat + "); " + room;
		}));
	}

	protected static bool AteInSleep(int seat)
	{
		return S.nightLogs != null && S.nightLogs.Any((string l) => l != null && l.Contains(Members.NameOf(seat) + ": ") && l.Contains("sleep"));
	}

	protected void Shared()
	{
		Check("the-shop's-list-has-supplier-connection-and-specialist-once-and-not-the-personal-two", () => Listed("supplier_connection") && Listed("specialist") && !S.startingPerks.Any((StartingPerk p) => p != null && (p.id == "secret_stash" || p.id == "night_eating")), () => State);
		Check("supplier-connection-unlocks-the-four-suppliers-for-the-shop", () => Suppliers.All((string u) => NetworkUpgrade.GetUpgradeById(u)?.IsUnlocked() == true) && Count("card_brewer") == 1, () => string.Join(", ", Suppliers.Select((string u) => u + " " + (NetworkUpgrade.GetUpgradeById(u)?.IsUnlocked().ToString() ?? "?"))) + "; brewer cards " + Count("card_brewer"));
		Check("the-shop's-two-have-one-holder-each", () => Perks.LockReason(2, "supplier_connection") != null && Perks.LockReason(1, "specialist") != null, () => "supplier for seat 2: " + Perks.LockReason(2, "supplier_connection") + "; specialist for seat 1: " + Perks.LockReason(1, "specialist"));
		Check("specialist-is-three-more-slots-for-its-holder", () => Perks.Slots(new string[1] { "specialist" }) == 7, () => "slots with it " + Perks.Slots(new string[1] { "specialist" }));
		Check("the-specialist-prices-count-the-holder's-trade", () => SpecialistHelper.GetPricePercent("RETIRED_GUNSMITH") == 100 && SpecialistHelper.GetPricePercent("RETIRED_RANCHER") > 100 && S.startType == NewGameData.StartType.WATER_MERCHANT, () => "gunsmith " + SpecialistHelper.GetPricePercent("RETIRED_GUNSMITH") + "%, rancher " + SpecialistHelper.GetPricePercent("RETIRED_RANCHER") + "%; the shop's trade " + S.startType);
		// The game keeps smuggler's bays out of containers, a storage bay included: the stash goes to the shop's storage.
		Check("the-secret-stash-is-in-the-shop's-storage", () => !InBay(2).Contains("smuggler_bay_mini") && !InBay(1).Contains("smuggler_bay_mini") && Count("smuggler_bay_mini") == 1, () => "stashes " + Count("smuggler_bay_mini") + " at " + StashWhere() + "; seat 2's bay has " + InBay(2).Count + " item(s)");
		WaitFor("only-the-gunsmith's-calorie-balance-is-low", 20f, () => Perks.LabClockOf(1, Balance) == 200 && Perks.LabClockOf(2, Balance) == -1000, () => Balances);
	}

	protected void AfterNight()
	{
		Check("the-founder-burned-200-and-ate-nothing", () => Perks.LabClockOf(1, Balance) == 0, () => Balances);
		Check("the-gunsmith-ate-in-their-sleep", () => Perks.LabClockOf(2, Balance) > -1000, () => Balances);
	}
}

public sealed class PerkNewH : PerkNewBase
{
	public override string Name => "pc8-h";

	public override BotRole Role => BotRole.Any;

	public override float TimeoutSeconds => 700f;

	protected override void Build()
	{
		HostStart(Founder, Friend);
		Do("the-gunsmith-is-starving", delegate
		{
			Perks.LabClock(2, Balance, -1000);
			return "seat 2's balance is at -1000";
		});
		Shared();
		OpenAndClose();
		Close();
		Ready("ready");
		WaitFor("night", 200f, () => DayNightBotBase.Live && DayNightBotBase.Day == day0 + 1 && DayNightBotBase.State == "MORNING", () => "day " + DayNightBotBase.Day + ", " + DayNightBotBase.State);
		AfterNight();
		Check("the-morning-report-says-who-ate", () => AteInSleep(2) && !AteInSleep(1), () => "night log: " + string.Join(" | ", S.nightLogs ?? new List<string>()));
		End(25f);
	}
}

public sealed class PerkNewB : PerkNewBase
{
	public override string Name => "pc8-b";

	public override BotRole Role => BotRole.Client;

	public override float TimeoutSeconds => 700f;

	protected override void Build()
	{
		ClientStart(Friend, Founder, delegate
		{
			Do("i-pick-a-trade", delegate
			{
				Specs.Pick("GUNSMITH");
				return "asked";
			});
			WaitFor("i-am-the-gunsmith", 60f, () => Specs.Of(Me) == "GUNSMITH", () => "my trade " + (Specs.Of(Me) ?? "-") + "; " + State);
		});
		Shared();
		WaitFor("opened-by-the-founder", 120f, () => DayNightBotBase.State == "OPEN", () => "state " + DayNightBotBase.State);
		WaitFor("closed-by-the-founder", 300f, () => DayNightBotBase.State == "CLOSED", () => "state " + DayNightBotBase.State);
		Delay("past-close-timers", 8f);
		Ready("ready");
		WaitFor("night", 200f, () => DayNightBotBase.Live && DayNightBotBase.Day == day0 + 1 && DayNightBotBase.State == "MORNING", () => "day " + DayNightBotBase.Day + ", " + DayNightBotBase.State);
		AfterNight();
		End(20f);
	}
}
