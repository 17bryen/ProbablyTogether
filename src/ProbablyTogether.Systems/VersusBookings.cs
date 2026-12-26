using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Lang = ProbablyTogether.UI.Lang;

namespace ProbablyTogether.Systems;

public sealed class MsgVsBookVisit
{
	public string key = "";

	public string id = "";
}

public sealed class MsgVsBookDone
{
	public string key = "";
}

/// Versus: the host books a story visitor on a player's own shop, from the server config's versusBookVisitors
/// ("<steam id>:<visitor id>"). Each entry is sent until that player's game books it, then never again.
internal static class VersusBookings
{
	internal const string KVisit = "vs.book.visit";

	internal const string KDone = "vs.book.done";

	/// The story visitors the host may book; "appraisal" is the appraisal board's representative.
	internal static readonly Dictionary<string, string> Allowed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		{ "appraisal", "appraisalBoardIntro2" },
		{ "appraisalBoardIntro", "appraisalBoardIntro" },
		{ "appraisalBoardIntro2", "appraisalBoardIntro2" }
	};

	private static List<KeyValuePair<ulong, string>> entries;

	private static HashSet<string> done;

	private static readonly Dictionary<string, float> sentAt = new Dictionary<string, float>(StringComparer.Ordinal);

	private static readonly List<MsgVsBookVisit> pending = new List<MsgVsBookVisit>();

	private static readonly HashSet<string> bookedHere = new HashSet<string>(StringComparer.Ordinal);

	internal static int Sent;

	internal static int BookedCount;

	internal static string LastBooked = "";

	private static string DoneFile => Paths.Under("versus-bookings-done.json");

	[SystemInit]
	internal static void Init()
	{
		Versus.RegisterKind(KVisit, null, ClientVisit);
		Versus.RegisterKind(KDone, ServerDone, null);
	}

	private static void EnsureHost()
	{
		if (entries != null)
		{
			return;
		}
		entries = new List<KeyValuePair<ulong, string>>();
		done = new HashSet<string>(StringComparer.Ordinal);
		try
		{
			foreach (string text in ServerConfig.Load().versusBookVisitors ?? new List<string>())
			{
				string[] parts = (text ?? "").Split(new char[1] { ':' }, 2);
				if (parts.Length != 2 || !ulong.TryParse(parts[0].Trim(), out ulong steam) || !Allowed.TryGetValue(parts[1].Trim(), out string id))
				{
					Log.Warn("versus: versusBookVisitors entry not used (want \"<steam id>:<visitor>\", visitor one of " + string.Join(", ", Allowed.Keys) + "): " + text);
					continue;
				}
				entries.Add(new KeyValuePair<ulong, string>(steam, id));
			}
			if (File.Exists(DoneFile))
			{
				foreach (JToken t in JArray.Parse(File.ReadAllText(DoneFile)))
				{
					done.Add((string)t ?? "");
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: reading the visitor bookings threw: " + ex.Message);
		}
		if (entries.Count > 0)
		{
			Log.Info("versus: visitor bookings in the config: " + entries.Count + ", already delivered: " + done.Count);
		}
	}

	private static string Key(ulong steam, string id)
	{
		return steam + ":" + id;
	}

	/// Host: a player's status came in; any booking of theirs not yet delivered goes to them (again after a minute).
	internal static void OnStatus(int player, ulong steam)
	{
		if (!Net.LinkServer || steam == 0L)
		{
			return;
		}
		EnsureHost();
		float now = Time.realtimeSinceStartup;
		foreach (KeyValuePair<ulong, string> entry in entries)
		{
			if (entry.Key != steam)
			{
				continue;
			}
			string key = Key(entry.Key, entry.Value);
			if (done.Contains(key) || (sentAt.TryGetValue(key, out float at) && now - at < 60f))
			{
				continue;
			}
			sentAt[key] = now;
			Sent++;
			Log.Info("versus: booking " + entry.Value + " for " + Net.PlayerName(player));
			Versus.ToPlayer(player, KVisit, new MsgVsBookVisit
			{
				key = key,
				id = entry.Value
			});
		}
	}

	/// Host: /visit <player> <visitor> books a story visitor on that player's shop for their next morning.
	internal static string ChatCommand(int from, string args)
	{
		if (!Net.Versus || !Net.LinkHost || from != Net.LocalPlayer)
		{
			return "Only the host can book visitors.";
		}
		List<PlayerInfo> players = Net.Players.Values.Where((PlayerInfo p) => p != null).ToList();
		string list = string.Join(", ", players.Select((PlayerInfo p) => p.Name));
		string usage = "/visit <player> <visitor>: the visitor comes to that player's shop at their next morning. Visitors: " + string.Join(", ", Allowed.Keys) + ". Players: " + list + ".";
		string text = (args ?? "").Trim();
		int cut = text.LastIndexOf(' ');
		if (cut <= 0)
		{
			return usage;
		}
		string name = text.Substring(0, cut).Trim();
		if (!Allowed.TryGetValue(text.Substring(cut + 1).Trim(), out string id))
		{
			return "Unknown visitor '" + text.Substring(cut + 1).Trim() + "'. " + usage;
		}
		List<PlayerInfo> found = players.Where((PlayerInfo p) => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
		if (found.Count == 0)
		{
			found = players.Where((PlayerInfo p) => (p.Name ?? "").IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
		}
		if (found.Count != 1)
		{
			return ((found.Count == 0) ? ("Nobody called '" + name + "' is in the run right now. ") : ("'" + name + "' fits several players. ")) + "Players: " + list + ".";
		}
		PlayerInfo who = found[0];
		string key = "cmd:" + who.SteamId + ":" + id + ":" + Clock.Ms;
		Sent++;
		Log.Info("versus: /visit: booking " + id + " for " + who.Name);
		Versus.ToPlayer(who.Id, KVisit, new MsgVsBookVisit
		{
			key = key,
			id = id
		});
		return StoreClientListDict.GetClientDisplayName(id) + " is booked for " + who.Name + "'s next morning.";
	}

	private static void ServerDone(int player, JToken d)
	{
		MsgVsBookDone m = Wire.To<MsgVsBookDone>(d);
		EnsureHost();
		if (m == null || string.IsNullOrEmpty(m.key))
		{
			return;
		}
		if (m.key.StartsWith("cmd:", StringComparison.Ordinal))
		{
			Log.Info("versus: " + Net.PlayerName(player) + "'s game booked " + m.key);
			return;
		}
		if (!done.Add(m.key))
		{
			return;
		}
		Log.Info("versus: " + Net.PlayerName(player) + "'s game booked " + m.key);
		try
		{
			File.WriteAllText(DoneFile, new JArray(done.ToArray()).ToString());
		}
		catch (Exception ex)
		{
			Log.Warn("versus: saving the delivered visitor bookings threw: " + ex.Message);
		}
	}

	private static void ClientVisit(JToken d)
	{
		MsgVsBookVisit m = Wire.To<MsgVsBookVisit>(d);
		if (m == null || string.IsNullOrEmpty(m.key) || !Allowed.Values.Contains(m.id) || pending.Any((MsgVsBookVisit p) => p.key == m.key))
		{
			return;
		}
		pending.Add(m);
		Tick();
	}

	/// This copy: books what the host sent once the shop is loaded, then tells the host.
	internal static void Tick()
	{
		if (pending.Count == 0)
		{
			return;
		}
		PlayerStore ps = Game.Store;
		if (ps == null || !Game.ShopLoaded)
		{
			return;
		}
		foreach (MsgVsBookVisit m in pending.ToList())
		{
			pending.Remove(m);
			if (bookedHere.Contains(m.key))
			{
				Versus.ToHost(KDone, new MsgVsBookDone { key = m.key });
				continue;
			}
			bool waiting = (ps.futurStoreClientIdQueue?.Contains(m.id) ?? false) || (ps.storeClientManager?.clientStack?.Any((StoreClient c) => c?.identifier == m.id) ?? false) || ps.currentClientInstance?.GetClientBlueprint()?.identifier == m.id;
			if (waiting)
			{
				Log.Info("versus: the host booked " + m.id + " for us; they are already on their way");
			}
			else
			{
				try
				{
					ps.QueueFuturClient(m.id, 1);
				}
				catch (Exception ex)
				{
					Log.Error("versus: booking " + m.id + " threw: " + ex);
					continue;
				}
				if (!(ps.futurStoreClientIdQueue?.Contains(m.id) ?? false))
				{
					Log.Warn("versus: the host booked " + m.id + " for us; the game did not take it");
					continue;
				}
				BookedCount++;
				LastBooked = m.id;
				Log.Info("versus: the host booked " + m.id + " for us: they come at our next morning");
				ProbablyTogether.UI.Notices.Show(Lang.Trf("{0} comes to your shop tomorrow.", StoreClientListDict.GetClientDisplayName(m.id) ?? m.id), "versus");
			}
			bookedHere.Add(m.key);
			Versus.ToHost(KDone, new MsgVsBookDone { key = m.key });
		}
	}
}
