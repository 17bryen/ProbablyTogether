using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ProbablyTogether.Systems;

/// A joined player's reason their part of the shop is not settled for a save; empty when it is.
public sealed class MsgSaveState
{
	public string why = "";
}

public sealed class MsgSaveAsk
{
}

public sealed class MsgSaveAnswer
{
	public bool ok;

	public string why = "";
}

/// Shared shop: the host's game saves mid-day only while every player is settled. Each joined player reports the
/// game's own check of their copy; the host holds the game's autosave with a mod block while any player is not
/// settled or still joining. A joined player's Save button and F5 ask the host to save.
internal static class SharedSaves
{
	private const float ReportEvery = 0.5f;

	private const float AnswerWithin = 10f;

	private static bool inited;

	private static readonly Dictionary<int, string> busy = new Dictionary<int, string>();

	private static readonly List<KeyValuePair<int, float>> asks = new List<KeyValuePair<int, float>>();

	private static string sentWhy;

	private static float reportAt;

	private static bool blocking;

	/// Why the host holds its saves now, or null.
	internal static string BlockReason { get; private set; }

	internal static int StatesSent;

	internal static int AsksSent;

	internal static int AsksSaved;

	internal static int AsksRefused;

	internal static int MiddaySaves;

	internal static string LastAnswer = "";

	internal static string LastRefusal = "";

	[SystemInit]
	private static void Init()
	{
		if (inited)
		{
			return;
		}
		inited = true;
		Net.On<MsgSaveState>("save.state", ServerState, null);
		Net.On<MsgSaveAsk>("save.ask", ServerAsk, null);
		Net.On<MsgSaveAnswer>("save.answer", null, ClientAnswer);
		Net.PlayerLeft += delegate(PlayerInfo p)
		{
			if (p != null)
			{
				busy.Remove(p.Id);
			}
		};
		Net.Disconnected += delegate
		{
			sentWhy = null;
		};
	}

	internal static bool Shared
	{
		get
		{
			if (Net.IsOnline)
			{
				return !Net.Versus;
			}
			return false;
		}
	}

	[SystemTick]
	private static void Tick()
	{
		try
		{
			if (!Shared)
			{
				SetBlock(null);
				sentWhy = null;
				busy.Clear();
				asks.Clear();
				return;
			}
			if (Net.IsRemote)
			{
				ClientTick();
			}
			else if (Net.IsServer)
			{
				SetBlock(ServerReason());
				AnswerLate();
			}
		}
		catch (Exception ex)
		{
			if (Log.Allow("saves|tick", 10000L, out var skipped))
			{
				Log.Error("saves: tick threw" + Log.More(skipped) + ": " + ex);
			}
		}
	}

	/// The game's own check of this copy, without the pause menu (the shop runs on while it is open).
	internal static string LocalReason()
	{
		if (!Game.ShopLoaded || Snapshot.IsLoading || DayLog.Replaying)
		{
			return "loading the shop";
		}
		return AutosaveHelper.GetManualSaveBlockReason() ?? "";
	}

	private static void ClientTick()
	{
		if (!Net.IsLive || Time.realtimeSinceStartup < reportAt)
		{
			return;
		}
		reportAt = Time.realtimeSinceStartup + ReportEvery;
		string text = LocalReason();
		if (text != sentWhy)
		{
			sentWhy = text;
			StatesSent++;
			Log.Info("saves: told the host " + (text.Length == 0 ? "we are settled" : ("we are not settled: " + text)));
			Net.ToServer("save.state", new MsgSaveState
			{
				why = text
			});
		}
	}

	private static void ServerState(MsgSaveState m, int from)
	{
		string text = m?.why ?? "";
		if (text.Length > 120)
		{
			text = text.Substring(0, 120);
		}
		if (!busy.TryGetValue(from, out var value) || value != text)
		{
			busy[from] = text;
			Log.Info("saves: " + Net.PlayerName(from) + (text.Length == 0 ? " is settled" : (" is not settled: " + text)));
		}
	}

	private static string ServerReason()
	{
		if (!Server.ShopReady || !Game.ShopLoaded)
		{
			return "the shop is loading";
		}
		if (ServerMode.RunEnded)
		{
			return "the run has ended";
		}
		if (Snapshot.SaveIsBlocked)
		{
			return "saves are blocked right now";
		}
		foreach (Server.Peer value in Server.ByPlayer.Values)
		{
			if (value.Info == null || value.State == Server.PeerState.Lobby || (Net.IsHost && value.Info.Id == Net.LocalPlayer))
			{
				continue;
			}
			if (value.State != Server.PeerState.Ready)
			{
				return value.Info.Name + " is joining";
			}
			if (!busy.TryGetValue(value.Info.Id, out var why))
			{
				return value.Info.Name + " has not reported yet";
			}
			if (why.Length > 0)
			{
				return value.Info.Name + ": " + why;
			}
		}
		return null;
	}

	private static void SetBlock(string why)
	{
		if (why == BlockReason)
		{
			return;
		}
		BlockReason = why;
		if (why != null)
		{
			AutosaveHelper.SetModBlock(Mod.Id, why);
			if (!blocking)
			{
				Log.Info("saves: the host's saves wait (" + why + ")");
			}
			blocking = true;
		}
		else if (blocking)
		{
			blocking = false;
			AutosaveHelper.ClearModBlock(Mod.Id);
			Log.Info("saves: every player is settled; the host's game may save");
		}
	}

	/// Why the host cannot save now: another player, or the host's own copy.
	internal static string HostRefusal(bool pauseMenuCounts)
	{
		if (BlockReason != null)
		{
			return BlockReason;
		}
		string text = (pauseMenuCounts ? AutosaveHelper.GetBlockReason() : AutosaveHelper.GetManualSaveBlockReason());
		if (text == null && pauseMenuCounts && AutosaveHelper.IsSaveUnderWay)
		{
			text = "a save is being made";
		}
		if (text == null)
		{
			return null;
		}
		return "the host: " + text;
	}

	private static void ServerAsk(MsgSaveAsk m, int from)
	{
		string text = HostRefusal(pauseMenuCounts: true);
		if (text == null)
		{
			text = AutosaveHelper.BeginManualSave();
			if (text != null)
			{
				text = "the host: " + text;
			}
		}
		if (text != null)
		{
			AsksRefused++;
			LastRefusal = text;
			Log.Info("saves: " + Net.PlayerName(from) + " asked for a save: not now (" + text + ")");
			Answer(from, ok: false, text);
			return;
		}
		Log.Info("saves: " + Net.PlayerName(from) + " asked for a save: saving");
		asks.Add(new KeyValuePair<int, float>(from, Time.realtimeSinceStartup + AnswerWithin));
	}

	private static void Answer(int player, bool ok, string why)
	{
		if (player == 0 || (Net.IsHost && player == Net.LocalPlayer))
		{
			return;
		}
		Net.ToPlayer(player, "save.answer", new MsgSaveAnswer
		{
			ok = ok,
			why = why ?? ""
		});
	}

	/// The host's game wrote (or failed to write) a save outside the night.
	internal static void OnMiddaySaved(bool written)
	{
		MiddaySaves++;
		if (asks.Count == 0)
		{
			return;
		}
		foreach (KeyValuePair<int, float> ask in asks)
		{
			if (written)
			{
				AsksSaved++;
			}
			else
			{
				AsksRefused++;
			}
			Answer(ask.Key, written, written ? "" : "the host's game could not write the save");
		}
		asks.Clear();
	}

	private static void AnswerLate()
	{
		for (int num = asks.Count - 1; num >= 0; num--)
		{
			if (Time.realtimeSinceStartup >= asks[num].Value)
			{
				AsksRefused++;
				Answer(asks[num].Key, ok: false, "the host's game did not save");
				asks.RemoveAt(num);
			}
		}
	}

	/// This joined player pressed Save or F5.
	internal static void Ask()
	{
		string text = AutosaveHelper.GetManualSaveBlockReason();
		if (text != null)
		{
			DayNight.Notice("Can't save now: " + text);
			return;
		}
		AsksSent++;
		Net.ToServer("save.ask", new MsgSaveAsk());
		Log.Info("saves: asked the host to save the shop");
		DayNight.Notice("Asking the host to save the shop...");
	}

	private static void ClientAnswer(MsgSaveAnswer m)
	{
		if (m == null)
		{
			return;
		}
		LastAnswer = (m.ok ? "saved" : m.why);
		Log.Info("saves: the host " + (m.ok ? "saved the shop" : ("did not save: " + m.why)));
		DayNight.Notice(m.ok ? "The host saved the shop." : ("The host can't save now: " + m.why));
	}
}

/// A joined player's game never saves the shared shop, so its timed autosave does not run.
[HarmonyPatch(typeof(AutosaveHelper), "Tick")]
internal static class SharedAutosaveTickPatch
{
	private static bool Prefix()
	{
		return !Net.IsRemote;
	}
}

/// A joined player's Save button asks the host.
[HarmonyPatch(typeof(EscapeUIManager), "OnSaveGame")]
internal static class SharedSaveButtonPatch
{
	internal static readonly FieldInfo fPending = AccessTools.Field(typeof(EscapeUIManager), "isPendingTransition");

	private static bool Prefix(EscapeUIManager __instance)
	{
		if (!Net.IsRemote)
		{
			return true;
		}
		if (fPending != null && (bool)fPending.GetValue(__instance))
		{
			return false;
		}
		if (AutosaveHelper.GetManualSaveBlockReason() != null)
		{
			__instance.RefreshSaveButton();
			return false;
		}
		__instance.CloseEscapeMenu();
		SharedSaves.Ask();
		return false;
	}
}

/// F5: a joined player asks the host; on the host, a save held for another player says why.
[HarmonyPatch(typeof(EscapeUIManager), "OnSaveHotkey")]
internal static class SharedSaveHotkeyPatch
{
	private static bool Prefix(EscapeUIManager __instance)
	{
		if (!SharedSaves.Shared)
		{
			return true;
		}
		if (SharedSaveButtonPatch.fPending != null && (bool)SharedSaveButtonPatch.fPending.GetValue(__instance))
		{
			return false;
		}
		if (Net.IsRemote)
		{
			if (__instance.menuPanel != null && __instance.menuPanel.activeSelf && AutosaveHelper.GetManualSaveBlockReason() == null)
			{
				__instance.CloseEscapeMenu();
			}
			SharedSaves.Ask();
			return false;
		}
		if (Net.IsServer && SharedSaves.BlockReason != null && !AutosaveHelper.IsSaveUnderWay)
		{
			DayNight.Notice("Not saved: " + SharedSaves.BlockReason);
			return false;
		}
		return true;
	}
}
