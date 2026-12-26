using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Lang = ProbablyTogether.UI.Lang;
using Random = System.Random;

namespace ProbablyTogether.Systems;

/// One row of the lobby's table.
public sealed class LobbyPlayer
{
	/// The player's id this session; 0 for a player of a loaded save who is not connected.
	public int id;

	public string name = "";

	public string steam = "";

	/// A game StartType name; the shop starts this player with it unless it is dealt at random.
	public string trade = "APPRENTICE";

	public List<string> perks = new List<string>();

	public bool randomTrade;

	public bool randomPerks;

	public bool ready;

	public bool offline;

	/// The trade and perks come from the save and cannot change.
	public bool locked;

	public bool host;

	/// Host, at Start: the trade and perks dealt at random for this row (null: not dealt).
	public string dealt;

	public List<string> dealtPerks;
}

/// The lobby as everyone sees it ("lobby.state", host to each player).
public sealed class MsgLobby
{
	public int you;

	public string name = "";

	public bool versus;

	public bool loaded;

	public int maxPlayers = 4;

	public bool ownTrades = true;

	public bool forceTrade;

	public bool forcePerks;

	public string difficulty = "normal";

	/// The host's Skip intro; a trade that cannot play the intro skips it whatever this says (LobbyNet.IntroForced).
	public bool skipIntro = true;

	/// Counts the lobbies the host opened this session: a new one after the host changed the save.
	public int session;

	public List<LobbyPlayer> players = new List<LobbyPlayer>();
}

/// A player's own trade and perks ("lobby.choice", player to host).
public sealed class MsgLobbyChoice
{
	public string trade;

	public List<string> perks = new List<string>();

	public bool randomTrade;

	public bool randomPerks;
}

/// "lobby.ready", player to host.
public sealed class MsgLobbyReady
{
	public bool ready;
}

/// "lobby.back", host to each player in the shop: the host went back to the lobby; load the menu and stay connected.
public sealed class MsgLobbyBack
{
}

/// "lobby.start", host to each player: the shop opens.
public sealed class MsgLobbyStart
{
	public bool versus;

	/// The trade the host dealt this player at random (null: their own pick stands).
	public string trade;
}

/// "lobby.refused", host to a player: their choice was not taken.
public sealed class MsgLobbyRefused
{
	public string why = "";
}

/// The pregame lobby: the host holds its state and sends it to every lobby player, who send their ready and choices.
/// Players wait in it on their connection (Server.PeerState.Lobby) and are admitted to the shop at Start as late
/// joiners are; their choices reach the shop through the seat systems (co-op) or their own NewGameData (Rival Shops).
public static class LobbyNet
{
	internal const string KState = "lobby.state";

	internal const string KChoice = "lobby.choice";

	internal const string KReady = "lobby.ready";

	internal const string KStart = "lobby.start";

	internal const string KRefused = "lobby.refused";

	internal const string KBack = "lobby.back";

	internal static int Backs;

	private static int sessions;

	/// Lobbies this player has been in on this connection, one more each time the host changes the save.
	internal static int ClientSessions;

	private static int lastSession = -1;

	private static float refreshAt;

	// Host
	private static bool hosting;

	private static bool starting;

	private static MsgLobby state;

	private static float stateSentAt;

	private static readonly Dictionary<int, KeyValuePair<LobbyPlayer, float>> pending = new Dictionary<int, KeyValuePair<LobbyPlayer, float>>();

	private static float nextApply;

	/// The Start's draws are made already (the host's own start reads its row first).
	private static bool dealtNow;

	// Player
	private static MsgLobby view;

	/// The last state from the host, as it came.
	private static string viewSent;

	private static bool clientStarting;

	private static bool awaitTrade;

	private static bool awaitPerks;

	private static float awaitSince = -1f;

	internal static int Starts;

	/// The server takes joins into its lobby: open, or started and the shop still loading.
	internal static bool Taking => hosting && Net.LinkServer;

	/// This copy hosts an open lobby.
	internal static bool Hosting => hosting && !starting;

	/// The lobby this copy shows (host or player), or null.
	internal static MsgLobby View => hosting ? state : view;

	/// This copy's own player id in the lobby.
	internal static int Me => hosting ? Net.LocalPlayer : (view?.you ?? 0);

	internal static LobbyPlayer Mine => View?.players.FirstOrDefault((LobbyPlayer p) => p.id == Me && Me != 0);

	/// A player who pressed nothing yet; the host's own included.
	internal static bool AllReady => state != null && state.players.Where((LobbyPlayer p) => !p.offline).All((LobbyPlayer p) => p.ready);

	/// The lobby's Start was pressed; this player is on the way into the shop.
	internal static bool ClientStarting => clientStarting;

	[SystemInit]
	internal static void Init()
	{
		Net.Disconnected += delegate(string why)
		{
			if (Net.ToLobby)
			{
				return;
			}
			if (view != null)
			{
				Log.Info("lobby: left the lobby (" + why + ")");
			}
			view = null;
			clientStarting = false;
			ProbablyTogether.UI.Lobby.Closed();
		};
	}

	// ---- Host

	/// Host: the lobby opens on a listening server. saved: the players a loaded save had, offline until they connect.
	internal static void HostOpen(string name, bool versus, bool loaded, int maxPlayers, bool ownTrades, string difficulty, List<LobbyPlayer> saved)
	{
		hosting = true;
		starting = false;
		dealtNow = false;
		pending.Clear();
		state = new MsgLobby
		{
			session = ++sessions,
			name = name ?? "",
			versus = versus,
			loaded = loaded,
			maxPlayers = maxPlayers,
			ownTrades = ownTrades,
			difficulty = difficulty ?? ""
		};
		foreach (LobbyPlayer item in saved ?? new List<LobbyPlayer>())
		{
			item.id = 0;
			item.offline = true;
			item.ready = false;
			item.host = false;
			state.players.Add(item);
		}
		string text = ServerMode.HostName();
		ulong num = ServerMode.HostSteamId();
		LobbyPlayer lobbyPlayer = Returning(num, text) ?? new LobbyPlayer();
		if (!state.players.Contains(lobbyPlayer))
		{
			state.players.Insert(0, lobbyPlayer);
		}
		lobbyPlayer.id = Net.LocalPlayer;
		lobbyPlayer.name = text;
		lobbyPlayer.steam = num.ToString(CultureInfo.InvariantCulture);
		lobbyPlayer.offline = false;
		lobbyPlayer.host = true;
		foreach (Server.Peer item2 in Server.LobbyPeers())
		{
			LobbyPlayer lobbyPlayer2 = Returning(item2.Info.SteamId, item2.Info.Name) ?? new LobbyPlayer();
			if (!state.players.Contains(lobbyPlayer2))
			{
				state.players.Add(lobbyPlayer2);
			}
			lobbyPlayer2.id = item2.Info.Id;
			lobbyPlayer2.name = item2.Info.Name;
			lobbyPlayer2.steam = item2.Info.SteamId.ToString(CultureInfo.InvariantCulture);
			lobbyPlayer2.offline = false;
			lobbyPlayer2.ready = false;
		}
		Log.Info("lobby: open for '" + state.name + "' (" + (versus ? "Rival Shops" : "co-op") + (loaded ? (", a loaded save with " + (saved?.Count ?? 0) + " player(s)") : ", a new shop") + ", up to " + maxPlayers + " player(s), difficulty " + state.difficulty + ")");
		Changed();
	}

	/// Host: the lobby closes before its shop started; its players go back to their menu with the reason.
	internal static void HostClose(string reason)
	{
		if (!hosting)
		{
			return;
		}
		foreach (Server.Peer item in Server.LobbyPeers())
		{
			Server.RefuseLobby(item, reason);
		}
		Log.Info("lobby: closed (" + reason + ")");
		hosting = false;
		starting = false;
		state = null;
		pending.Clear();
	}

	/// Host: the lobby's save is changed: this lobby goes, its connected players stay for the next one.
	internal static void HostDetach()
	{
		if (!hosting)
		{
			return;
		}
		Log.Info("lobby: '" + state?.name + "' makes way for another save; " + Server.LobbyPeers().Count + " player(s) stay");
		hosting = false;
		starting = false;
		state = null;
		pending.Clear();
	}

	/// The players online in the lobby, the host among them: Steam id and name.
	internal static List<KeyValuePair<string, string>> Online()
	{
		return (state?.players ?? new List<LobbyPlayer>()).Where((LobbyPlayer p) => !p.offline).Select((LobbyPlayer p) => new KeyValuePair<string, string>(p.steam ?? "", p.name ?? "")).ToList();
	}

	/// The saved row of a player coming back, matched by Steam id, else by name.
	private static LobbyPlayer Returning(ulong steam, string name)
	{
		if (state == null)
		{
			return null;
		}
		string text = steam.ToString(CultureInfo.InvariantCulture);
		LobbyPlayer lobbyPlayer = (steam != 0L) ? state.players.FirstOrDefault((LobbyPlayer p) => p.offline && p.steam == text) : null;
		return lobbyPlayer ?? state.players.FirstOrDefault((LobbyPlayer p) => p.offline && (p.steam == "" || p.steam == "0") && string.Equals(p.name, name, StringComparison.OrdinalIgnoreCase));
	}

	internal static void ServerJoined(PlayerInfo p)
	{
		if (!hosting || p == null)
		{
			return;
		}
		LobbyPlayer lobbyPlayer = Returning(p.SteamId, p.Name);
		if (lobbyPlayer == null)
		{
			lobbyPlayer = new LobbyPlayer();
			state.players.Add(lobbyPlayer);
		}
		lobbyPlayer.id = p.Id;
		lobbyPlayer.name = p.Name;
		lobbyPlayer.steam = p.SteamId.ToString(CultureInfo.InvariantCulture);
		lobbyPlayer.offline = false;
		lobbyPlayer.ready = false;
		Log.Info("lobby: " + p.Name + " is in the lobby" + (lobbyPlayer.locked ? " (back in the save, with what they had)" : ""));
		if (starting)
		{
			// Started already: the shop is loading; they go in with the others.
			Send(p.Id, KStart, new MsgLobbyStart
			{
				versus = state.versus
			});
		}
		Changed();
	}

	internal static void ServerLeft(PlayerInfo p)
	{
		if (!hosting || p == null)
		{
			return;
		}
		LobbyPlayer lobbyPlayer = state.players.FirstOrDefault((LobbyPlayer x) => x.id == p.Id);
		if (lobbyPlayer != null)
		{
			if (state.loaded && lobbyPlayer.locked)
			{
				lobbyPlayer.offline = true;
				lobbyPlayer.ready = false;
				lobbyPlayer.id = 0;
			}
			else
			{
				state.players.Remove(lobbyPlayer);
			}
		}
		Changed();
	}

	internal static void OnServerFrame(int player, string kind, JToken d)
	{
		if (!Hosting)
		{
			return;
		}
		try
		{
			switch (kind)
			{
			case KChoice:
				Choose(player, Wire.To<MsgLobbyChoice>(d));
				break;
			case KReady:
				Ready(player, Wire.To<MsgLobbyReady>(d)?.ready ?? false);
				break;
			default:
				Log.Warn("lobby: unexpected " + kind + " from " + Net.PlayerName(player));
				break;
			}
		}
		catch (Exception ex)
		{
			Log.Error("lobby: " + kind + " from player " + player + " threw: " + ex);
		}
	}

	private static void Choose(int player, MsgLobbyChoice m)
	{
		LobbyPlayer lobbyPlayer = state?.players.FirstOrDefault((LobbyPlayer p) => p.id == player && !p.offline);
		if (lobbyPlayer == null || m == null || lobbyPlayer.locked)
		{
			return;
		}
		string text = lobbyPlayer.trade;
		if (Enum.TryParse<NewGameData.StartType>(m.trade ?? "", ignoreCase: true, out var result) && (int)result != 0)
		{
			text = result.ToString();
		}
		List<string> list = (m.perks ?? new List<string>()).Where((string id) => Perks.Def(id) != null).Distinct().Take(12).ToList();
		// Two players asking for one trade at once: the first one has it.
		string text2 = null;
		if (!m.randomTrade && !state.forceTrade)
		{
			if (!ServerMode.PlayableScenarioList().Any((KeyValuePair<string, string> s) => string.Equals(s.Key, text, StringComparison.OrdinalIgnoreCase)))
			{
				text2 = Lang.Tr("That is not a trade this shop offers.");
			}
			else
			{
				LobbyPlayer lobbyPlayer2 = TradeHolder(state, text, player);
				if (lobbyPlayer2 != null)
				{
					text2 = Lang.Trf("{0} has this trade.", lobbyPlayer2.name);
				}
			}
		}
		if (text2 == null && !m.randomPerks && !state.forcePerks)
		{
			foreach (string item in list)
			{
				string text3 = PerkLock(state, item, player);
				if (text3 != null)
				{
					text2 = Perks.NameOfPerk(item) + ": " + text3 + ".";
					break;
				}
			}
		}
		if (text2 != null)
		{
			Log.Info("lobby: " + lobbyPlayer.name + "'s choice refused: " + text2);
			if (player == Net.LocalPlayer)
			{
				ProbablyTogether.UI.Lobby.Refused(text2);
			}
			else
			{
				Send(player, KRefused, new MsgLobbyRefused
				{
					why = text2
				});
			}
			Changed();
			return;
		}
		lobbyPlayer.trade = text;
		lobbyPlayer.perks = list;
		lobbyPlayer.randomTrade = m.randomTrade;
		lobbyPlayer.randomPerks = m.randomPerks;
		lobbyPlayer.dealt = null;
		lobbyPlayer.dealtPerks = null;
		dealtNow = false;
		Log.Info("lobby: " + lobbyPlayer.name + " chose " + Describe(lobbyPlayer));
		Changed();
	}

	/// The trade a row holds against the others: its pick, its draw, none while it waits to be dealt one.
	private static string HeldTrade(LobbyPlayer p, MsgLobby m)
	{
		if (p.dealt != null)
		{
			return p.dealt;
		}
		if (!p.locked && (p.randomTrade || m.forceTrade))
		{
			return null;
		}
		return p.trade;
	}

	private static List<string> HeldPerks(LobbyPlayer p, MsgLobby m)
	{
		if (p.dealtPerks != null)
		{
			return p.dealtPerks;
		}
		if (!p.locked && (p.randomPerks || m.forcePerks))
		{
			return new List<string>();
		}
		return p.perks ?? new List<string>();
	}

	private static bool Other(LobbyPlayer p, int me)
	{
		return p.id == 0 || p.id != me;
	}

	/// Uniquely Qualified: the other row holding this trade, or null. Apprentice and Rock Bottom are everyone's.
	internal static LobbyPlayer TradeHolder(MsgLobby m, string trade, int me)
	{
		if (m == null || !m.ownTrades || string.IsNullOrEmpty(trade) || Specs.Shareable(trade))
		{
			return null;
		}
		return m.players.FirstOrDefault((LobbyPlayer p) => Other(p, me) && string.Equals(HeldTrade(p, m), trade, StringComparison.OrdinalIgnoreCase));
	}

	/// Co-op: why this perk is another row's (a one-per-shop perk, or a shop perk that excludes it), or null.
	internal static string PerkLock(MsgLobby m, string id, int me)
	{
		if (m == null || m.versus || !m.ownTrades)
		{
			return null;
		}
		int num = Perks.KindOf(id);
		if (num == 0)
		{
			return null;
		}
		foreach (LobbyPlayer player in m.players)
		{
			if (!Other(player, me))
			{
				continue;
			}
			List<string> list = HeldPerks(player, m);
			if (num == Perks.Unique && list.Contains(id))
			{
				return Lang.Trf("{0} has it", player.name);
			}
			if (num == Perks.Personal)
			{
				continue;
			}
			foreach (string item in list)
			{
				if (item != id && Perks.KindOf(item) != Perks.Personal && Perks.Excludes(id, item))
				{
					return Lang.Trf("{0} has {1}", player.name, Perks.NameOfPerk(item));
				}
			}
		}
		return null;
	}

	/// Host: rows that hold their own picks again (the host stopped dealing at random) keep only what nobody above
	/// them holds; a trade taken above falls back to Apprentice, a perk taken above is dropped.
	private static void Settle()
	{
		MsgLobby msgLobby = new MsgLobby
		{
			versus = state.versus,
			ownTrades = state.ownTrades,
			forceTrade = state.forceTrade,
			forcePerks = state.forcePerks
		};
		foreach (LobbyPlayer item in state.players.OrderBy((LobbyPlayer p) => (!p.locked) ? 1 : 0).ToList())
		{
			if (!item.locked)
			{
				string text = HeldTrade(item, state);
				if (text != null && TradeHolder(msgLobby, text, item.id) != null)
				{
					Log.Info("lobby: " + item.name + "'s " + text + " is somebody else's now; back to Apprentice");
					item.trade = "APPRENTICE";
				}
				int count = item.perks.Count;
				item.perks = item.perks.Where((string id) => PerkLock(msgLobby, id, item.id) == null).ToList();
				if (item.perks.Count != count)
				{
					Log.Info("lobby: " + item.name + " loses " + (count - item.perks.Count) + " perk(s) somebody else has now");
				}
			}
			msgLobby.players.Add(item);
		}
	}

	/// Host, at Start: every random trade and perks are dealt now, one row after another, within the locks.
	internal static void Deal()
	{
		if (!Hosting)
		{
			return;
		}
		Random random = new Random(unchecked(Environment.TickCount * 31 + state.players.Count));
		List<string> list = ServerMode.PlayableScenarioList().Select((KeyValuePair<string, string> s) => s.Key).ToList();
		foreach (LobbyPlayer item in state.players)
		{
			item.dealt = null;
			item.dealtPerks = null;
		}
		Settle();
		foreach (LobbyPlayer p in state.players)
		{
			if (p.offline || p.locked)
			{
				continue;
			}
			if (p.randomTrade || state.forceTrade)
			{
				List<string> list2 = list.Where((string t) => TradeHolder(state, t, p.id) == null).ToList();
				p.dealt = (list2.Count > 0) ? list2[random.Next(list2.Count)] : "APPRENTICE";
			}
			if (!state.versus && (p.randomPerks || state.forcePerks))
			{
				int id = p.id;
				p.dealtPerks = RandomStarts.DrawPerks(Math.Max(1, id), (string perk) => PerkLock(state, perk, id));
			}
			if (p.dealt != null || p.dealtPerks != null)
			{
				Log.Info("lobby: " + p.name + " is dealt " + (p.dealt ?? "their own trade") + "; " + ((p.dealtPerks != null) ? ("[" + string.Join(", ", p.dealtPerks) + "]") : "their own perks"));
			}
		}
		dealtNow = true;
	}

	private static void Ready(int player, bool ready)
	{
		LobbyPlayer lobbyPlayer = state?.players.FirstOrDefault((LobbyPlayer p) => p.id == player && !p.offline);
		if (lobbyPlayer != null && lobbyPlayer.ready != ready)
		{
			lobbyPlayer.ready = ready;
			Log.Info("lobby: " + lobbyPlayer.name + (ready ? " is ready" : " is not ready"));
			Changed();
		}
	}

	internal static void SetForce(bool trade, bool perks)
	{
		if (Hosting && !state.loaded && (state.forceTrade != trade || state.forcePerks != perks))
		{
			state.forceTrade = trade;
			state.forcePerks = perks;
			Settle();
			Log.Info("lobby: random for every player: trade " + trade + ", perks " + perks);
			Changed();
		}
	}

	/// The intro cannot play: a row's trade skips it (Fence, Rock Bottom, Gunsmith, Chemist), a row may be dealt such a
	/// trade at random, or every player starts a shop of their own (Rival Shops).
	internal static bool IntroForced(MsgLobby m)
	{
		if (m == null)
		{
			return false;
		}
		foreach (LobbyPlayer player in m.players)
		{
			if (!player.locked && (player.randomTrade || m.forceTrade))
			{
				return true;
			}
			if (Enum.TryParse<NewGameData.StartType>(player.trade ?? "", ignoreCase: true, out var result) && (int)result != 0 && (StartingScenario.GetByStartType(result)?.skipIntro ?? false))
			{
				return true;
			}
		}
		return false;
	}

	/// The shop starts without the intro.
	internal static bool SkipsIntro(MsgLobby m)
	{
		return m == null || m.skipIntro || IntroForced(m);
	}

	internal static void SetSkipIntro(bool on)
	{
		if (Hosting && !state.loaded && state.skipIntro != on)
		{
			state.skipIntro = on;
			Log.Info("lobby: skip intro " + on);
			Changed();
		}
	}

	/// The players in the lobby besides this copy's own.
	internal static int Others => View?.players.Count((LobbyPlayer p) => !p.offline && p.id != Me) ?? 0;

	internal static void SetDifficulty(string id)
	{
		if (Hosting && !state.loaded && !string.IsNullOrEmpty(id) && id != state.difficulty)
		{
			state.difficulty = id;
			Log.Info("lobby: difficulty " + id);
			Changed();
		}
	}

	/// The local player's own ready; a player sends it to the host.
	internal static void SetReady(bool ready)
	{
		if (hosting)
		{
			Ready(Net.LocalPlayer, ready);
		}
		else if (view != null)
		{
			Client.Send(Wire.Encode(KReady, new MsgLobbyReady
			{
				ready = ready
			}));
		}
	}

	/// The local player's own trade and perks.
	internal static void SetChoice(string trade, List<string> perks, bool randomTrade, bool randomPerks)
	{
		MsgLobbyChoice msgLobbyChoice = new MsgLobbyChoice
		{
			trade = trade,
			perks = perks ?? new List<string>(),
			randomTrade = randomTrade,
			randomPerks = randomPerks
		};
		if (hosting)
		{
			Choose(Net.LocalPlayer, msgLobbyChoice);
		}
		else if (view != null)
		{
			Client.Send(Wire.Encode(KChoice, msgLobbyChoice));
		}
	}

	/// Host: Start. Every lobby player goes to the loading screen; the caller starts the host's own shop.
	internal static void HostStart()
	{
		if (!Hosting)
		{
			return;
		}
		if (!dealtNow)
		{
			Deal();
		}
		dealtNow = false;
		starting = true;
		Starts++;
		List<Server.Peer> list = Server.LobbyPeers();
		Log.Info("lobby: Start with " + (list.Count + 1) + " player(s): " + string.Join("; ", state.players.Where((LobbyPlayer p) => !p.offline).Select((LobbyPlayer p) => p.name + " " + Describe(p))));
		foreach (Server.Peer item in list)
		{
			int id = item.Info.Id;
			Send(id, KStart, new MsgLobbyStart
			{
				versus = state.versus,
				trade = state.players.FirstOrDefault((LobbyPlayer p) => p.id == id)?.dealt
			});
		}
		if (state.versus)
		{
			// Each player's copy starts its own shop at the run's welcome.
			foreach (Server.Peer item2 in list)
			{
				Server.AdmitFromLobby(item2);
			}
			hosting = false;
			starting = false;
		}
	}

	/// Co-op, the shop is up: the lobby's players are let in, and what they chose waits for their seat.
	private static void AdmitAll()
	{
		foreach (Server.Peer item in Server.LobbyPeers())
		{
			LobbyPlayer lobbyPlayer = state.players.FirstOrDefault((LobbyPlayer p) => p.id == item.Info.Id);
			Server.AdmitFromLobby(item);
			int num = item.Info?.Seat ?? 0;
			if (lobbyPlayer != null && !lobbyPlayer.locked && num > 0 && item.State != Server.PeerState.Handshake)
			{
				pending[num] = new KeyValuePair<LobbyPlayer, float>(lobbyPlayer, Time.realtimeSinceStartup);
			}
		}
		Log.Info("lobby: the shop is up; the lobby's players are let in" + ((pending.Count > 0) ? ("; " + pending.Count + " player(s)' choices wait for their seat") : ""));
		hosting = false;
		starting = false;
		state = null;
	}

	/// Server: a seated lobby player gets the trade and perks they chose, once their bay is there.
	private static void ApplyPending()
	{
		if (!Bays.Enabled)
		{
			pending.Clear();
			return;
		}
		if (HostTrip.Out || Outings.AnyOut || Dispatch.InRequest || ServerMode.SettingUpNewRun)
		{
			return;
		}
		foreach (int item in pending.Keys.ToList())
		{
			LobbyPlayer key = pending[item].Key;
			int num = PlayerOf(item);
			if (num == 0 || Bays.BayOf(item) == null)
			{
				if (Time.realtimeSinceStartup - pending[item].Value > 120f)
				{
					pending.Remove(item);
				}
				continue;
			}
			pending.Remove(item);
			if (Specs.Of(item) == null)
			{
				if (key.dealt != null && Specs.HeldBy(key.dealt) == 0)
				{
					Specs.PickFor(num, key.dealt, dealt: true);
				}
				else
				{
					// A draw somebody took meanwhile (a late joiner) is drawn again.
					Specs.PickFor(num, (key.dealt != null || key.randomTrade || RandomStarts.ForceTrade) ? RandomStarts.Pick : key.trade);
				}
			}
			if (Perks.Enabled && !Perks.Picked(item))
			{
				if (key.dealtPerks != null || key.randomPerks || RandomStarts.ForcePerks)
				{
					int seat = item;
					List<string> list = key.dealtPerks;
					if (list == null || Perks.Refusal(seat, list) != null)
					{
						list = RandomStarts.DrawPerks(seat, (string id) => Perks.LockReason(seat, id));
					}
					Perks.Deal(num, list.ToList(), random: true, tell: true);
				}
				else
				{
					Perks.Deal(num, key.perks.ToList(), random: false);
				}
			}
			Log.Info("lobby: " + Members.NameOf(item) + " (seat " + item + ") starts with what they chose in the lobby: " + (Specs.Of(item) ?? "no trade yet") + "; [" + string.Join(", ", Perks.Of(item).Ids) + "]");
		}
	}

	private static int PlayerOf(int seat)
	{
		foreach (KeyValuePair<int, PlayerInfo> player in Net.Players)
		{
			if (player.Value != null && player.Value.Seat == seat)
			{
				return player.Key;
			}
		}
		return 0;
	}

	private static void Changed()
	{
		stateSentAt = -100f;
		ProbablyTogether.UI.Lobby.Refresh();
	}

	private static void SendState()
	{
		stateSentAt = Time.realtimeSinceStartup;
		foreach (Server.Peer item in Server.LobbyPeers())
		{
			state.you = item.Info.Id;
			item.Conn.Send(Wire.Encode(KState, state));
		}
		state.you = Net.LocalPlayer;
	}

	private static void Send(int player, string kind, object msg)
	{
		foreach (Server.Peer item in Server.LobbyPeers())
		{
			if (item.Info.Id == player)
			{
				item.Conn.Send(Wire.Encode(kind, msg));
			}
		}
	}

	internal static string Describe(LobbyPlayer p)
	{
		if (p == null)
		{
			return "-";
		}
		return (p.randomTrade ? "random trade" : p.trade) + ", " + (p.randomPerks ? "random perks" : ("[" + string.Join(", ", p.perks) + "]")) + (p.locked ? " (from the save)" : "");
	}

	// ---- Player

	internal static void OnClientFrame(string kind, JToken d)
	{
		try
		{
			switch (kind)
			{
			case KState:
				ClientLobby(Wire.To<MsgLobby>(d));
				break;
			case KStart:
				ClientStart(Wire.To<MsgLobbyStart>(d));
				break;
			case KRefused:
				ProbablyTogether.UI.Lobby.Refused(Wire.To<MsgLobbyRefused>(d)?.why ?? "");
				break;
			case KBack:
				ClientBack();
				break;
			default:
				Log.Warn("lobby: unexpected " + kind + " from the host");
				break;
			}
		}
		catch (Exception ex)
		{
			Log.Error("lobby: " + kind + " threw: " + ex);
		}
	}

	private static void ClientLobby(MsgLobby m)
	{
		if (m == null || m.players == null)
		{
			return;
		}
		bool flag = view == null;
		// The host sends the state every few seconds as well: the same state again leaves the screens as they are.
		string text = Newtonsoft.Json.JsonConvert.SerializeObject(m);
		bool flag2 = !flag && text == viewSent;
		viewSent = text;
		view = m;
		if (m.session != lastSession)
		{
			lastSession = m.session;
			ClientSessions++;
		}
		Client.ServerName = m.name ?? Client.ServerName;
		if (flag && Client.State == ProbablyTogether.ClientState.Handshake)
		{
			Client.State = ProbablyTogether.ClientState.Lobby;
			Log.Info("lobby: in the lobby of '" + m.name + "' as player " + m.you + " (" + (m.versus ? "Rival Shops" : "co-op") + ", " + m.players.Count + " player(s))");
			try
			{
				ProbablyTogether.UI.JoinMenu.OnJoined();
				ProbablyTogether.UI.JoinMenu.CloseDialog();
				ProbablyTogether.UI.HostPanels.CloseJoin();
			}
			catch
			{
			}
		}
		if (!clientStarting && !(flag2 && ProbablyTogether.UI.Lobby.Up))
		{
			ProbablyTogether.UI.Lobby.Refresh();
		}
	}

	/// The host went back to the lobby: this copy leaves the shop for the menu, still connected, and waits there for
	/// the lobby under the loading screen.
	private static void ClientBack()
	{
		Backs++;
		Log.Info("lobby: the host went back to the lobby; we follow, still connected");
		view = null;
		viewSent = null;
		clientStarting = false;
		ProbablyTogether.UI.LoadingScreen.CoverBackToLobby();
		Net.ToLobby = true;
		try
		{
			Net.LeaveSession();
			Net.RaiseDisconnected("the host went back to the lobby");
		}
		finally
		{
			Net.ToLobby = false;
		}
		Client.State = ProbablyTogether.ClientState.Lobby;
		if (!ProbablyTogether.UI.Ui.AtMenu)
		{
			Game.ToMainMenu("the host went back to the lobby");
		}
	}

	private static void ClientStart(MsgLobbyStart m)
	{
		if (view == null || clientStarting)
		{
			return;
		}
		clientStarting = true;
		LobbyPlayer mine = Mine;
		Log.Info("lobby: the host started the shop" + ((mine != null) ? ("; we start with " + Describe(mine)) : ""));
		awaitTrade = mine != null && !mine.locked && !view.versus;
		awaitPerks = awaitTrade;
		awaitSince = -1f;
		if (mine != null && view.versus)
		{
			bool flag = !string.IsNullOrEmpty(m?.trade);
			Versus.StartWith(flag ? m.trade : mine.trade, mine.perks, !flag && (mine.randomTrade || view.forceTrade), mine.randomPerks || view.forcePerks, flag);
		}
		ProbablyTogether.UI.Lobby.Closed();
	}

	/// A co-op lobby player in the shop: the server is about to give them what they chose; the pick screens wait.
	internal static bool Awaiting(int seat, bool trade)
	{
		if (!(trade ? awaitTrade : awaitPerks))
		{
			return false;
		}
		if (trade ? (Specs.Of(seat) != null) : Perks.Picked(seat))
		{
			if (trade)
			{
				awaitTrade = false;
			}
			else
			{
				awaitPerks = false;
			}
			return false;
		}
		if (Bays.BayOf(seat) == null)
		{
			return true;
		}
		if (awaitSince < 0f)
		{
			awaitSince = Time.realtimeSinceStartup;
		}
		// A choice the shop refused (a trade someone has) leaves the player to pick on the game's screens.
		if (Time.realtimeSinceStartup - awaitSince > 8f)
		{
			awaitTrade = false;
			awaitPerks = false;
			return false;
		}
		return true;
	}

	[SystemTick]
	private static void Tick()
	{
		try
		{
			if (hosting)
			{
				if (!Net.LinkServer)
				{
					hosting = false;
					starting = false;
					state = null;
					return;
				}
				if (starting && !state.versus && Server.ShopReady && Game.ShopLoaded)
				{
					AdmitAll();
					return;
				}
				// Sent on a change, and every few seconds: it also keeps the lobby's connections alive.
				if (Time.realtimeSinceStartup - stateSentAt >= 4f)
				{
					SendState();
				}
			}
			// Back from the shop: the lobby shows as soon as the menu is up, not at the host's next state.
			if (view != null && !hosting && !clientStarting && Client.State == ProbablyTogether.ClientState.Lobby && ProbablyTogether.UI.Ui.AtMenu && !ProbablyTogether.UI.Lobby.Up && Time.realtimeSinceStartup >= refreshAt)
			{
				refreshAt = Time.realtimeSinceStartup + 0.5f;
				ProbablyTogether.UI.Lobby.Refresh();
			}
			if (clientStarting && (Client.State != ProbablyTogether.ClientState.Lobby || !ProbablyTogether.UI.Ui.AtMenu))
			{
				if (Client.State != ProbablyTogether.ClientState.Lobby)
				{
					view = null;
				}
				if (!ProbablyTogether.UI.Ui.AtMenu)
				{
					clientStarting = false;
				}
			}
			if (pending.Count > 0 && Net.IsServer && Game.ShopLoaded && Server.ShopReady && Time.realtimeSinceStartup >= nextApply)
			{
				nextApply = Time.realtimeSinceStartup + 0.5f;
				ApplyPending();
			}
		}
		catch (Exception ex)
		{
			if (Log.Allow("lobby|tick", 10000L, out var skipped))
			{
				Log.Error("lobby: tick threw" + Log.More(skipped) + ": " + ex);
			}
		}
	}
}
