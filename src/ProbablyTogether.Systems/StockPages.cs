using System;
using HarmonyLib;

namespace ProbablyTogether.Systems;

public sealed class MsgPageFlip
{
	public int offset;
}

/// Game 1.0.1.5 pages a seller's offers that do not fit the front counter (StockPageHelper).
/// Filling the pages already runs the same on every copy (it happens inside replayed actions);
/// a page turn is one player's click, so it goes through the server and every copy turns the page together.
internal static class StockPages
{
	private static bool inited;

	private static bool turning;

	private static bool inPurchase;

	[SystemInit]
	private static void Init()
	{
		if (inited)
		{
			return;
		}
		inited = true;
		Net.On<MsgPageFlip>("pages.flip", ServerFlip, ClientFlip);
	}

	private static StoreClient Seller()
	{
		return PlayerStore.Instance?.currentClientInstance?.GetClientBlueprint();
	}

	private static void ServerFlip(MsgPageFlip m, int from)
	{
		if (m == null || Seller() == null || StockPageHelper.GetPageCount(Seller()) == 0)
		{
			return;
		}
		MsgPageFlip flip = new MsgPageFlip { offset = Math.Sign(m.offset) };
		// The server's own world turns too: broadcasts never loop back into the host's shared world.
		ClientFlip(flip);
		Net.ToAll("pages.flip", flip);
	}

	private static void ClientFlip(MsgPageFlip m)
	{
		StoreClient seller = Seller();
		if (m == null || seller == null)
		{
			return;
		}
		turning = true;
		try
		{
			using (Net.Apply())
			{
				StockPageHelper.ShowPageByOffset(seller, m.offset);
			}
			NegociationUIManager.Instance?.RefreshUI();
		}
		catch (Exception ex)
		{
			Log.Warn("pages: turning the counter page threw: " + ex.Message);
		}
		finally
		{
			turning = false;
		}
	}

	[HarmonyPatch(typeof(StockPageHelper), "ShowPageByOffset")]
	private static class TurnPatch
	{
		private static bool Prefix(StoreClient storeClient, int offset, ref bool __result)
		{
			if (!Net.IsOnline || turning || inPurchase || Net.Applying)
			{
				return true;
			}
			// A player's click: ask the server; the page turns on every copy when its answer arrives.
			Net.ToServer("pages.flip", new MsgPageFlip { offset = offset });
			__result = StockPageHelper.GetPageCount(storeClient) > 0;
			return false;
		}
	}

	/// After a deal every copy shows the next page by itself (OnPurchaseDone runs on every copy).
	[HarmonyPatch(typeof(StockPageHelper), "OnPurchaseDone")]
	private static class PurchasePatch
	{
		private static void Prefix()
		{
			inPurchase = true;
		}

		private static Exception Finalizer(Exception __exception)
		{
			inPurchase = false;
			return __exception;
		}
	}
}
