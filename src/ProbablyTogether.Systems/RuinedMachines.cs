using System;
using System.Reflection;
using HarmonyLib;

namespace ProbablyTogether.Systems;

public sealed class MsgRuinedPopulate
{
	public long id;
}

public sealed class MsgRuinedDismantle
{
	public long machine;

	public long tool;
}

/// Game 1.0.1.5: a ruined machine fills its outer section with random parts the first time a player opens it.
/// Opening is one player's click, so each copy filled it differently. The server fills it once and sends it whole.
/// Dismantling may ask "are you sure?": the question goes to the player who used the tool, and their yes goes
/// back to the server, which dismantles it for every copy.
internal static class RuinedMachines
{
	private const string PopulatedTag = "RUINED_MACHINE_POPULATED_TAG";

	private static readonly MethodInfo findGrid = AccessTools.Method(typeof(RuinedMachineHelper), "FindGrid", new Type[2] { typeof(GameItem), typeof(string) });

	private static bool inited;

	private static bool populating;

	[SystemInit]
	private static void Init()
	{
		if (inited)
		{
			return;
		}
		inited = true;
		Net.On<MsgRuinedPopulate>("ruined.populate", ServerPopulate, null);
		Net.On<MsgRuinedDismantle>("ruined.ask", null, ClientAsk);
		Net.On<MsgRuinedDismantle>("ruined.dismantle", ServerDismantle, null);
	}

	private static bool asking;

	private static void ClientAsk(MsgRuinedDismantle m)
	{
		GameItem machine = Ids.Find(m.machine);
		GameItem tool = Ids.Find(m.tool);
		if (machine == null || tool == null)
		{
			return;
		}
		asking = true;
		try
		{
			RuinedMachineHelper.RequestDismantle(machine, tool);
		}
		finally
		{
			asking = false;
		}
	}

	private static void ServerDismantle(MsgRuinedDismantle m, int from)
	{
		GameItem machine = Ids.Find(m.machine);
		GameItem tool = Ids.Find(m.tool);
		if (machine == null || tool == null || !RuinedMachineHelper.CanDismantleWith(tool, machine))
		{
			return;
		}
		Items.ServerAction("ruined.dismantle", delegate
		{
			RuinedMachineHelper.Dismantle(machine, tool);
		}, from);
		Log.Info("ruined: " + Net.PlayerName(from) + " dismantled " + machine.identifier + "#" + m.machine);
	}

	[HarmonyPatch(typeof(RuinedMachineHelper), "RequestDismantle")]
	private static class AskPatch
	{
		private static bool Prefix(GameItem machine, GameItem tool)
		{
			if (!Net.IsOnline || asking)
			{
				return true;
			}
			// The game asks first when a section is unopened or valuables are left inside.
			bool asks = RuinedMachineHelper.HasUnopenedSection(machine) || RuinedMachineHelper.GetLeftoverValue(machine) > 50;
			if (!asks)
			{
				// Dismantled inside the tool use, which every copy replays the same way.
				return true;
			}
			if (Net.Applying)
			{
				// Replaying another player's tool use: the yes comes later as a server action.
				return false;
			}
			if (Dispatch.InRequest)
			{
				Net.ToPlayer(Net.Requester, "ruined.ask", new MsgRuinedDismantle { machine = Ids.Of(machine), tool = Ids.Of(tool) });
				return false;
			}
			return true;
		}
	}

	[HarmonyPatch(typeof(RuinedMachineHelper), "Dismantle")]
	private static class DismantlePatch
	{
		private static bool Prefix(GameItem machine, GameItem tool)
		{
			if (!Net.IsOnline || Net.Applying || Dispatch.InRequest)
			{
				return true;
			}
			// The asking player's own yes: the server dismantles it.
			Net.ToServer("ruined.dismantle", new MsgRuinedDismantle { machine = Ids.Of(machine), tool = Ids.Of(tool) });
			return false;
		}
	}

	private static void ServerPopulate(MsgRuinedPopulate m, int from)
	{
		GameItem machine = (m != null) ? Ids.Find(m.id) : null;
		if (machine == null || machine.IsTag(PopulatedTag) || !GeneralHelper.IsItemOwned(machine))
		{
			return;
		}
		GameGridInventory grid = findGrid?.Invoke(null, new object[2] { machine, "rm_external_grid" }) as GameGridInventory;
		if (grid == null)
		{
			return;
		}
		Items.ServerAction("ruined.populate", delegate
		{
			populating = true;
			try
			{
				machine.EnableTag(PopulatedTag);
				RuinedMachineHelper.PopulateSection(machine, grid, RuinedMachineHelper.GetSize(machine), false);
			}
			finally
			{
				populating = false;
			}
		}, from);
		Items.BroadcastSubtree(machine, "ruined-populate");
		Log.Info("ruined: " + Net.PlayerName(from) + " opened " + machine.identifier + "#" + m.id + "; filled on the server and sent to every copy");
	}

	[HarmonyPatch(typeof(RuinedMachineHelper), "PopulateSection")]
	private static class PopulatePatch
	{
		private static bool Prefix(GameItem machine, bool isInternal)
		{
			// Inside a request or a replay every copy runs the same seeded use; the machine check repairs any drift.
			if (!Net.IsOnline || isInternal || populating || Net.Applying || Dispatch.InRequest || machine == null)
			{
				return true;
			}
			long id = Ids.Of(machine);
			if (id == 0)
			{
				return true;
			}
			// The window's open callback marked it filled; it is not yet, the server fills it.
			machine.DisableTag(PopulatedTag);
			Net.ToServer("ruined.populate", new MsgRuinedPopulate { id = id });
			return false;
		}
	}
}
