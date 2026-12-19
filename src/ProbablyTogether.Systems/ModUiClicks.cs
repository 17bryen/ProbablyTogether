using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;

namespace ProbablyTogether.Systems;

public sealed class MsgModUi
{
	public int by;

	public List<string> data;

	public List<string> money;
}

/// A button in a mod window (the game's CustomUI) runs only on the copy where it was clicked, and the windows
/// themselves differ per player, so the click cannot be replayed. Instead the click's effects are recorded:
/// mod data writes, and cash or reputation changes (which a client may not make by itself). The server then
/// applies them on every copy, in the day log like any other shared action.
internal static class ModUiClicks
{
	private static bool inited;

	private static int depth;

	private static List<string> data;

	private static List<string> money;

	private static bool Capturing => depth > 0 && Net.IsOnline && !Net.Applying && !Dispatch.InRequest;

	/// On a trip (a mod's afterhour place included) everything runs on the traveller's copy alone. Cash and
	/// reputation already come home with the trip; mod data writes are sent as they happen.
	private static bool OnTrip => HostTrip.Out && !HostTrip.HomeView && Net.IsOnline && !Net.Applying && !Dispatch.InRequest;

	[SystemInit]
	private static void Init()
	{
		if (inited)
		{
			return;
		}
		inited = true;
		Net.On<MsgModUi>("modui.effects", ServerEffects, ClientEffects);
	}

	private static void ServerEffects(MsgModUi m, int from)
	{
		if (m == null)
		{
			return;
		}
		m.by = from;
		// The server's own world takes the effects too: broadcasts never loop back into the host's shared world.
		ClientEffects(m);
		Net.ToAll("modui.effects", m);
		Log.Info("modui: " + Net.PlayerName(from) + " sent mod effects: " + (m.data?.Count ?? 0) / 3 + " data write(s), " + (m.money?.Count ?? 0) / 3 + " cash/reputation change(s)");
	}

	private static void ClientEffects(MsgModUi m)
	{
		if (m == null)
		{
			return;
		}
		using (Net.Apply(m.by))
		{
			if (m.data != null)
			{
				for (int i = 0; i + 2 < m.data.Count; i += 3)
				{
					ModHelper.SetModData(m.data[i], m.data[i + 1], m.data[i + 2]);
				}
			}
			if (m.money != null && PlayerStore.HasInstance)
			{
				for (int i = 0; i + 2 < m.money.Count; i += 3)
				{
					int n = int.Parse(m.money[i + 2], CultureInfo.InvariantCulture);
					switch (m.money[i])
					{
					case "pay":
						PlayerStore.Instance.PayMoney(n);
						break;
					case "cash":
						PlayerStore.Instance.ModCash(n, false);
						break;
					case "rep":
						StoreReputation.ModReputation(m.money[i + 1], n, false);
						break;
					}
				}
			}
		}
	}

	private static void Run(Action click)
	{
		bool outer = depth == 0;
		if (outer)
		{
			data = new List<string>();
			money = new List<string>();
		}
		depth++;
		try
		{
			click();
		}
		finally
		{
			depth--;
			if (outer)
			{
				if (Net.IsOnline && (data.Count > 0 || money.Count > 0))
				{
					Net.ToServer("modui.effects", new MsgModUi { data = data, money = money });
				}
				data = null;
				money = null;
			}
		}
	}

	[HarmonyPatch(typeof(CustomUIElement), "OnClick")]
	private static class ClickPatch
	{
		private static void Prefix(ref Action callback)
		{
			Action click = callback;
			// The game's own buttons (its Mods menu and the approval prompt) stay untouched: the game refuses
			// to approve a mod when a mod's code is among the callers.
			if (click != null && click.Method.DeclaringType?.Assembly != typeof(CustomUIElement).Assembly)
			{
				callback = delegate
				{
					Run(click);
				};
			}
		}
	}

	[HarmonyPatch(typeof(ModHelper), "SetModData")]
	private static class DataPatch
	{
		private static void Prefix(string modId, string key, out string __state)
		{
			__state = (modId != "bellun_probably_together" && (Capturing || OnTrip)) ? ModHelper.GetModData(modId, key) : null;
		}

		private static void Postfix(string modId, string key, string value, string __state)
		{
			if (modId == "bellun_probably_together")
			{
				return;
			}
			if (Capturing)
			{
				data.Add(modId);
				data.Add(key);
				data.Add(value ?? "");
			}
			else if (OnTrip && (value ?? "") != (__state ?? ""))
			{
				Net.ToServer("modui.effects", new MsgModUi { data = new List<string> { modId, key, value ?? "" } });
			}
		}
	}

	private static bool Record(string op, string what, int amount)
	{
		if (!Capturing || HostTrip.Out)
		{
			return true;
		}
		money.Add(op);
		money.Add(what ?? "");
		money.Add(amount.ToString(CultureInfo.InvariantCulture));
		// The server applies it on every copy, this one included.
		return false;
	}

	[HarmonyPatch(typeof(PlayerStore), "PayMoney")]
	private static class PayPatch
	{
		[HarmonyPriority(Priority.First)]
		private static bool Prefix(int amount)
		{
			return Record("pay", null, amount);
		}
	}

	[HarmonyPatch(typeof(PlayerStore), "ModCash")]
	private static class CashPatch
	{
		[HarmonyPriority(Priority.First)]
		private static bool Prefix(int value)
		{
			return Record("cash", null, value);
		}
	}

	[HarmonyPatch(typeof(StoreReputation), "ModReputation", new Type[3] { typeof(string), typeof(int), typeof(bool) })]
	private static class RepPatch
	{
		[HarmonyPriority(Priority.First)]
		private static bool Prefix(string factionId, int value)
		{
			return Record("rep", factionId, value);
		}
	}
}
