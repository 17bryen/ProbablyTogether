using System;
using System.Collections.Generic;
using System.Threading;
using Steamworks;

namespace ProbablyTogether;

/// Reliable, ordered packets between Steam accounts.
internal interface IPackets
{
	bool Send(ulong to, byte[] data);

	/// Null when nothing waits.
	byte[] Read(out ulong from);

	/// Bytes still queued for that account.
	int Queued(ulong to);

	void Accept(ulong from);

	void Forget(ulong peer);
}

internal sealed class SteamPackets : IPackets
{
	private const int Channel = 27;

	public bool Send(ulong to, byte[] data)
	{
		return SteamNetworking.SendP2PPacket(new CSteamID(to), data, (uint)data.Length, EP2PSend.k_EP2PSendReliable, Channel);
	}

	public byte[] Read(out ulong from)
	{
		from = 0uL;
		if (!SteamNetworking.IsP2PPacketAvailable(out var size, Channel))
		{
			return null;
		}
		byte[] array = new byte[size];
		if (!SteamNetworking.ReadP2PPacket(array, size, out var read, out var id, Channel))
		{
			return null;
		}
		from = id.m_SteamID;
		if (read != size)
		{
			Array.Resize(ref array, (int)read);
		}
		return array;
	}

	public int Queued(ulong to)
	{
		return SteamNetworking.GetP2PSessionState(new CSteamID(to), out var state) ? state.m_nBytesQueuedForSend : 0;
	}

	public void Accept(ulong from)
	{
		SteamNetworking.AcceptP2PSessionWithUser(new CSteamID(from));
	}

	public void Forget(ulong peer)
	{
		SteamNetworking.CloseP2PSessionWithUser(new CSteamID(peer));
	}
}

/// Runs every Steam link: one background loop sends and reads their packets.
/// A packet is its type, the link's token and the data.
internal static class SteamHub
{
	internal const int Header = 5;

	internal const byte Hello = 1;

	internal const byte Accept = 2;

	internal const byte Data = 3;

	internal const byte Fin = 4;

	internal const byte Reset = 5;

	private const int MaxInFlight = 524288;

	private const int StuckMs = 30000;

	private const int ForgetMs = 10000;

	private const int KnockMs = 10000;

	internal static IPackets Packets = new SteamPackets();

	/// Who may connect while the server listens.
	internal static Func<ulong, bool> MayJoin = (ulong id) => false;

	private static volatile bool listening;

	private static readonly object gate = new object();

	private static readonly List<SteamLink> links = new List<SteamLink>();

	/// Accounts Steam asked about that may not join yet, and until when they are asked about again.
	private static readonly Dictionary<ulong, long> knocking = new Dictionary<ulong, long>();

	/// First packets of accounts that may not join yet: Steam's lobby can report a member a little late.
	private static readonly Dictionary<ulong, KeyValuePair<uint, long>> early = new Dictionary<ulong, KeyValuePair<uint, long>>();

	/// Accounts whose last link is gone, and when their Steam session is dropped.
	private static readonly Dictionary<ulong, long> leaving = new Dictionary<ulong, long>();

	private static Callback<P2PSessionRequest_t> onRequest;

	private static Callback<P2PSessionConnectFail_t> onFail;

	private static bool running;

	internal static bool Listening
	{
		get
		{
			return listening;
		}
		set
		{
			listening = value;
			if (value)
			{
				Run();
			}
		}
	}

	internal static int LinkCount
	{
		get
		{
			lock (gate)
			{
				return links.Count;
			}
		}
	}

	/// Main thread, once Steam is up.
	internal static void Hook()
	{
		if (onRequest == null)
		{
			onRequest = Callback<P2PSessionRequest_t>.Create(delegate(P2PSessionRequest_t r)
			{
				Knock(r.m_steamIDRemote.m_SteamID);
			});
			onFail = Callback<P2PSessionConnectFail_t>.Create(delegate(P2PSessionConnectFail_t r)
			{
				Failed(r.m_steamIDRemote.m_SteamID, r.m_eP2PSessionError);
			});
		}
	}

	internal static byte[] Packet(byte type, uint token, byte[] data, int offset, int count)
	{
		byte[] array = new byte[Header + count];
		array[0] = type;
		array[1] = (byte)token;
		array[2] = (byte)(token >> 8);
		array[3] = (byte)(token >> 16);
		array[4] = (byte)(token >> 24);
		if (count > 0)
		{
			Buffer.BlockCopy(data, offset, array, Header, count);
		}
		return array;
	}

	/// Off the main thread: opens a link to a host, or throws.
	internal static SteamLink Connect(ulong host, int timeoutMs)
	{
		uint token = BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0);
		SteamLink link = new SteamLink(host, token, serverSide: false);
		lock (gate)
		{
			links.Add(link);
			leaving.Remove(host);
		}
		Run();
		Transmit(host, Packet(Hello, token, null, 0, 0));
		try
		{
			link.WaitAccepted(timeoutMs);
			return link;
		}
		catch
		{
			link.Close();
			throw;
		}
	}

	/// The game is closing: gives the last packets a moment to reach Steam, then stops before Steam does.
	internal static void LetGo(int ms)
	{
		long until = Clock.Ms + ms;
		while (LinkCount > 0 && Clock.Ms < until)
		{
			Thread.Sleep(10);
		}
		lock (gate)
		{
			running = false;
		}
	}

	private static void Knock(ulong from)
	{
		lock (gate)
		{
			knocking[from] = Clock.Ms + KnockMs;
		}
	}

	private static void Failed(ulong peer, byte error)
	{
		string why = error switch
		{
			1 => "the other player is not running the game",
			2 => "Steam says this account does not own the game",
			3 => "the other player is not signed in to Steam",
			4 => "Steam got no answer from the other player",
			_ => "Steam could not connect to the other player (" + error + ")",
		};
		foreach (SteamLink item in Of(peer))
		{
			item.Fail(why);
		}
	}

	private static List<SteamLink> Of(ulong peer)
	{
		lock (gate)
		{
			return links.FindAll((SteamLink l) => l.SteamId == peer);
		}
	}

	private static void Run()
	{
		lock (gate)
		{
			if (running)
			{
				return;
			}
			running = true;
		}
		Background.Run("steam", Loop, delegate
		{
			lock (gate)
			{
				running = false;
			}
		});
	}

	private static void Loop()
	{
		while (true)
		{
			lock (gate)
			{
				if (!running || (!listening && links.Count == 0 && leaving.Count == 0))
				{
					running = false;
					return;
				}
			}
			bool busy = false;
			try
			{
				busy = Pump();
			}
			catch (Exception e)
			{
				if (Log.Allow("steam|pump", 10000L, out var skipped))
				{
					Log.Warn("steam: moving packets failed: " + Conn.Short(e) + Log.More(skipped));
				}
				Thread.Sleep(200);
			}
			if (!busy)
			{
				Thread.Sleep(5);
			}
		}
	}

	private static bool Pump()
	{
		long now = Clock.Ms;
		AnswerKnocks(now);
		AnswerEarly(now);
		bool busy = false;
		for (int i = 0; i < 256; i++)
		{
			byte[] packet = Packets.Read(out var from);
			if (packet == null)
			{
				break;
			}
			busy = true;
			Take(from, packet);
		}
		List<SteamLink> list;
		lock (gate)
		{
			list = new List<SteamLink>(links);
		}
		foreach (SteamLink item in list)
		{
			busy |= SendWaiting(item, now);
			if (item.Done)
			{
				Remove(item, now);
			}
		}
		ForgetGone(now);
		return busy;
	}

	private static void AnswerKnocks(long now)
	{
		List<ulong> accept = new List<ulong>();
		lock (gate)
		{
			if (knocking.Count == 0)
			{
				return;
			}
			foreach (KeyValuePair<ulong, long> item in new Dictionary<ulong, long>(knocking))
			{
				ulong id = item.Key;
				if (links.Exists((SteamLink l) => l.SteamId == id) || (listening && MayJoin(id)))
				{
					accept.Add(id);
					knocking.Remove(id);
				}
				else if (now > item.Value)
				{
					knocking.Remove(id);
					Log.Info("steam: a connection from " + id + " was not taken: not in this shop's Steam lobby");
				}
			}
		}
		foreach (ulong item2 in accept)
		{
			Packets.Accept(item2);
		}
	}

	private static void AnswerEarly(long now)
	{
		List<KeyValuePair<ulong, uint>> ready = null;
		lock (gate)
		{
			if (early.Count == 0)
			{
				return;
			}
			foreach (KeyValuePair<ulong, KeyValuePair<uint, long>> item in new Dictionary<ulong, KeyValuePair<uint, long>>(early))
			{
				if (!listening || now > item.Value.Value)
				{
					early.Remove(item.Key);
				}
				else if (MayJoin(item.Key))
				{
					early.Remove(item.Key);
					(ready ?? (ready = new List<KeyValuePair<ulong, uint>>())).Add(new KeyValuePair<ulong, uint>(item.Key, item.Value.Key));
				}
			}
		}
		ready?.ForEach(delegate(KeyValuePair<ulong, uint> r)
		{
			Greet(r.Key, r.Value);
		});
	}

	private static bool SendWaiting(SteamLink link, long now)
	{
		bool sent = false;
		byte[] packet;
		while ((packet = link.Next()) != null)
		{
			if (Packets.Queued(link.SteamId) > MaxInFlight || !Transmit(link.SteamId, packet))
			{
				if (link.StuckSinceMs == 0L)
				{
					link.StuckSinceMs = now;
				}
				else if (now - link.StuckSinceMs > StuckMs)
				{
					link.Fail("Steam stopped sending to the other player");
				}
				break;
			}
			link.Sent();
			sent = true;
		}
		return sent;
	}

	private static bool Transmit(ulong to, byte[] packet)
	{
		return Packets.Send(to, packet);
	}

	private static void Take(ulong from, byte[] packet)
	{
		if (packet.Length < Header)
		{
			return;
		}
		uint token = (uint)(packet[1] | (packet[2] << 8) | (packet[3] << 16) | (packet[4] << 24));
		SteamLink link = Of(from).Find((SteamLink l) => l.Token == token);
		if (packet[0] == Hello)
		{
			if (link == null)
			{
				Greet(from, token);
			}
			return;
		}
		if (link == null)
		{
			if (packet[0] != Reset)
			{
				Transmit(from, Packet(Reset, token, null, 0, 0));
			}
			return;
		}
		switch (packet[0])
		{
		case Accept:
			link.Accepted();
			break;
		case Data:
			link.Receive(packet, packet.Length);
			break;
		case Fin:
		case Reset:
			link.Ended();
			break;
		}
	}

	/// A player's new connection. One account has one: an older one is closed.
	private static void Greet(ulong from, uint token)
	{
		if (listening && !MayJoin(from))
		{
			lock (gate)
			{
				if (!early.ContainsKey(from) || early[from].Key != token)
				{
					early[from] = new KeyValuePair<uint, long>(token, Clock.Ms + KnockMs);
				}
			}
			return;
		}
		if (!listening)
		{
			Transmit(from, Packet(Reset, token, null, 0, 0));
			return;
		}
		foreach (SteamLink item in Of(from))
		{
			if (item.ServerSide)
			{
				item.Fail("connected again");
			}
		}
		SteamLink link = new SteamLink(from, token, serverSide: true);
		lock (gate)
		{
			links.Add(link);
			leaving.Remove(from);
		}
		Transmit(from, Packet(Accept, token, null, 0, 0));
		new Conn(link, serverSide: true).Start();
	}

	private static void Remove(SteamLink link, long now)
	{
		lock (gate)
		{
			links.Remove(link);
			if (!links.Exists((SteamLink l) => l.SteamId == link.SteamId))
			{
				leaving[link.SteamId] = now + ForgetMs;
			}
		}
	}

	private static void ForgetGone(long now)
	{
		List<ulong> list = null;
		lock (gate)
		{
			foreach (KeyValuePair<ulong, long> item in leaving)
			{
				if (now > item.Value)
				{
					(list ?? (list = new List<ulong>())).Add(item.Key);
				}
			}
			list?.ForEach(delegate(ulong id)
			{
				leaving.Remove(id);
			});
		}
		list?.ForEach(Packets.Forget);
	}
}
