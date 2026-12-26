using System.IO;
using System.Net;
using System.Net.Sockets;

namespace ProbablyTogether;

/// The byte stream under a Conn: a TCP socket or a Steam session.
internal abstract class Link
{
	/// Shown in the log.
	internal string Remote = "?";

	/// Who the server's connection limits count it for: an IP address or a Steam account.
	internal string Key = "?";

	/// The other end's account as Steam vouches for it; 0 over TCP.
	internal ulong SteamId;

	internal abstract Stream Open();

	/// Drops the link without a goodbye.
	internal abstract void Abort();

	/// Ends both directions; a blocked read or write returns.
	internal abstract void Shutdown();

	/// Nothing more is sent; what the other end sends still arrives.
	internal abstract void EndSend();

	internal abstract void Close();
}

internal sealed class TcpLink : Link
{
	private readonly TcpClient tcp;

	internal TcpLink(TcpClient tcp, bool serverSide)
	{
		this.tcp = tcp;
		try
		{
			Remote = tcp.Client.RemoteEndPoint?.ToString() ?? "?";
		}
		catch
		{
		}
		Key = serverSide ? IpKey(tcp) : "";
	}

	internal override Stream Open()
	{
		tcp.NoDelay = true;
		tcp.SendTimeout = 30000;
		return tcp.GetStream();
	}

	internal override void Abort()
	{
		try
		{
			tcp.Client?.Close(0);
		}
		catch
		{
		}
		Close();
	}

	internal override void Shutdown()
	{
		try
		{
			tcp.Client?.Shutdown(SocketShutdown.Both);
		}
		catch
		{
		}
	}

	internal override void EndSend()
	{
		tcp.Client.Shutdown(SocketShutdown.Send);
	}

	internal override void Close()
	{
		try
		{
			tcp.Close();
		}
		catch
		{
		}
	}

	private static string IpKey(TcpClient t)
	{
		try
		{
			if (!(t.Client.RemoteEndPoint is IPEndPoint iPEndPoint))
			{
				return "?";
			}
			IPAddress iPAddress = iPEndPoint.Address;
			if (iPAddress.IsIPv4MappedToIPv6)
			{
				iPAddress = iPAddress.MapToIPv4();
			}
			if (iPAddress.AddressFamily == AddressFamily.InterNetworkV6)
			{
				return System.BitConverter.ToString(iPAddress.GetAddressBytes(), 0, 8) + "::/64";
			}
			return iPAddress.ToString();
		}
		catch
		{
			return "?";
		}
	}
}
