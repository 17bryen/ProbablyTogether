using System;
using System.Reflection;
using HarmonyLib;
using ProbablyTogether.Systems;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProbablyTogether.UI;

/// The game's sleeping bag menu (the end-of-day tablet) is the only way to be ready for the night, in co-op and in
/// Rival Shops: its End Day button makes the player ready and greys out, closing it takes the ready back.
public static class BedMenu
{
	private static readonly FieldInfo endDayButtonField = AccessTools.Field(typeof(EndOfDayUIManager), "endDayButton");

	private const float ClosedGrace = 1f;

	private static float closedReadySince = -1f;

	private static bool wasReady;

	internal static int Opened;

	internal static int TakenBack;

	public static bool IsOpen
	{
		get
		{
			EndOfDayUIManager instance = EndOfDayUIManager.Instance;
			return (Object)(object)instance != (Object)null && instance.IsOpen;
		}
	}

	/// The local player is ready for the night in the mode being played.
	public static bool LocalReady
	{
		get
		{
			if (Net.Versus)
			{
				return Versus.LocalReady;
			}
			if (Net.IsClient && Net.LocalPlayer > 0)
			{
				return DayNight.IsReady(Net.LocalPlayer) || (ReadyBar.Current != null && ReadyBar.Current.Active && ReadyBar.Current.LocalReady && ReadyBar.BoundBy == typeof(DayNight).FullName);
			}
			return false;
		}
	}

	/// The list's ready button: opens the sleeping bag menu, or closes it (and so takes the ready back).
	internal static void Toggle()
	{
		if (IsOpen)
		{
			Close();
		}
		else
		{
			Open();
		}
	}

	/// Opens the sleeping bag menu the way the game's own sleeping bag does.
	public static bool Open()
	{
		PlayerStore store = Game.Store;
		EndOfDayUIManager instance = EndOfDayUIManager.Instance;
		if (store == null || (Object)(object)instance == (Object)null || (int)store.storeState != 0)
		{
			return false;
		}
		if (instance.IsOpen)
		{
			return true;
		}
		StoreBedroll storeBedroll = null;
		try
		{
			storeBedroll = Object.FindObjectOfType<StoreBedroll>();
		}
		catch
		{
		}
		if ((Object)(object)storeBedroll != (Object)null)
		{
			storeBedroll.OnClick();
		}
		else
		{
			if ((Object)(object)PaperUIManager.Instance != (Object)null)
			{
				PaperUIManager.Instance.CloseAllPaperUIForSleep();
			}
			instance.OpenUI();
		}
		Opened++;
		Log.Info("ui: the ready button opened the sleeping bag menu (" + (((Object)(object)storeBedroll != (Object)null) ? "the bedroll's own click" : "no bedroll found, the menu directly") + ")");
		return instance.IsOpen;
	}

	internal static void Close()
	{
		EndOfDayUIManager instance = EndOfDayUIManager.Instance;
		if ((Object)(object)instance != (Object)null && instance.IsOpen)
		{
			instance.OnCloseButtonClick();
		}
	}

	/// Greys out the menu's End Day button while the local player is ready.
	internal static void GreyEndDay()
	{
		EndOfDayUIManager instance = EndOfDayUIManager.Instance;
		if ((Object)(object)instance == (Object)null || !instance.IsOpen || !LocalReady)
		{
			return;
		}
		try
		{
			object obj = endDayButtonField?.GetValue(instance);
			TabletButton tabletButton = obj as TabletButton;
			if ((Object)(object)tabletButton != (Object)null)
			{
				tabletButton.SetInteractable(false);
			}
		}
		catch (Exception ex)
		{
			Log.Warn("ui: greying the End Day button: " + ex.Message);
		}
	}

	/// Bots: open the sleeping bag menu and press its End Day button, as a player does.
	public static string BotEndNight()
	{
		bool flag = Open();
		EndOfDayUIManager instance = EndOfDayUIManager.Instance;
		if ((Object)(object)instance == (Object)null)
		{
			return "no end-of-day menu in the scene";
		}
		if (!instance.IsOpen)
		{
			instance.OpenUI();
		}
		instance.OnEndDayButtonClick();
		return "the sleeping bag menu " + (flag ? "opened" : "opened directly") + " and its End Day pressed (ready " + LocalReady + ")";
	}

	/// No ready with the menu closed: a menu closed by something other than its close button takes the ready back too.
	internal static void Tick()
	{
		bool localReady = LocalReady;
		if (wasReady && !localReady && IsOpen)
		{
			// The ready was taken back elsewhere: the game's own refresh gives the End Day button back.
			try
			{
				EndOfDayUIManager.Instance.RefreshUI();
			}
			catch
			{
			}
		}
		wasReady = localReady;
		if (!localReady || IsOpen || !NightCanBeTakenBack())
		{
			closedReadySince = -1f;
			return;
		}
		float realtimeSinceStartup = Time.realtimeSinceStartup;
		if (closedReadySince < 0f)
		{
			closedReadySince = realtimeSinceStartup;
		}
		else if (realtimeSinceStartup - closedReadySince >= ClosedGrace)
		{
			closedReadySince = -1f;
			TakenBack++;
			Log.Info("ui: ready with the sleeping bag menu closed: the ready is taken back");
			if (Net.Versus)
			{
				Versus.PressBed(on: false);
			}
			else
			{
				DayNight.RequestReady(on: false);
			}
		}
	}

	private static bool NightCanBeTakenBack()
	{
		PlayerStore store = Game.Store;
		if (store == null || !Game.ShopLoaded || (int)store.storeState != 0)
		{
			return false;
		}
		if (Net.Versus)
		{
			return !Versus.NightAllowed && !Versus.Ended;
		}
		return !DayNight.NightRunning && !Snapshot.IsLoading;
	}
}

/// The game's refresh gives the End Day button back when the cash covers the services: keep it grey while ready.
[HarmonyPatch(typeof(EndOfDayUIManager), "RefreshUI")]
internal static class BedMenuRefreshPatch
{
	private static void Postfix()
	{
		BedMenu.GreyEndDay();
	}
}
