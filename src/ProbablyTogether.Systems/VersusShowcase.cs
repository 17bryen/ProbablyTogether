using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProbablyTogether.Systems;

/// One item in a shop's display case, as the others draw it: the game's sprite and the unit count.
public sealed class VsShowItem
{
	/// The sprite atlas, or the mod id when m is set.
	public string a = "";

	public string s = "";

	public int n;

	public bool m;
}

/// Rival Shops: reads the local display case for the status the host puts on the board.
internal static class VersusShowcase
{
	private const float ReadEvery = 3f;

	private const int MaxItems = 40;

	private static List<VsShowItem> current = new List<VsShowItem>();

	private static string currentKey = "";

	private static float readAt = -10f;

	/// The display case, read at most every few seconds; the same list while its contents stay the same.
	internal static List<VsShowItem> Current()
	{
		if (Time.realtimeSinceStartup - readAt < ReadEvery)
		{
			return current;
		}
		readAt = Time.realtimeSinceStartup;
		try
		{
			List<VsShowItem> list = Read();
			string key = Key(list);
			if (key != currentKey)
			{
				currentKey = key;
				current = list;
			}
		}
		catch (Exception ex)
		{
			if (Log.Allow("versus|showcase", 30000L, out var skipped))
			{
				Log.Warn("versus: reading the display case threw" + Log.More(skipped) + ": " + ex.Message);
			}
		}
		return current;
	}

	private static List<VsShowItem> Read()
	{
		List<VsShowItem> list = new List<VsShowItem>();
		EmporiumEntry instance = EmporiumEntry.Instance;
		GameGridInventory showcase = ((Object)(object)instance != (Object)null) ? instance.showcaseElement : null;
		if (showcase == null)
		{
			return list;
		}
		foreach (GameItem item in showcase.childItems)
		{
			if (item == null || item.IsTag("SHOWCASE_SPECIAL_ITEM_TAG"))
			{
				continue;
			}
			list.Add(new VsShowItem
			{
				a = item.spriteAtlasPath ?? "",
				s = item.spritePath ?? "",
				n = Math.Max(1, item.unitCount),
				m = item.useSpriteFromMod
			});
			if (list.Count >= MaxItems)
			{
				break;
			}
		}
		return list;
	}

	private static string Key(List<VsShowItem> list)
	{
		System.Text.StringBuilder stringBuilder = new System.Text.StringBuilder();
		foreach (VsShowItem item in list)
		{
			stringBuilder.Append(item.m ? "m:" : "").Append(item.a).Append('/').Append(item.s).Append('*').Append(item.n).Append(';');
		}
		return stringBuilder.ToString();
	}
}
