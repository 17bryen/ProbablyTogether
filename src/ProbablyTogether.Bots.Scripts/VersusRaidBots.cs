using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyTogether.Systems;

namespace ProbablyTogether.Bots.Scripts;

/// Versus raid: the host is the target and a player the buyer. The host's shop has an unarmed security alarm with an
/// overclock and a performance module in it. Night 1 the hired raid trashes the insured, unprotected shop: items move,
/// a worn item loses 10-30% of what it had left, both mods break and the insurer puts a new one of each on the counter.
/// Night 2 a second raid (queued on the target's copy, as the service is on its weekly cooldown for the buyer) meets
/// cartel protection and is stopped. Night 3 a third raid (queued the same way) meets the alarm, armed with the
/// replacement mods in it for a stop chance of 100, and is stopped.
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

	public override float TimeoutSeconds => 1200f;

	private int wornId;

	private int wornBefore;

	private int alarmId;

	private readonly List<string> modKinds = new List<string>();

	private readonly Dictionary<string, int> looseBefore = new Dictionary<string, int>();

	// The alarm's module bay takes universal and alarm modules; these two are universal, with no neighbour effects:
	// performance +36 and +16, a stop rate of 50 + 52 = 102, so RNG.Roll(103) always passes.
	private static readonly string[] AlarmMods = new string[2] { "system_module_overclock", "system_module_performance" };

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

	private GameItem Alarm()
	{
		GameItem gameItem = Find(alarmId);
		if (gameItem == null || gameItem.identifier != "security_alarm")
		{
			gameItem = MachineAlarm.FindAlarmeItem();
		}
		return gameItem;
	}

	private static GameGridInventory Bay(GameItem alarm)
	{
		if (alarm == null)
		{
			return null;
		}
		try
		{
			return MachineHelper.GetModuleInv(alarm);
		}
		catch
		{
			return null;
		}
	}

	/// Owned mods of this kind that are not installed anywhere: the insurer's replacements land here.
	private static int Loose(string kind)
	{
		EmporiumEntry instance = EmporiumEntry.Instance;
		if (instance == null)
		{
			return 0;
		}
		return instance.GetAllOwnedItems().Count((GameItem i) => i != null && i.identifier == kind && !VersusEffectsRaid.IsInstalledMod(i));
	}

	private int Was(string kind)
	{
		if (!looseBefore.TryGetValue(kind, out var value))
		{
			return 0;
		}
		return value;
	}

	private static int OnCounter(string kind)
	{
		GameGridInventory gameGridInventory = (EmporiumEntry.Instance == null) ? null : EmporiumEntry.Instance.frontInvinvElement;
		if (gameGridInventory == null)
		{
			return 0;
		}
		return gameGridInventory.childItems.Count((GameItem i) => i != null && i.identifier == kind);
	}

	/// Puts a mod into the alarm's bay as a player would drop it in: the bay takes only owned modules.
	private static bool Install(GameItem alarm, GameItem module)
	{
		GameGridInventory gameGridInventory = Bay(alarm);
		if (gameGridInventory == null || module == null)
		{
			return false;
		}
		GeneralHelper.SetItemOwned(module, true);
		GraphUtils.TryAcceptAll(gameGridInventory, module);
		return module.parentInventory == gameGridInventory;
	}

	/// The bay's effect as the night's machine cycle works it out (MachineHelper.OnMachineActioned).
	private static void Recompute(GameItem alarm)
	{
		GameGridInventory gameGridInventory = Bay(alarm);
		if (gameGridInventory != null)
		{
			ModuleEffectHelper.ComputeAllModuleTempStat(gameGridInventory.childItems);
			ModuleHelper.ComputeModuleEffect(gameGridInventory, null, alarm);
			ModuleHelper.ApplyBasicModuleEffect(gameGridInventory, null, alarm);
		}
	}

	private static int StopRate(GameItem alarm)
	{
		if (alarm != null)
		{
			return MachineAlarm.GetAlarmeStopRate(alarm);
		}
		return 0;
	}

	private string AlarmState()
	{
		GameItem gameItem = Alarm();
		GameGridInventory gameGridInventory = Bay(gameItem);
		return "alarm " + ((gameItem == null) ? "none" : ("#" + gameItem.uniqueId + (GeneralHelper.IsItemOwned(gameItem) ? " owned" : " not owned") + ", found " + (MachineAlarm.FindAlarmeItem() == gameItem) + ", stop rate " + StopRate(gameItem) + ", bay [" + ((gameGridInventory == null) ? "none" : string.Join(", ", gameGridInventory.childItems.Select((GameItem i) => i.identifier))) + "]")) + ", armed " + DayNightBotBase.Ps.isSecurityAlarmActive + ", installed mods " + VersusEffectsRaid.InstalledMods();
	}

	protected override void Build()
	{
		WaitFor("lobby-open", 60f, () => Net.Versus && Net.LinkHost && ProbablyTogether.Server.Listening && Versus.Rules != null, () => Where);
		SoloChecks();
		WaitFor("both-shops-on-the-board", 240f, () => Versus.Board.Count == 2 && Versus.Board.All((VsRow r) => r.spec.Length > 0), () => Where);
		Check("no-alert-perk", () => !StartingPerk.IsAlert(), () => Rx);
		Do("an-unarmed-alarm-with-two-mods", delegate
		{
			if (MachineAlarm.FindAlarmeItem() != null)
			{
				return "the shop already has an alarm: " + AlarmState();
			}
			// As the game builds one for a shop: the alarm with its instruction note, no battery, so it does not arm.
			GameItem gameItem = PreBuiltItemHelper.CreateAlarm();
			if (gameItem == null)
			{
				return "the game built no alarm";
			}
			GeneralHelper.SetItemOwned(gameItem, true);
			foreach (GameItem item in GraphUtils.FindAllChildrenType<GameItem>(gameItem))
			{
				GeneralHelper.SetItemOwned(item, true);
			}
			GraphUtils.EmporiumTryAdd(gameItem);
			if (gameItem.parentInventory == null)
			{
				return "the alarm did not fit in the shop";
			}
			alarmId = gameItem.uniqueId;
			List<string> list = new List<string>();
			foreach (string kind in AlarmMods)
			{
				GameItem module = ItemSpawner.Spawn(kind);
				if (module == null)
				{
					list.Add("no item '" + kind + "'");
				}
				else if (!Install(gameItem, module))
				{
					list.Add(kind + " did not fit");
					module.Destroy();
				}
			}
			Recompute(gameItem);
			return ((list.Count > 0) ? (string.Join(", ", list) + "; ") : "") + AlarmState();
		});
		Check("the-alarm-holds-two-installed-mods", delegate
		{
			GameGridInventory gameGridInventory = Bay(Alarm());
			return Alarm() != null && MachineAlarm.FindAlarmeItem() == Alarm() && gameGridInventory != null && AlarmMods.All((string k) => gameGridInventory.childItems.Any((GameItem i) => i.identifier == k && VersusEffectsRaid.IsInstalledMod(i)));
		}, () => AlarmState());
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
			modKinds.Clear();
			looseBefore.Clear();
			foreach (GameItem item in EmporiumEntry.Instance.GetAllOwnedItems(isBurglary: true, includeAfterhour: false).Where((GameItem i) => i != null && VersusEffectsRaid.IsInstalledMod(i)))
			{
				modKinds.Add(item.identifier);
			}
			foreach (string kind in modKinds.Distinct())
			{
				looseBefore[kind] = Loose(kind);
			}
			StoreService cartelProtectionService = StoreService.GetCartelProtectionService();
			if (cartelProtectionService != null)
			{
				cartelProtectionService.isUsing = false;
			}
			return "day " + StoreStation.Instance.dayCounter + ", movable " + VersusEffectsRaid.Movable(DayNightBotBase.Ps).Count + ", mods [" + string.Join(", ", modKinds) + "]; " + AlarmState();
		});
		Check("mods-to-break-and-the-alarm-is-off", () => modsBefore >= 2 && modKinds.Count == modsBefore && !DayNightBotBase.Ps.isSecurityAlarmActive && StopRate(Alarm()) + 1 >= 100, () => "mods before " + modsBefore + " [" + string.Join(", ", modKinds) + "]; " + AlarmState());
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
		Check("insurance-replaced-every-broken-mod", () => modsBefore >= 2 && VersusEffectsRaid.Broken == modsBefore && VersusEffectsRaid.Replaced == VersusEffectsRaid.Broken && VersusEffectsRaid.InstalledMods() == 0, () => "mods before " + modsBefore + ", broken " + VersusEffectsRaid.Broken + ", replaced " + VersusEffectsRaid.Replaced + "; " + AlarmState());
		Check("the-alarm-bay-holds-ruined-mods", delegate
		{
			GameGridInventory gameGridInventory = Bay(Alarm());
			return gameGridInventory != null && gameGridInventory.childItems.Count((GameItem i) => i.identifier == "system_module_ruined") == modsBefore;
		}, () => AlarmState());
		Check("the-insurer's-mods-wait-for-the-morning", () => VersusEffects.ReplacementsWaiting == modsBefore, () => "waiting " + VersusEffects.ReplacementsWaiting);
		Do("open-to-get-them", delegate
		{
			if (DayNightBotBase.Ps.storeState.ToString() == "MORNING")
			{
				StoreShutterButton.Instance.OpenShutter();
			}
			return "state " + DayNightBotBase.Ps.storeState.ToString();
		});
		WaitFor("the-insurer's-mods-are-on-the-counter", 30f, () => VersusEffects.ReplacementsWaiting == 0 && VersusEffects.ReplacementsDelivered >= modsBefore, () => "waiting " + VersusEffects.ReplacementsWaiting + ", delivered " + VersusEffects.ReplacementsDelivered);
		Check("a-new-mod-of-each-kind-is-ours", () => modKinds.Distinct().All((string k) => Loose(k) - Was(k) >= modKinds.Count((string m) => m == k)), () => string.Join(", ", modKinds.Distinct().Select((string k) => k + ": loose " + Loose(k) + " (was " + Was(k) + "), on the counter " + OnCounter(k))));
		WaitFor("the-night-log-says-the-insurer-replaced-them", 60f, () => InReport("Your insurer replaces the broken"), () => string.Join(" | ", DayNightBotBase.NightReport()));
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
		Do("the-insurers-mods-into-the-alarm", delegate
		{
			GameItem gameItem = Alarm();
			GameGridInventory gameGridInventory = Bay(gameItem);
			if (gameGridInventory == null)
			{
				return "no alarm bay; " + AlarmState();
			}
			// The ruined ones out to storage, the replacements from the counter in.
			foreach (GameItem item in gameGridInventory.childItems.Where((GameItem i) => i.identifier == "system_module_ruined").ToList())
			{
				GraphUtils.EmporiumTryAdd(item);
				if (item.parentInventory == gameGridInventory)
				{
					item.Destroy();
				}
			}
			List<string> list = new List<string>();
			foreach (string kind in AlarmMods)
			{
				GameItem module = EmporiumEntry.Instance.GetAllOwnedItems().FirstOrDefault((GameItem i) => i != null && i.identifier == kind && i.parentInventory != gameGridInventory && !VersusEffectsRaid.IsInstalledMod(i));
				string text = "replacement";
				if (module == null)
				{
					module = ItemSpawner.Spawn(kind);
					text = "spawned";
				}
				bool flag = Install(gameItem, module);
				list.Add(kind + " " + text + (flag ? " in" : " did not fit"));
				if (!flag && module != null && module.parentInventory == null)
				{
					module.Destroy();
				}
			}
			Recompute(gameItem);
			return string.Join(", ", list) + "; " + AlarmState();
		});
		Do("arm-the-alarm-cartel-off-and-a-third-raid", delegate
		{
			GameItem gameItem = Alarm();
			// Armed as the game arms it: a battery to draw from (MachineAlarm's cycle end) and the night's flag that
			// HandleInsurance reads and clears, set here too in case the machine cycle runs after it.
			string text = "no battery slot";
			GameSlotInventory gameSlotInventory = (gameItem == null) ? null : MachineHelper.GetBatterySlot(gameItem);
			if (gameSlotInventory != null && gameSlotInventory.childItems.Count == 0)
			{
				GameItem battery = PreBuiltItemHelper.EnergyCredit(50);
				GeneralHelper.SetItemOwned(battery, true);
				GraphUtils.TryAcceptAll(gameSlotInventory, battery);
				text = (battery.parentInventory == gameSlotInventory) ? "battery in" : "battery did not fit";
				if (battery.parentInventory == null)
				{
					battery.Destroy();
				}
			}
			DayNightBotBase.Ps.isSecurityAlarmActive = true;
			StoreService cartelProtectionService = StoreService.GetCartelProtectionService();
			if (cartelProtectionService != null)
			{
				cartelProtectionService.isUsing = false;
			}
			VersusFixer.KeepJob(new MsgVsJob
			{
				id = Versus.Rules.run + "-bot-raid-3",
				service = "rev_raid",
				lobbyDay = Versus.Rules.lobbyDay
			});
			return text + ", jobs " + VersusFixer.Jobs.Count + "; " + AlarmState();
		});
		Check("the-alarm-stops-for-certain", () => !(StoreService.GetCartelProtectionService()?.isUsing ?? false) && !StartingPerk.IsAlert() && DayNightBotBase.Ps.isSecurityAlarmActive && MachineAlarm.FindAlarmeItem() == Alarm() && MachineAlarm.GetAlarmeStopRate() + 1 >= 100 && VersusFixer.Jobs.Any((MsgVsJob j) => j.service == "rev_raid"), () => AlarmState() + "; " + Rx);
		CloseAndGoToBed("night3");
		WaitFor("the-alarm-stopped-the-raid", 120f, () => VersusEffectsRaid.RaidsStopped == 2, () => Rx);
		Check("the-alarm-was-armed-and-nothing-more-was-trashed", () => VersusEffectsRaid.AlarmTonight && VersusEffectsRaid.Raids == 1 && VersusEffects.LastOutcome == "rev_raid: stopped:alarm", () => Rx);
		WaitFor("the-night-log-says-the-alarm-stopped-it", 60f, () => InReport("Your alarm scared off a raid"), () => string.Join(" | ", DayNightBotBase.NightReport()));
	}
}

public sealed class VersusRaidB : VersusRaidBase
{
	public override string Name => "vs-rab";

	public override float TimeoutSeconds => 1200f;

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
					storeReputation.SetReputation(60);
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
		CloseAndGoToBed("night3");
		WaitFor("the-third-night-ran", 120f, () => Versus.NightsRun == 3, () => Rx);
	}
}
