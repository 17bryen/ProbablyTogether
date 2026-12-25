using System;
using System.Collections.Generic;
using HarmonyLib;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

/// Versus: the fixer as a contact in the game's own phone book, known from the go-between's visit on day 1. The call is a dialogue in the
/// game's own table; it ends by opening the fixer's window.
internal static class VersusFixerPhone
{
	/// F-I-X-E-R on a phone keypad.
	internal const long Number = 34937L;

	internal const string DialogId = "BellunVsFixer";

	internal static string Name => Lang.Tr("The Back Channel");

	internal static int Calls;

	/// Puts the contact in this save's phone book once its shop is up in a versus run.
	internal static void Ensure()
	{
		try
		{
			if (!PhoneClientList.DialogFuncs.ContainsKey(DialogId))
			{
				PhoneClientList.DialogFuncs[DialogId] = (StorePhoneClient _) => CallDialog();
			}
			PlayerStore store = Game.Store;
			if (store == null || store.PhoneClientDict == null)
			{
				return;
			}
			if (!store.PhoneClientDict.TryGetValue(Number, out var value) || value == null)
			{
				value = new StorePhoneClient
				{
					displayName = "The Back Channel",
					dialogFuncId = DialogId,
					locID = "",
					cooldownDuration = 0
				};
				store.PhoneClientDict[Number] = value;
				Log.Info("versus: the fixer is in our phone book (" + Number + ")");
			}
			value.dialogFuncId = DialogId;
			// Known once the go-between has come (VersusFixerIntro); until then the number rings as unknown.
			bool introduced = VersusFixerIntro.Introduced;
			value.phoneState = introduced ? StorePhoneClient.PhoneState.Regular : StorePhoneClient.PhoneState.None;
			value.dialedBefore = introduced;
		}
		catch (Exception ex)
		{
			Log.Error("versus: the fixer could not be put in the phone book: " + ex);
		}
	}

	internal static bool InBook
	{
		get
		{
			PlayerStore store = Game.Store;
			StorePhoneClient value = null;
			return store?.PhoneClientDict != null && store.PhoneClientDict.TryGetValue(Number, out value) && value != null && value.ShownInPhoneBook();
		}
	}

	/// The goods asked by the last district hire put to the phone (for bots).
	internal static string LastGoods = "";

	internal static int GoodsAsked;

	/// The fixer asks on the phone which goods a district job is for: one choice per kind, a page at a time.
	internal static void AskGoods(string serviceId)
	{
		PhoneUIManager phone = PhoneUIManager.Instance;
		DialoguePhoneUIManager talk = DialoguePhoneUIManager.Instance;
		if (phone == null || talk == null)
		{
			return;
		}
		GoodsAsked++;
		phone.OpenUI();
		Traverse.Create(phone).Field("isTalking").SetValue(true);
		if ((UnityEngine.Object)(object)phone.statusDisplay != (UnityEngine.Object)null)
		{
			phone.statusDisplay.text = LocHelper.GetLocalizedUI("ui_phone_in_call");
		}
		int perPage = Math.Max(2, (talk.dialogChoiceBubbles?.Count ?? 4) - 1);
		talk.StartDialogue(GoodsPage(serviceId, 0, perPage, Lang.Tr("Which goods are we talking about?")));
	}

	private static Dialogue GoodsPage(string serviceId, int first, int perPage, string ask)
	{
		string name = Name;
		List<TradeCategory> all = VersusEffectsTrading.Categories;
		Dialogue dialogue = new Dialogue();
		dialogue.SetText(name, ask);
		int end = Math.Min(all.Count, first + perPage);
		for (int i = first; i < end; i++)
		{
			TradeCategory c = all[i];
			Dialogue pick = new Dialogue();
			pick.SetText("PLAYER", Lang.Tr(c.label) + ".");
			dialogue.AddChoice(DirectoryMaster.Item("$"), "", "", pick, delegate
			{
				LastGoods = c.id;
				string refusal = VersusFixer.Hire(serviceId, -1, c.id);
				Dialogue answer = pick.NextDialogue();
				if (refusal == null)
				{
					answer = answer.SetText(name, Lang.Trf("{0}, then.", Lang.Tr(c.label))).NextDialogue();
				}
				answer.SetText(name, refusal ?? Lang.Tr("Consider it done.")).SetEndAction(delegate
				{
					PhoneUIManager.Instance.OnPhoneDialogEnd();
				});
			});
		}
		Dialogue other = new Dialogue();
		bool more = end < all.Count;
		other.SetText("PLAYER", more ? Lang.Tr("Something else...") : Lang.Tr("Never mind."));
		dialogue.AddChoice(DirectoryMaster.Item("$"), "", "", other, delegate
		{
			if (more)
			{
				other.nextDialogue = GoodsPage(serviceId, end, perPage, Lang.Tr("What else, then?"));
			}
			else
			{
				other.NextDialogue().SetText(name, Lang.Tr("You know where to find me.")).SetEndAction(delegate
				{
					PhoneUIManager.Instance.OnPhoneDialogEnd();
				});
			}
		});
		return dialogue;
	}

	private static Dialogue CallDialog()
	{
		Calls++;
		string name = Name;
		Dialogue dialogue = new Dialogue();
		if (!Net.Versus || Versus.Rules == null)
		{
			dialogue.SetText(name, Lang.Tr("Wrong number, friend.")).SetEndAction(delegate
			{
				PhoneUIManager.Instance.OnPhoneDialogEnd();
				PhoneUIManager.Instance.CloseUI();
			});
			return dialogue;
		}
		Dialogue dialogueBrowse = new Dialogue();
		dialogueBrowse.SetText("PLAYER", Lang.Tr("Show me who you've got."));
		Dialogue dialogueStop = new Dialogue();
		dialogueStop.SetText("PLAYER", Lang.Tr("Not tonight."));
		dialogue.SetText(name, Lang.Tr("Another shop giving you trouble?")).NextDialogue().SetText(name, Lang.Tr("I know people who can help with that, for a price.")).AddChoice(DirectoryMaster.Item("$"), "", "", dialogueBrowse, delegate
		{
			dialogueBrowse.NextDialogue().SetText(name, Lang.Tr("Here's the list: pick a name and a job.")).SetStartAction(delegate
			{
				ProbablyTogether.UI.VersusFixerWindow.Open();
				PhoneUIManager.Instance.CloseUI();
				PhoneUIManager.Instance.OnPhoneDialogEnd(playEndSound: false);
			});
		}).AddChoice(DirectoryMaster.Item("$"), "", "", dialogueStop, delegate
		{
			dialogueStop.NextDialogue().SetText(name, Lang.Tr("You know where to find me.")).SetEndAction(delegate
			{
				PhoneUIManager.Instance.OnPhoneDialogEnd();
			});
		});
		return dialogue;
	}
}

/// The fixer's contact shows its own name; the game would look it up in its tables.
[HarmonyPatch(typeof(StorePhoneClient), "GetLocalizedDisplayName")]
internal static class VersusFixerNamePatch
{
	private static void Postfix(StorePhoneClient __instance, ref string __result)
	{
		if (__instance != null && __instance.dialogFuncId == VersusFixerPhone.DialogId)
		{
			__result = VersusFixerPhone.Name;
		}
	}
}
