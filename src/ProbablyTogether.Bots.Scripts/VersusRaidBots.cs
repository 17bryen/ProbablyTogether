using System;
using System.Linq;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Versus raid: the host is the target and a player the buyer. Night 1 the hired raid trashes the unprotected shop:
/// items move, a worn item loses 10-30% of what it had left. Night 2 a second raid (queued on the target's copy, as the
/// service is on its weekly cooldown for the buyer) meets cartel protection and is stopped.
public abstract class VersusRaidBase : VersusEffectsBase
{
	protected static string Rx => "raid: raids " + VersusEffectsRaid.Raids + ", stopped " + VersusEffectsRaid.RaidsStopped + ", moved " + VersusEffectsRaid.Moved + ", worn " + VersusEffectsRaid.Worn + ", broken " + VersusEffectsRaid.Broken + ", alarm tonight " + VersusEffectsRaid.AlarmTonight + ", log '" + VersusEffectsRaid.LastLog + "'; " + Fx;

	protected static bool InReport(string text)
	{
		return DayNightBotBase.NightReport().Any((string l) => l.Contains(text));
	}
}

public sealed class VersusRaidHost : VersusRaidBase
{
	private int modsBefore;

	public override string Name => "vs-rah";

	public override float TimeoutSeconds => 900f;

	private int wornId;

	private int wornBefore;

	private static GameItem Find(int id)
	{
		try
		{
			return EmporiumEntry.Instance.FindItemByUniqueID(id);
		}
		catch
		{
			return null;
		}
	}

	private static int Left(GameItem item)
	{
		if (item == null)
		{
			return -1;
		}
		if (item.IsTag("DURABILITY_TAG"))
		{
			return DurabilityHelper.GetRealDurability(item);
		}
		return item.ReadTagInt("CURRENT_USE_COUNT_INT");
	}

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		Check("no-alert-perk", () => !StartingPerk.IsAlert(), () => Rx);
		Do("past-our-first-days-no-defences", delegate
		{
			StoreStation.Instance.dayCounter = 4;
			DayNightBotBase.Ps.isSecurityAlarmActive = false;
			// Insured, and every mod breaks: each broken one must come back on the counter.
			StoreService insuranceService = StoreService.GetInsuranceService();
			if (insuranceService != null)
			{
				insuranceService.unlocked = true;
				insuranceService.isUsing = true;
			}
			VersusEffectsRaid.BreakChance = 100;
			modsBefore = VersusEffectsRaid.InstalledMods();
			StoreService cartelProtectionService = StoreService.GetCartelProtectionService();
			if (cartelProtectionService != null)
			{
				cartelProtectionService.isUsing = false;
			}
			return "day " + StoreStation.Instance.dayCounter + ", movable " + VersusEffectsRaid.Movable(DayNightBotBase.Ps).Count;
		});
		Do("an-item-to-wear", delegate
		{
			GameItem gameItem = VersusEffectsRaid.Movable(DayNightBotBase.Ps).Where(VersusEffectsRaid.CanWear).FirstOrDefault();
			string text = "had one";
			if (gameItem == null)
			{
				gameItem = VersusEffectsRaid.Movable(DayNightBotBase.Ps).OrderBy((GameItem i) => (i.unitCount != 1) ? 1 : 0).FirstOrDefault();
				if (gameItem == null)
				{
					return "nothing movable to seed";
				}
				DurabilityHelper.InitItemWithDurability(gameItem, 100);
				text = "seeded";
			}
			wornId = gameItem.uniqueId;
			wornBefore = Left(gameItem);
			return text + ": " + gameItem.identifier + " #" + wornId + ", left " + wornBefore;
		});
		Check("something-to-move-and-wear", () => VersusEffectsRaid.Movable(DayNightBotBase.Ps).Count > 0 && wornBefore >= 2, () => "movable " + VersusEffectsRaid.Movable(DayNightBotBase.Ps).Count + ", worn item left " + wornBefore + "; " + Rx);
		WaitFor("a-raid-is-hired-against-us", 120f, () => VersusFixer.Jobs.Any((MsgVsJob j) => j.service == "rev_raid"), () => Rx);
		CloseAndGoToBed("night1");
		WaitFor("the-raid-trashed-our-shop", 120f, () => VersusEffectsRaid.Raids == 1 && VersusEffectsRaid.RaidsStopped == 0, () => Rx);
		Check("items-were-thrown-about", () => VersusEffectsRaid.Moved >= 1, () => Rx);
		Check("the-item-lost-10-to-30-percent", delegate
		{
			int num = Left(Find(wornId));
			return VersusEffectsRaid.Worn >= 1 && num >= 1 && num < wornBefore && num >= wornBefore - Math.Max(1, wornBefore * 30 / 100);
		}, () => "#" + wornId + " left " + Left(Find(wornId)) + " (was " + wornBefore + "); " + Rx);
		Check("insurance-replaced-every-broken-mod", () => VersusEffectsRaid.Broken == modsBefore && VersusEffectsRaid.Replaced == VersusEffectsRaid.Broken, () => "mods before " + modsBefore + ", broken " + VersusEffectsRaid.Broken + ", replaced " + VersusEffectsRaid.Replaced);
		Do("mods-break-rarely-again", delegate
		{
			VersusEffectsRaid.BreakChance = 10;
			return "break chance 10";
		});
		Check("reported-done", () => VersusEffects.LastOutcome == "rev_raid: done", () => Rx);
		WaitFor("the-night-log-says-so", 60f, () => InReport("Revolutionaries trashed your shop"), () => string.Join(" | ", DayNightBotBase.NightReport()));
		Do("cartel-protection-and-a-second-raid", delegate
		{
			StoreService cartelProtectionService = StoreService.GetCartelProtectionService();
			if (cartelProtectionService == null)
			{
				return "no cartel protection service";
			}
			cartelProtectionService.isUsing = true;
			VersusFixer.KeepJob(new MsgVsJob
			{
				id = Versus.Rules.run + "-bot-raid-2",
				service = "rev_raid",
				lobbyDay = Versus.Rules.lobbyDay
			});
			return "cartel on, jobs " + VersusFixer.Jobs.Count;
		});
		Check("the-second-raid-is-queued", () => (StoreService.GetCartelProtectionService()?.isUsing ?? false) && VersusFixer.Jobs.Any((MsgVsJob j) => j.service == "rev_raid"), () => Rx);
		CloseAndGoToBed("night2");
		WaitFor("the-cartel-stopped-the-raid", 120f, () => VersusEffectsRaid.RaidsStopped == 1, () => Rx);
		Check("nothing-more-was-trashed", () => VersusEffectsRaid.Raids == 1 && VersusEffects.LastOutcome == "rev_raid: stopped:cartel", () => Rx);
		WaitFor("the-night-log-says-the-cartel-stopped-it", 60f, () => InReport("turned a raid away"), () => string.Join(" | ", DayNightBotBase.NightReport()));
	}
}

public sealed class VersusRaidB : VersusRaidBase
{
	public override string Name => "vs-rab";

	public override float TimeoutSeconds => 900f;

	protected override void Build()
	{
		WaitFor("joined-a-versus-run", 90f, () => Net.Versus && Net.Link == ProbablyTogether.Role.Client && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		Do("cash-and-standing", delegate
		{
			DayNightBotBase.Ps.playerCash = 20000;
			foreach (StoreReputation storeReputation in DayNightBotBase.Ps.storeReputations)
			{
				if (storeReputation.factionId == VersusFixer.Revolution)
				{
					storeReputation.influence = 60;
				}
			}
			return Rx;
		});
		WaitFor("the-rival-is-past-its-first-days", 120f, () => (Rival?.day ?? 0) >= 4, () => Rx);
		Do("hire-a-raid", () => VersusFixer.Hire("rev_raid", Rival.player) ?? "sent");
		WaitFor("the-fixer-took-the-raid", 30f, () => VersusFixer.HiresOk == 1, () => Rx);
		Check("paid-for-it", () => DayNightBotBase.Ps.playerCash == 18500, () => Rx);
		CloseAndGoToBed("night1");
		WaitFor("told-the-raid-is-done", 120f, () => VersusEffects.LastOutcome == "buyer: done", () => Rx);
		CloseAndGoToBed("night2");
		WaitFor("the-second-night-ran", 120f, () => Versus.NightsRun == 2, () => Rx);
	}
}
