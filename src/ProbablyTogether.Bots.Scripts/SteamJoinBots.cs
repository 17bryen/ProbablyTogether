using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using ProbablyTogether.Systems;
using ProbablyTogether.UI;

namespace ProbablyTogether.Bots.Scripts;

/// Steam's packets between copies on one PC, over UDP: --br-fakesteam=<own port>;<steam id>=<port>;...
internal sealed class LocalPackets : IPackets
{
	private readonly UdpClient udp;

	private readonly Dictionary<ulong, int> ports = new Dictionary<ulong, int>();

	private readonly Dictionary<int, ulong> ids = new Dictionary<int, ulong>();

	private LocalPackets(string spec)
	{
		string[] array = spec.Split(';');
		udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, int.Parse(array[0])));
		udp.Client.ReceiveBufferSize = 16777216;
		for (int i = 1; i < array.Length; i++)
		{
			string[] pair = array[i].Split('=');
			ports[ulong.Parse(pair[0])] = int.Parse(pair[1]);
			ids[int.Parse(pair[1])] = ulong.Parse(pair[0]);
		}
	}

	[SystemInit]
	private static void Init()
	{
		string spec = Args.Get("--br-fakesteam");
		if (!string.IsNullOrEmpty(spec) && !string.IsNullOrEmpty(Args.Data))
		{
			LocalPackets local = new LocalPackets(spec);
			SteamHub.Packets = local;
			SteamHub.MayJoin = local.ports.ContainsKey;
			Log.Info("steam: local packets on UDP " + spec.Split(';')[0]);
		}
	}

	public bool Send(ulong to, byte[] data)
	{
		return ports.TryGetValue(to, out var port) && udp.Send(data, data.Length, new IPEndPoint(IPAddress.Loopback, port)) == data.Length;
	}

	public byte[] Read(out ulong from)
	{
		from = 0uL;
		try
		{
			while (udp.Available > 0)
			{
				IPEndPoint remote = null;
				byte[] data = udp.Receive(ref remote);
				if (ids.TryGetValue(remote.Port, out from))
				{
					return data;
				}
			}
		}
		catch (SocketException)
		{
			// Windows reports a send to a copy that is gone on the next receive.
		}
		return null;
	}

	public int Queued(ulong to)
	{
		return 0;
	}

	public void Accept(ulong from)
	{
	}

	public void Forget(ulong peer)
	{
	}
}

/// A shop joined through Steam only: no TCP port, no password asked, the seat goes by the account of the connection.
public sealed class SteamJoinH : PerkSuiteBase
{
	private const ulong BSteam = 76561190000007002uL;

	public override string Name => "sj-h";

	public override BotRole Role => BotRole.Any;

	public override float TimeoutSeconds => 500f;

	private static string Where => ProbablyTogether.Server.PlayerCount + " player(s), " + SteamHub.LinkCount + " link(s); seat 2 online " + Members.Online(2);

	private static bool BIsHere()
	{
		foreach (PlayerInfo value in Net.Players.Values)
		{
			if (value.SteamId == BSteam)
			{
				return Members.Online(2);
			}
		}
		return false;
	}

	protected override void Build()
	{
		WaitFor("hosting", 240f, () => Net.IsHost && Net.IsLive && DayNightBotBase.Live && Me == 1, () => "role " + Net.Role + ", live " + Net.IsLive);
		Check("no-tcp-port", () => HostPanels.PortFree(ProbablyTogether.Server.Config.port), () => "port " + ProbablyTogether.Server.Config.port);
		WaitFor("they-joined-as-the-connection's-account", 240f, BIsHere, () => Where);
		WaitFor("they-left", 120f, () => !Members.Online(2), () => Where);
		WaitFor("they-are-back-in-their-seat", 240f, BIsHere, () => Where);
		Check("one-link", () => SteamHub.LinkCount == 1, () => Where);
		End(20f);
	}
}

public sealed class SteamJoinB : PerkSuiteBase
{
	private string address = "";

	private int seat;

	public override string Name => "sj-b";

	public override BotRole Role => BotRole.Client;

	public override float TimeoutSeconds => 500f;

	private static string Where => "state " + Net.ClientState + ", at menu " + Ui.AtMenu + ", links " + SteamHub.LinkCount + ", refused '" + Net.LastRefuseCode + "', last '" + Net.LastDisconnectReason + "'";

	protected override void Build()
	{
		JoinSteps();
		WaitFor("my-seat", 60f, () => Me > 1 && Client.SteamHost != 0L, () => Where);
		Do("leave-for-the-menu", delegate
		{
			address = Net.ServerAddress;
			seat = Me;
			Net.Disconnect();
			return "left " + address + " (seat " + seat + ")";
		});
		WaitFor("at-the-menu", 90f, () => Net.ClientState == ClientState.Idle && Ui.AtMenu && SteamHub.LinkCount == 0, () => Where);
		Do("join-again", delegate
		{
			Net.Connect(address);
			return Where;
		});
		WaitFor("in-the-shop-in-my-seat", 180f, () => Net.IsLive && Game.ShopLoaded && Items.Ready && Me == seat, () => Where + "; seat " + Me);
		End(20f);
	}
}
