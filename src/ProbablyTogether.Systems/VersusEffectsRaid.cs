using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// Versus: the Revolution's raid, on the target's night. Items are thrown about the shop, what has durability or uses
/// is worn down, and now and then a mod installed in an item breaks the way an overvolted one does. An alarm, cartel
/// protection or the Alert perk stops it; insurance does not.
public static class VersusEffectsRaid
{
	internal const string Service = "rev_raid";

	private const string Red = "9c3738";

	private const string Green = "5c6f46";

	private const int MoveCap = 12;

	internal static int BreakChance = 10;

	public static int Raids;

	public static int RaidsStopped;

	public static int Moved;

	public static int Worn;

	public static int Broken;

	/// Mods the insurer replaced after a raid broke them.
	public static int Replaced;

	internal static string LastLog = "";

	// The game turns the alarm off in HandleInsurance, before the night phase runs: kept here from just before.
	internal static bool AlarmTonight;

	[SystemInit]
	internal static void Init()
	{
		VersusEffects.Register(Service, VersusEffects.Phase.Night, Raid);
	}

	private static string Raid(PlayerStore ps, MsgVsJob job)
	{
		string text = Defence(ps);
		if (text != null)
		{
			RaidsStopped++;
			Log.Info("versus: the raid on our shop was stopped by " + text);
			return "stopped:" + text;
		}
		int worn = Wear();
		int broken = BreakMods();
		int moved = Throw(ps);
		Raids++;
		Worn += worn;
		Broken += broken;
		Moved += moved;
		ps.AddNightLog(Lang.Tr("Revolutionaries trashed your shop in the night."), Red);
		LastLog = Lang.Trf("{0} item(s) thrown about, {1} worn down, {2} mod(s) broken.", moved, worn, broken);
		ps.AddNightLog(LastLog, Red);
		Log.Info("versus: a raid trashed our shop: " + moved + " moved, " + worn + " worn, " + broken + " mod(s) broken");
		return "done";
	}

	/// Cartel protection, the Alert perk, or the alarm at its usual stop rate.
	private static string Defence(PlayerStore ps)
	{
		if (StoreService.GetCartelProtectionService()?.isUsing ?? false)
		{
			ps.AddNightLog(Lang.Tr("The cartel's men turned a raid away from your door."), Green);
			return "cartel";
		}
		if (StartingPerk.IsAlert())
		{
			ps.AddNightLog(Lang.Tr("You woke up to revolutionaries at the door and chased them off."), Green);
			return "alert";
		}
		if (AlarmTonight && RNG.Roll(MachineAlarm.GetAlarmeStopRate() + 1))
		{
			ps.AddNightLog(Lang.Tr("Your alarm scared off a raid in the night."), Green);
			return "alarm";
		}
		return null;
	}

	/// What the raiders touch at all: the shop's own things, not documents, locked, important, hidden or smuggled ones.
	private static bool Touchable(GameItem item)
	{
		if (item == null || !GeneralHelper.IsItemOwned(item))
		{
			return false;
		}
		if (item.IsGameItemType("DOCUMENT") || item.IsGameItemType("MACHINE") || item.IsTag("IMPORTANT_TAG") || item.IsTag("LOCKED_TAG") || item.IsTag("ITEM_BEHIND_LOCK_TAG") || item.IsTag("MODULE_STUCK_TAG"))
		{
			return false;
		}
		if (item.IsRootedInSmugglerBay() || LouToyBoxHelper.IsInsideLouBox(item))
		{
			return false;
		}
		return !(item.parentInventory != null && item.parentInventory.IsInsertLocked() && item.parentInventory.IsRemoveLocked());
	}

	internal static int InstalledMods()
	{
		return Owned().Count(IsInstalledMod);
	}

	private static List<GameItem> Owned()
	{
		EmporiumEntry instance = EmporiumEntry.Instance;
		if (instance == null)
		{
			return new List<GameItem>();
		}
		return instance.GetAllOwnedItems(isBurglary: true, includeAfterhour: false).Where((GameItem i) => i != null).ToList();
	}

	// ---- Wear: 10-30% of the durability or uses left, never the last point

	private static int Wear()
	{
		int num = 0;
		foreach (GameItem item in Owned())
		{
			try
			{
				if (Touchable(item) && WearOne(item))
				{
					num++;
				}
			}
			catch (Exception ex)
			{
				Log.Warn("versus: the raid could not wear " + item.identifier + ": " + ex.Message);
			}
		}
		return num;
	}

	internal static bool CanWear(GameItem item)
	{
		if (item.IsTag("DURABILITY_TAG") && item.IsAlreadyContainFeatureWithId("DURABILITY_TAG") && DurabilityHelper.GetMaxDurability(item) > 0 && DurabilityHelper.GetRealDurability(item) >= 2)
		{
			return true;
		}
		return item.IsTag("USE_COUNT_ITEM_TAG") && item.ReadTagInt("CURRENT_USE_COUNT_INT") >= 2;
	}

	private static bool WearOne(GameItem item)
	{
		if (!CanWear(item))
		{
			return false;
		}
		bool result = false;
		if (item.IsTag("DURABILITY_TAG") && item.IsAlreadyContainFeatureWithId("DURABILITY_TAG") && DurabilityHelper.GetMaxDurability(item) > 0)
		{
			int realDurability = DurabilityHelper.GetRealDurability(item);
			int num = Loss(realDurability);
			if (num > 0)
			{
				DurabilityHelper.ChangeDurability(item, -num);
				result = true;
			}
		}
		if (item.IsTag("USE_COUNT_ITEM_TAG"))
		{
			int num2 = Loss(item.ReadTagInt("CURRENT_USE_COUNT_INT"));
			if (num2 > 0)
			{
				UseCountHelper.Use(item, num2);
				result = true;
			}
		}
		return result;
	}

	private static int Loss(int left)
	{
		if (left < 2)
		{
			return 0;
		}
		return Math.Min(left - 1, Math.Max(1, left * RNG.GetRandomInt(10, 30) / 100));
	}

	// ---- Mods installed in an item: each breaks one time in ten, into a ruined module

	private static int BreakMods()
	{
		int num = 0;
		PlayerStore store = Game.Store;
		bool flag = StoreService.GetInsuranceService()?.isUsing ?? false;
		foreach (GameItem item in Owned().Where(IsInstalledMod).ToList())
		{
			if (!RNG.Roll(BreakChance))
			{
				continue;
			}
			try
			{
				string displayName = item.GetDisplayName();
				string identifier = item.identifier;
				GameInventory parentInventory = item.parentInventory;
				// As an overvolted module breaks in the game.
				item.Destroy();
				GameItem gameItem = ItemSpawner.Spawn("system_module_ruined");
				if (gameItem != null)
				{
					GeneralHelper.SetItemOwned(gameItem);
					GraphUtils.TryAcceptAll(parentInventory, gameItem);
					if (gameItem.parentInventory == null)
					{
						GraphUtils.EmporiumTryAdd(gameItem);
					}
				}
				num++;
				Log.Info("versus: the raid broke a mod: " + displayName);
				if (flag && store != null)
				{
					// Insured: a new one of the same mod on the counter at the next opening.
					VersusEffects.Replace(identifier, 0);
					store.AddNightLog(Lang.Trf("Your insurer replaces the broken {0}; it will be on your counter in the morning.", displayName), "5c6f46");
					Replaced++;
				}
			}
			catch (Exception ex)
			{
				Log.Warn("versus: the raid could not break a mod: " + ex.Message);
			}
		}
		return num;
	}

	internal static bool IsInstalledMod(GameItem item)
	{
		if (!Touchable(item) || !item.IsTag("MODULE_TAG") || item.identifier == "system_module_ruined" || item.identifier == "system_module_corrupt" || item.parentInventory == null)
		{
			return false;
		}
		GameItem parentItem = item.parentInventory.GetParentItem();
		if (parentItem != null && !parentItem.IsGameItemType("CONTAINER_TAG"))
		{
			return !parentItem.IsRootedInSmugglerBay();
		}
		return false;
	}

	// ---- Thrown about: a share of the loose items to another place in the shop

	private static int Throw(PlayerStore ps)
	{
		List<GameItem> list = Movable(ps);
		List<GameInventory> list2 = Places();
		if (list.Count == 0 || list2.Count == 0)
		{
			return 0;
		}
		int num = Math.Min(MoveCap, Math.Min(list.Count, RNG.GetRandomInt(Math.Max(1, list.Count / 4), Math.Max(1, list.Count / 2))));
		int num2 = 0;
		while (num2 < num && list.Count > 0)
		{
			int randomInt = RNG.GetRandomInt(0, list.Count - 1);
			GameItem gameItem = list[randomInt];
			list.RemoveAt(randomInt);
			try
			{
				if (ThrowOne(gameItem, list2))
				{
					num2++;
				}
			}
			catch (Exception ex)
			{
				Log.Warn("versus: the raid could not move " + gameItem.identifier + ": " + ex.Message);
			}
		}
		return num2;
	}

	private static bool ThrowOne(GameItem item, List<GameInventory> places)
	{
		if (item.parentInventory == null || item.unitCount < 1 || item.MaxNumRemove() < item.unitCount)
		{
			return false;
		}
		GameInventory parentInventory = item.parentInventory;
		foreach (GameInventory item2 in places.OrderBy((GameInventory _) => RNG.GetRandomInt(0, 1000)))
		{
			if (item2 == parentInventory || GraphUtils.FindParentEquals(item2, item) || !GraphUtils.CanAccept(item2, item))
			{
				continue;
			}
			int unitCount = item.unitCount;
			if (GraphUtils.TryAcceptAll(item2, item) < unitCount)
			{
				return true;
			}
		}
		return false;
	}

	/// Loose things: in storage, on the back counter or in the showcase, or inside a container there.
	internal static List<GameItem> Movable(PlayerStore ps)
	{
		EmporiumEntry instance = EmporiumEntry.Instance;
		List<GameItem> list = new List<GameItem>();
		if (instance == null || ps == null)
		{
			return list;
		}
		HashSet<GameInventory> hashSet = new HashSet<GameInventory> { instance.invElement, instance.backInvinvElement, instance.showcaseElement };
		foreach (GameItem item in Owned())
		{
			bool flag;
			try
			{
				flag = Touchable(item) && ps.IsEligibleForRepo(item) && item.parentInventory != null && (hashSet.Contains(item.parentInventory) || IsContainerInventory(item.parentInventory, instance));
			}
			catch
			{
				flag = false;
			}
			if (flag)
			{
				list.Add(item);
			}
		}
		return list;
	}

	private static bool IsContainerInventory(GameInventory inv, EmporiumEntry e)
	{
		GameItem parentItem = inv.GetParentItem();
		if (parentItem != null && parentItem != e.trashcan && parentItem.IsGameItemType("CONTAINER_TAG"))
		{
			return Touchable(parentItem);
		}
		return false;
	}

	/// Where things land: storage, the back counter, or a container in the shop (not the trash can).
	private static List<GameInventory> Places()
	{
		EmporiumEntry instance = EmporiumEntry.Instance;
		List<GameInventory> list = new List<GameInventory>();
		if (instance == null)
		{
			return list;
		}
		if (instance.invElement != null)
		{
			list.Add(instance.invElement);
		}
		if (instance.backInvinvElement != null)
		{
			list.Add(instance.backInvinvElement);
		}
		foreach (GameItem item in Owned())
		{
			if (item == instance.trashcan || !item.IsGameItemType("CONTAINER_TAG") || !Touchable(item))
			{
				continue;
			}
			PixelWindow contentWindow = item.contentWindow;
			if (((contentWindow == null) ? null : contentWindow.child) is GameInventory gameInventory && !gameInventory.IsInsertLocked() && !list.Contains(gameInventory))
			{
				list.Add(gameInventory);
			}
		}
		return list;
	}

}

[HarmonyPatch(typeof(PlayerStore), "HandleInsurance")]
internal static class VersusRaidAlarmPatch
{
	private static void Prefix(PlayerStore __instance)
	{
		if (Net.Versus)
		{
			VersusEffectsRaid.AlarmTonight = __instance.isSecurityAlarmActive;
		}
	}
}
