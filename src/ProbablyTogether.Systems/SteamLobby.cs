using System;
using System.Collections.Generic;
using System.Globalization;
using ProbablyTogether.UI;
using Steamworks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProbablyTogether.Systems;

/// The Steam lobby behind a hosted shop. Friends find the shop through it (Join Game, invites), and only its members
/// may connect to the host through Steam. Player inviting happens in Steam's own friends list.
internal static class SteamLobby
{
	internal const string NoticeId = "bellun_probably_together.steam_notice";

	private const string HostKey = "pt_host";

	private const string ProtocolKey = "pt_protocol";

	private const string ModKey = "pt_mod";

	private const float RetrySeconds = 15f;

	/// Where a join asked for in Steam stands.
	private enum Step
	{
		None,
		Asked,
		Agreed,
		Leaving,
		Entering
	}

	private static CSteamID hosted;

	private static CSteamID guest;

	private static bool creating;

	private static float nextCreate;

	private static float nextUpdate;

	private static bool shownInviteOnly;

	private static bool shownJoinable;

	private static volatile HashSet<ulong> members = new HashSet<ulong>();

	private static CSteamID wanted;

	private static ulong wantedFrom;

	private static Step step;

	private static float leaveAt;

	private static bool hooked;

	private static Callback<GameLobbyJoinRequested_t> onJoinRequested;

	private static CallResult<LobbyCreated_t> onCreated;

	private static CallResult<LobbyEnter_t> onEntered;

	/// Test copies share one Steam account and never show up in Steam.
	private static bool Lab => !string.IsNullOrEmpty(Args.Data);

	internal static bool Available
	{
		get
		{
			try
			{
				return !Lab && !Ui.Headless && SteamManager.Initialized;
			}
			catch
			{
				return false;
			}
		}
	}

	/// This copy is in a shop's Steam lobby, so its player can invite.
	internal static bool CanInvite => hosted.IsValid() || guest.IsValid();

	internal static string NameOf(ulong id)
	{
		try
		{
			if (Available)
			{
				string name = SteamFriends.GetFriendPersonaName(new CSteamID(id));
				if (!string.IsNullOrWhiteSpace(name) && name != "[unknown]")
				{
					return name;
				}
			}
		}
		catch
		{
		}
		return Lang.Tr("the host");
	}

	[SystemTick]
	private static void Tick()
	{
		if (!Available)
		{
			return;
		}
		if (!hooked)
		{
			hooked = true;
			Hook();
		}
		HostTick();
		GuestTick();
		JoinTick();
		HostPanels.ShowInvite(CanInvite);
	}

	private static void Hook()
	{
		SteamHub.Hook();
		SteamHub.MayJoin = (ulong id) => members.Contains(id);
		onCreated = CallResult<LobbyCreated_t>.Create(OnCreated);
		onEntered = CallResult<LobbyEnter_t>.Create(OnEntered);
		onJoinRequested = Callback<GameLobbyJoinRequested_t>.Create(delegate(GameLobbyJoinRequested_t r)
		{
			Want(r.m_steamIDLobby, r.m_steamIDFriend.m_SteamID);
		});
		// Steam starts the game with the lobby on its command line when it was not running.
		string[] args = Environment.GetCommandLineArgs();
		for (int i = 0; i + 1 < args.Length; i++)
		{
			if (args[i] == "+connect_lobby" && ulong.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
			{
				Want(new CSteamID(id), 0uL);
			}
		}
	}

	private static void HostTick()
	{
		bool open = Server.Listening && SteamHub.Listening && Server.Config != null;
		if (!open)
		{
			if (hosted.IsValid())
			{
				SteamMatchmaking.LeaveLobby(hosted);
				Log.Info("steam: the shop's Steam lobby is closed");
				hosted = CSteamID.Nil;
				members = new HashSet<ulong>();
			}
			return;
		}
		if (!hosted.IsValid())
		{
			if (!creating && Time.realtimeSinceStartup >= nextCreate)
			{
				creating = true;
				nextCreate = Time.realtimeSinceStartup + RetrySeconds;
				shownInviteOnly = Server.Config.SteamInviteOnly;
				// Room for a player who drops and comes back before Steam notices.
				onCreated.Set(SteamMatchmaking.CreateLobby(LobbyType(shownInviteOnly), Server.Config.maxPlayers + 2));
			}
			return;
		}
		ReadMembers();
		if (Time.realtimeSinceStartup < nextUpdate)
		{
			return;
		}
		nextUpdate = Time.realtimeSinceStartup + 1f;
		if (shownInviteOnly != Server.Config.SteamInviteOnly)
		{
			shownInviteOnly = Server.Config.SteamInviteOnly;
			SteamMatchmaking.SetLobbyType(hosted, LobbyType(shownInviteOnly));
		}
		bool room = Server.LobbyCount() < Server.Config.maxPlayers;
		if (room != shownJoinable)
		{
			shownJoinable = room;
			SteamMatchmaking.SetLobbyJoinable(hosted, room);
		}
	}

	private static ELobbyType LobbyType(bool inviteOnly)
	{
		return inviteOnly ? ELobbyType.k_ELobbyTypePrivate : ELobbyType.k_ELobbyTypeFriendsOnly;
	}

	private static void ReadMembers()
	{
		int count = SteamMatchmaking.GetNumLobbyMembers(hosted);
		HashSet<ulong> now = new HashSet<ulong>();
		for (int i = 0; i < count; i++)
		{
			now.Add(SteamMatchmaking.GetLobbyMemberByIndex(hosted, i).m_SteamID);
		}
		if (!now.SetEquals(members))
		{
			ulong own = SteamUser.GetSteamID().m_SteamID;
			foreach (ulong id in now)
			{
				if (id != own && !members.Contains(id))
				{
					Log.Info("steam: " + Text.Clip(NameOf(id), 32) + " (" + id + ") came into the shop's Steam lobby");
				}
			}
			foreach (ulong id in members)
			{
				if (!now.Contains(id))
				{
					Log.Info("steam: " + id + " left the shop's Steam lobby");
				}
			}
			members = now;
		}
	}

	private static void OnCreated(LobbyCreated_t r, bool failed)
	{
		creating = false;
		if (failed || r.m_eResult != EResult.k_EResultOK)
		{
			Log.Warn("steam: the shop's Steam lobby could not be made (" + (failed ? "no answer" : r.m_eResult.ToString()) + "); trying again in " + (int)RetrySeconds + " s");
			return;
		}
		hosted = new CSteamID(r.m_ulSteamIDLobby);
		shownJoinable = true;
		nextUpdate = 0f;
		SteamMatchmaking.SetLobbyData(hosted, HostKey, SteamUser.GetSteamID().m_SteamID.ToString(CultureInfo.InvariantCulture));
		SteamMatchmaking.SetLobbyData(hosted, ProtocolKey, Protocol.Version.ToString(CultureInfo.InvariantCulture));
		SteamMatchmaking.SetLobbyData(hosted, ModKey, Mod.Version);
		Log.Info("steam: the shop's Steam lobby is open (" + (shownInviteOnly ? "invite only" : "friends can join") + ")");
	}

	private static void GuestTick()
	{
		if (guest.IsValid() && step != Step.Entering && Net.ClientState == ClientState.Idle)
		{
			SteamMatchmaking.LeaveLobby(guest);
			guest = CSteamID.Nil;
		}
	}

	private static void Want(CSteamID lobby, ulong from)
	{
		if (!lobby.IsValid() || lobby == hosted || (lobby == guest && Net.ClientState != ClientState.Idle))
		{
			return;
		}
		if (step == Step.Entering)
		{
			Log.Info("steam: asked to join a friend's shop while still entering one; ignored");
			return;
		}
		wanted = lobby;
		wantedFrom = from;
		step = Step.None;
		Log.Info("steam: asked to join a friend's shop" + (Busy ? " (busy: asking first)" : ""));
	}

	private static bool Busy => Net.LinkOnline || Net.HostAway || Net.ClientState != ClientState.Idle || Ui.InShop || HostFlow.Active;

	private static void JoinTick()
	{
		if (!wanted.IsValid() || step == Step.Entering)
		{
			return;
		}
		if (step == Step.None)
		{
			if (!Busy)
			{
				step = Step.Agreed;
			}
			else if (Ask())
			{
				step = Step.Asked;
			}
			return;
		}
		if (step == Step.Asked)
		{
			return;
		}
		if (Busy)
		{
			if (step == Step.Agreed)
			{
				step = Step.Leaving;
				leaveAt = Time.realtimeSinceStartup;
				LeaveWhatRuns();
			}
			else if (Time.realtimeSinceStartup - leaveAt > 30f)
			{
				Log.Warn("steam: could not leave the shop to join the other one");
				Forget();
			}
			return;
		}
		if (!Ui.AtMenu || Core.MenuUpFor < 1.5f || (Object)(object)CustomUIManager.Instance == (Object)null)
		{
			return;
		}
		step = Step.Entering;
		JoinMenu.CloseDialog();
		onEntered.Set(SteamMatchmaking.JoinLobby(wanted));
	}

	private static void Forget()
	{
		wanted = CSteamID.Nil;
		wantedFrom = 0uL;
		step = Step.None;
	}

	/// False while there is nowhere to show the question.
	private static bool Ask()
	{
		string who = (wantedFrom != 0L) ? Kit.Name(NameOf(wantedFrom)) : Lang.Tr("your friend");
		CSteamID lobby = wanted;
		Action yes = delegate
		{
			wanted = lobby;
			step = Step.Agreed;
		};
		if (Ui.AtMenu)
		{
			if (!HostPanels.Available)
			{
				return false;
			}
			string text = LobbyNet.Hosting ? Lang.Tr("The shop you are hosting closes, and its players are disconnected.") : Lang.Tr("You leave the screen you are on.");
			HostPanels.OpenMessage(NoticeId, Lang.Trf("Join {0}?", who), new string[1] { text }, 0, new HostPanels.Choice[2]
			{
				new HostPanels.Choice(Lang.Tr("Cancel"), Forget),
				new HostPanels.Choice(Lang.Tr("Join"), yes)
			}, Dismissed);
			return true;
		}
		ConfirmPanelUIManager panel = ((Object)(object)StoreUIManager.Instance != (Object)null) ? StoreUIManager.Instance.confirmPanelUIManager : null;
		if ((Object)(object)panel == (Object)null || !Ui.InShop)
		{
			return false;
		}
		string body = Net.LinkHost ? Lang.Trf("Join {0}? Your shop closes and every player in it is disconnected.", who) : (Net.LinkOnline ? Lang.Trf("Join {0}? You leave this shop.", who) : Lang.Trf("Join {0}? You leave this shop, and what you did since its last save is lost.", who));
		panel.OpenPanel(body, yes, Forget, false);
		return true;
	}

	/// The question was closed without an answer.
	private static void Dismissed()
	{
		if (step == Step.Asked)
		{
			Forget();
		}
	}

	private static void LeaveWhatRuns()
	{
		Log.Info("steam: leaving to join a friend's shop");
		if (HostFlow.Active)
		{
			HostFlow.Quit("joining a friend's shop");
		}
		else if (Net.HostAway)
		{
			ServerMode.HostLeave();
		}
		else if (Net.LinkOnline || Net.ClientState != ClientState.Idle)
		{
			Net.Disconnect();
		}
		else
		{
			Game.ToMainMenu("joining a friend's shop");
		}
	}

	private static void OnEntered(LobbyEnter_t r, bool failed)
	{
		CSteamID lobby = new CSteamID(r.m_ulSteamIDLobby);
		Forget();
		EChatRoomEnterResponse answer = (EChatRoomEnterResponse)r.m_EChatRoomEnterResponse;
		if (failed || answer != EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
		{
			Log.Info("steam: the friend's lobby was not entered (" + (failed ? "no answer" : answer.ToString()) + ")");
			Problem((!failed && answer == EChatRoomEnterResponse.k_EChatRoomEnterResponseFull) ? Lang.Tr("That shop is full.") : ((!failed && answer == EChatRoomEnterResponse.k_EChatRoomEnterResponseDoesntExist) ? Lang.Tr("That shop is no longer open.") : Lang.Tr("Steam could not get you into that shop. It may be full, closed or invite only.")));
			return;
		}
		string protocol = SteamMatchmaking.GetLobbyData(lobby, ProtocolKey);
		string mod = SteamMatchmaking.GetLobbyData(lobby, ModKey);
		if (!ulong.TryParse(SteamMatchmaking.GetLobbyData(lobby, HostKey), NumberStyles.None, CultureInfo.InvariantCulture, out var host) || SteamMatchmaking.GetLobbyOwner(lobby).m_SteamID != host)
		{
			SteamMatchmaking.LeaveLobby(lobby);
			Problem(Lang.Tr("That shop is no longer open."));
			return;
		}
		if (protocol != Protocol.Version.ToString(CultureInfo.InvariantCulture))
		{
			SteamMatchmaking.LeaveLobby(lobby);
			Log.Info("steam: the friend's shop runs protocol " + Text.Clip(protocol, 12) + " (mod " + Text.Clip(mod, 24) + "), this copy " + Protocol.Version);
			Problem(Lang.Trf("That shop runs Probably Together {0} and you have {1}. Every player needs the same version.", Kit.Name(Text.Clip(mod, 24)), Mod.Version));
			return;
		}
		if (guest.IsValid() && guest != lobby)
		{
			SteamMatchmaking.LeaveLobby(guest);
		}
		guest = lobby;
		Log.Info("steam: in the friend's Steam lobby; connecting");
		Net.Connect(Client.SteamPrefix + host.ToString(CultureInfo.InvariantCulture));
	}

	private static void Problem(string text)
	{
		if (HostPanels.Available)
		{
			HostPanels.OpenMessage(NoticeId, Lang.Tr("Join a shop"), new string[1] { text }, 0, new HostPanels.Choice[1]
			{
				new HostPanels.Choice(Lang.Tr("OK"))
			});
		}
	}

	/// Opens Steam's friends list, where the player invites from.
	internal static void Invite()
	{
		if (!Available || !CanInvite)
		{
			return;
		}
		if (SteamUtils.IsOverlayEnabled())
		{
			SteamFriends.ActivateGameOverlay("friends");
			return;
		}
		string text = Lang.Tr("The Steam overlay is off. Invite your friend from the friends list in Steam itself.");
		if (Ui.AtMenu)
		{
			HostPanels.OpenMessage(NoticeId, Lang.Tr("Invite friends"), new string[1] { text }, -1, new HostPanels.Choice[1]
			{
				new HostPanels.Choice(Lang.Tr("OK"))
			});
		}
		else
		{
			Chat.Local(text);
		}
	}
}
