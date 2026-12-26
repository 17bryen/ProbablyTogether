using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// Versus: on the first day of each shop, the fixer's go-between comes to the counter, tells the player about the race
/// and the fixer, and leaves the number; the contact is known from the end of that talk. The shops that had the visit
/// are kept by the game's run id in the run folder, so a reload does not bring it back and a reset's new shop gets it.
public static class VersusFixerIntro
{
	internal const string VisitorId = "bellunVsFixerRunner";

	/// The game's own day-1 tutorial visitor; the go-between comes right after them.
	private const string MentorId = "mentor";

	public static int Queued;

	public static int Arrived;

	public static int Spoken;

	/// Where the last visit was put in the line (0: first).
	public static int LastPlace = -1;

	public static StoreClient LastVisitor;

	private static readonly HashSet<string> shops = new HashSet<string>();

	private static string loadedFor;

	internal static string Name => Lang.Tr("The Go-Between");

	[SystemInit]
	private static void Init()
	{
		loadedFor = null;
		shops.Clear();
	}

	/// The fixer is known on this shop: its visit came, or the shop is past day 1 without one.
	internal static bool Introduced
	{
		get
		{
			if (!Net.Versus)
			{
				return true;
			}
			PlayerStore store = Game.Store;
			if (store == null)
			{
				return false;
			}
			if (Came(store))
			{
				return true;
			}
			StoreStation station = Game.Station;
			return station != null && Versus.ShopDay > 1;
		}
	}

	private static string ShopKey(PlayerStore store)
	{
		if (!string.IsNullOrEmpty(store.runID))
		{
			return store.runID;
		}
		return "slot-" + store.saveSlotId;
	}

	internal static bool Came(PlayerStore store)
	{
		EnsureLoaded();
		return store != null && shops.Contains(ShopKey(store));
	}

	private static bool AtCounter(PlayerStore ps)
	{
		StoreClientInstance currentClientInstance = ps.currentClientInstance;
		return currentClientInstance != null && currentClientInstance.GetClientBlueprint()?.identifier == VisitorId;
	}

	/// The day's line is made: on a shop's first day without the visit, the go-between joins it early.
	internal static bool TryQueue(PlayerStore ps)
	{
		if (!Net.Versus || ps?.storeClientManager?.clientStack == null)
		{
			return false;
		}
		StoreStation station = Game.Station;
		if (station == null || Versus.ShopDay != 1 || Introduced)
		{
			return false;
		}
		List<StoreClient> clientStack = ps.storeClientManager.clientStack;
		if (clientStack.Any((StoreClient c) => c != null && c.identifier == VisitorId) || AtCounter(ps))
		{
			return false;
		}
		StoreClient storeClient = Create();
		int num = (clientStack.Count > 0 && clientStack[0] != null && clientStack[0].identifier == MentorId) ? 1 : 0;
		clientStack.Insert(num, storeClient);
		ps.storeClientManager.TrackClient(storeClient);
		Queued++;
		LastPlace = num;
		LastVisitor = storeClient;
		Log.Info("versus: the fixer's go-between is in our line at place " + (num + 1) + " of " + clientStack.Count);
		return true;
	}

	/// A talking visitor with no trade, built like the game's own introductions (StoreClientListStory).
	internal static StoreClient Create()
	{
		StoreClient storeClient = new StoreClient();
		storeClient.identifier = VisitorId;
		storeClient.displayName = Name;
		try
		{
			storeClient.spriteName = SpriteDict.GetRandomShadySpriteName() ?? "";
		}
		catch (Exception ex)
		{
			Log.Warn("versus: no shady look for the go-between (" + ex.Message + ")");
			storeClient.spriteName = "";
		}
		storeClient.nonShootable = true;
		storeClient.dismissable = false;
		storeClient.clientIntent = StoreClient.ClientIntent.DIALOGUE;
		storeClient.OnArrival = delegate
		{
			Arrived++;
			Log.Info("versus: the fixer's go-between is at our counter");
		};
		string displayName = storeClient.displayName;
		storeClient.mainDialogue.SetText(displayName, Lang.Tr("Relax, I'm not here to buy.")).NextDialogue().SetText(displayName, Lang.Tr("I'm here with a message."))
			.NextDialogue()
			.SetText(displayName, Lang.Tr("You're not the only shop in this race."))
			.NextDialogue()
			.SetText(displayName, Lang.Tr("Other shopkeepers are out there right now, counting every credit and hoping you run dry first."))
			.NextDialogue()
			.SetText(displayName, Lang.Tr("The person I run for works the back channel."))
			.NextDialogue()
			.SetText(displayName, Lang.Tr("For a price, they can make a rival's day a lot worse: a break-in, a visit from Security, customers who never show up."))
			.NextDialogue()
			.SetText(displayName, Lang.Tr("Your rivals can call them too, so don't get comfortable."))
			.NextDialogue()
			.SetText(displayName, Lang.Trf("Here's the number: {0}.", VersusFixerPhone.Number))
			.NextDialogue()
			.SetText(displayName, Lang.Tr("It's in your phone book now, so bring cash when you call."))
			.SetEndAction(delegate
			{
				Finish();
				PlayerStore instance = PlayerStore.Instance;
				if (instance != null && AtCounter(instance))
				{
					instance.DismissCurrentClient(callNextWhenPossible: false);
				}
			});
		return storeClient;
	}

	/// The end of the talk: this shop had the visit, and the fixer is in its phone book.
	internal static void Finish()
	{
		PlayerStore store = Game.Store;
		if (!Net.Versus || store == null)
		{
			return;
		}
		if (!Came(store))
		{
			shops.Add(ShopKey(store));
			Save();
			Spoken++;
			Log.Info("versus: the fixer's go-between left the number (shop " + ShopKey(store) + ")");
		}
		Reveal();
		ProbablyTogether.UI.Notices.Show(Lang.Trf("{0} is in your phone book.", VersusFixerPhone.Name), "versus");
	}

	/// The contact is known: in the phone book and callable.
	internal static void Reveal()
	{
		VersusFixerPhone.Ensure();
		PlayerStore store = Game.Store;
		if (store?.PhoneClientDict != null && store.PhoneClientDict.TryGetValue(VersusFixerPhone.Number, out var value) && value != null)
		{
			value.phoneState = StorePhoneClient.PhoneState.Regular;
			value.dialedBefore = true;
		}
	}

	/// A new day: a shop that is past day 1 without the visit gets the contact anyway.
	internal static void OnNewDay()
	{
		if (Net.Versus && Versus.ShopUp && Introduced && !VersusFixerPhone.InBook)
		{
			Reveal();
			Log.Info("versus: our shop is past day 1 without the go-between; the fixer is in our phone book");
		}
	}

	/// Reads the run folder again on the next look (a reload's view).
	internal static void Forget()
	{
		loadedFor = null;
	}

	private static string File0 => (Versus.RunFolder != null) ? (Versus.RunFolder + "/fixer-intro.json") : null;

	private static void EnsureLoaded()
	{
		string runFolder = Versus.FolderKey;
		if (runFolder == loadedFor)
		{
			return;
		}
		loadedFor = runFolder;
		shops.Clear();
		try
		{
			if (File0 != null && File.Exists(File0))
			{
				JArray jArray = JObject.Parse(File.ReadAllText(File0))["shops"] as JArray;
				if (jArray != null)
				{
					foreach (JToken item in jArray)
					{
						string text = (string)item;
						if (!string.IsNullOrEmpty(text))
						{
							shops.Add(text);
						}
					}
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the go-between's visits could not be read: " + ex.Message);
		}
	}

	private static void Save()
	{
		try
		{
			if (File0 != null)
			{
				File.WriteAllText(File0, new JObject { ["shops"] = new JArray(shops.OrderBy((string s) => s, StringComparer.Ordinal)) }.ToString());
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the go-between's visit could not be kept: " + ex.Message);
		}
	}
}

/// The game has made the day's line (StoreClientManager.GenerateClient).
[HarmonyPatch(typeof(PlayerStore), "OnShutterOpened")]
internal static class VersusFixerIntroOpenPatch
{
	private static void Postfix(PlayerStore __instance)
	{
		if (Net.Versus)
		{
			VersusFixerIntro.TryQueue(__instance);
		}
	}
}

[HarmonyPatch(typeof(PlayerStore), "BeginDay")]
internal static class VersusFixerIntroDayPatch
{
	private static void Postfix()
	{
		if (Net.Versus)
		{
			VersusFixerIntro.OnNewDay();
		}
	}
}
