using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ProbablyTogether.UI;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProbablyTogether.Systems;

/// Rival Shops with Uniquely Qualified: a trade is one player's across the run. In every other shop its machines
/// stay locked, and Joe Wild does not open its trade groups. Apprentice and Rock Bottom are everyone's.
public static class VersusTrades
{
	private static readonly HashSet<PixelWindow> lockedByUs = new HashSet<PixelWindow>();

	private static float nextLook;

	internal static int Locked => lockedByUs.Count;

	internal static int WildRefusals;

	/// The run's trades are exclusive and this copy's own shop is up.
	internal static bool Active => Net.Versus && Versus.Rules != null && Versus.Rules.ownTrades && Game.ShopLoaded && Game.Store != null;

	private static string Mine()
	{
		PlayerStore store = Game.Store;
		return (store != null) ? store.startType.ToString() : "";
	}

	/// The other shop of the run whose player holds this trade, or null. Players who stopped hold nothing.
	internal static VsRow Holder(string trade)
	{
		if (Versus.Rules == null || !Versus.Rules.ownTrades || string.IsNullOrEmpty(trade) || Specs.Shareable(trade))
		{
			return null;
		}
		foreach (VsRow item in Versus.RunRows)
		{
			if (item != null && item.player != Net.LocalPlayer && !item.retired && string.Equals(item.spec, trade, StringComparison.OrdinalIgnoreCase))
			{
				return item;
			}
		}
		return null;
	}

	/// The trades a shop of this run may still start with: those nobody else in it has, Rock Bottom included.
	internal static List<string> FreeTrades()
	{
		return (from s in ServerMode.PlayableScenarioList()
			where Holder(s.Key) == null
			select s.Key).ToList();
	}

	/// Why this copy's player cannot run this machine (null: they can).
	internal static string MachineRefusal(GameItem item)
	{
		if (item == null || !Active)
		{
			return null;
		}
		string text = Specs.TradeOfMachine(item.identifier);
		if (text == null || string.Equals(text, Mine(), StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		VsRow vsRow = Holder(text);
		return (vsRow == null) ? null : Lang.Trf("Only {0} can use this: they are this run's {1}.", Kit.Name(vsRow.name), Lang.Tr(TradeVisits.Word(text)));
	}

	/// Why this copy's player cannot buy this Joe Wild entry (null: they can). An entry of a trade group is its
	/// trades' own: closed when another player of the run holds one of them and this shop holds none.
	internal static string WildRefusal(string upgradeId)
	{
		if (upgradeId == null || !Active)
		{
			return null;
		}
		List<string> list = new List<string>();
		if (SpecialistHelper.UpgradeGroups.TryGetValue(upgradeId, out var value) && SpecialistHelper.GroupOwners.TryGetValue(value, out var value2))
		{
			list.AddRange(value2.Select((NewGameData.StartType t) => t.ToString()));
		}
		string text = Specs.WildTrade(upgradeId);
		if (text != null && !list.Contains(text))
		{
			list.Add(text);
		}
		string mine = Mine();
		if (list.Count == 0 || list.Any((string t) => string.Equals(t, mine, StringComparison.OrdinalIgnoreCase)))
		{
			return null;
		}
		foreach (string item in list)
		{
			VsRow vsRow = Holder(item);
			if (vsRow != null)
			{
				return Lang.Trf("{0} is this run's {1}: only they can buy this.", Kit.Name(vsRow.name), Lang.Tr(TradeVisits.Word(item)));
			}
		}
		return null;
	}

	[SystemTick]
	private static void Tick()
	{
		float realtimeSinceStartup = Time.realtimeSinceStartup;
		if (realtimeSinceStartup < nextLook)
		{
			return;
		}
		nextLook = realtimeSinceStartup + 1f;
		try
		{
			if (!Active)
			{
				Release();
				return;
			}
			Look();
		}
		catch (Exception ex)
		{
			if (Log.Allow("versus|trades", 30000L, out var skipped))
			{
				Log.Warn("versus: locking the run's other trades threw" + Log.More(skipped) + ": " + ex.Message);
			}
		}
	}

	/// Machines of another player's trade stay locked, as the game locks a container; the rest open again.
	private static void Look()
	{
		int count = lockedByUs.Count;
		foreach (GameItem item in Items.All())
		{
			PixelWindow pixelWindow = item?.contentWindow;
			if (pixelWindow == null)
			{
				continue;
			}
			bool flag = GeneralHelper.IsItemOwned(item) && MachineRefusal(item) != null;
			if (flag && !pixelWindow.isLocked)
			{
				pixelWindow.Lock();
				lockedByUs.Add(pixelWindow);
			}
			else if (!flag && pixelWindow.isLocked && lockedByUs.Remove(pixelWindow))
			{
				pixelWindow.Unlock();
			}
		}
		lockedByUs.RemoveWhere((PixelWindow w) => w == null);
		if (lockedByUs.Count != count)
		{
			Log.Info("versus: " + lockedByUs.Count + " machine(s) of other players' trades locked in our shop");
		}
	}

	private static void Release()
	{
		if (lockedByUs.Count == 0)
		{
			return;
		}
		foreach (PixelWindow item in lockedByUs)
		{
			try
			{
				if (item != null && item.isLocked)
				{
					item.Unlock();
				}
			}
			catch
			{
			}
		}
		lockedByUs.Clear();
	}

	private static readonly FieldInfo frameField = AccessTools.Field(typeof(WildNetworkUI), "frame");

	/// Joe Wild's list: an entry another player's trade holds shows why, and cannot be bought.
	internal static void ShowInfo(string id)
	{
		string text = WildRefusal(id);
		if (text == null || !(frameField?.GetValue(null) is WildNetworkFrame wildNetworkFrame))
		{
			return;
		}
		if ((Object)(object)wildNetworkFrame.infoMessage != (Object)null)
		{
			wildNetworkFrame.infoMessage.text = text;
			wildNetworkFrame.infoMessage.color = WildNetworkStyle.INFO_WARNING;
			wildNetworkFrame.infoMessage.gameObject.SetActive(true);
		}
		if ((Object)(object)wildNetworkFrame.useButton != (Object)null)
		{
			wildNetworkFrame.useButton.interactable = false;
		}
	}
}

[HarmonyPatch(typeof(LockHelper), "CreateLockerContainerTooltip")]
internal static class VersusTradesTooltipPatch
{
	private static void Postfix(RichTextBuilder builder, GameItem item)
	{
		try
		{
			string text = (builder != null) ? VersusTrades.MachineRefusal(item) : null;
			if (text != null)
			{
				builder.AddLine(text, true, RenderHandler.ColorPalette.LightRed);
			}
		}
		catch
		{
		}
	}
}

[HarmonyPatch]
internal static class VersusTradesWildInfoPatch
{
	private static readonly MethodBase target = AccessTools.Method(typeof(WildNetworkUI), "ShowInfo", new Type[1] { typeof(string) }, (Type[])null);

	private static bool Prepare()
	{
		return target != null;
	}

	private static MethodBase TargetMethod()
	{
		return target;
	}

	private static void Postfix(string id)
	{
		try
		{
			VersusTrades.ShowInfo(id);
		}
		catch
		{
		}
	}
}

[HarmonyPatch]
internal static class VersusTradesWildBuyPatch
{
	private static readonly MethodBase target = AccessTools.Method(typeof(WildNetworkUI), "OnUseClicked", Type.EmptyTypes, (Type[])null);

	private static bool Prepare()
	{
		return target != null;
	}

	private static MethodBase TargetMethod()
	{
		return target;
	}

	[HarmonyPriority(Priority.High)]
	private static bool Prefix()
	{
		try
		{
			string text = Economy.SelectedUpgrade();
			string text2 = VersusTrades.WildRefusal(text);
			if (text2 == null)
			{
				return true;
			}
			VersusTrades.WildRefusals++;
			Notices.Show(text2, "versus");
			Log.Info("versus: Joe Wild's " + text + " refused: another player of the run holds its trade");
			return false;
		}
		catch
		{
			return true;
		}
	}
}
