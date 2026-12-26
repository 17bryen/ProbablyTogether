using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace ProbablyTogether;

/// A byte stream to one Steam account. SteamHub moves its packets.
internal sealed class SteamLink : Link
{
	private sealed class LinkStream : Stream
	{
		private readonly SteamLink link;

		public override bool CanRead => true;

		public override bool CanWrite => true;

		public override bool CanSeek => false;

		public override bool CanTimeout => true;

		public override int ReadTimeout { get; set; } = -1;

		public override long Length => throw new NotSupportedException();

		public override long Position
		{
			get => throw new NotSupportedException();
			set => throw new NotSupportedException();
		}

		internal LinkStream(SteamLink link)
		{
			this.link = link;
		}

		public override int Read(byte[] buffer, int offset, int count)
		{
			return link.Read(buffer, offset, count, ReadTimeout);
		}

		public override void Write(byte[] buffer, int offset, int count)
		{
			link.Write(buffer, offset, count);
		}

		public override void Flush()
		{
		}

		public override long Seek(long offset, SeekOrigin origin)
		{
			throw new NotSupportedException();
		}

		public override void SetLength(long value)
		{
			throw new NotSupportedException();
		}
	}

	internal const int MaxChunk = 32768;

	private const int MaxOut = 1048576;

	private const int MaxInServer = 8388608;

	internal readonly uint Token;

	internal readonly bool ServerSide;

	private readonly object gate = new object();

	private readonly Queue<byte[]> received = new Queue<byte[]>();

	private int receivedAt;

	private long receivedBytes;

	private readonly Queue<byte[]> toSend = new Queue<byte[]>();

	private long toSendBytes;

	private bool accepted;

	private bool ended;

	private bool finished;

	private bool closed;

	private string failure;

	/// When the packets waiting to go out stopped moving.
	internal long StuckSinceMs;

	internal SteamLink(ulong peer, uint token, bool serverSide)
	{
		SteamId = peer;
		Token = token;
		ServerSide = serverSide;
		accepted = serverSide;
		Remote = Key = "steam:" + peer;
	}

	/// Closed here, with nothing left to send.
	internal bool Done
	{
		get
		{
			lock (gate)
			{
				return closed && toSend.Count == 0;
			}
		}
	}

	internal override Stream Open()
	{
		return new LinkStream(this);
	}

	/// Waits for the host to take the session.
	internal void WaitAccepted(int ms)
	{
		long until = Clock.Ms + ms;
		lock (gate)
		{
			while (!accepted)
			{
				if (failure != null || closed || ended)
				{
					throw new IOException(failure ?? "the host closed the connection");
				}
				long left = until - Clock.Ms;
				if (left <= 0)
				{
					throw new TimeoutException("no answer in " + ms / 1000 + " s");
				}
				Monitor.Wait(gate, (int)left);
			}
		}
	}

	internal void Accepted()
	{
		lock (gate)
		{
			accepted = true;
			Monitor.PulseAll(gate);
		}
	}

	private int Read(byte[] buffer, int offset, int count, int timeout)
	{
		long until = (timeout > 0) ? (Clock.Ms + timeout) : long.MaxValue;
		lock (gate)
		{
			while (received.Count == 0)
			{
				if (failure != null)
				{
					throw new IOException(failure);
				}
				if (ended || closed)
				{
					return 0;
				}
				long left = until - Clock.Ms;
				if (left <= 0)
				{
					throw new IOException("nothing arrived in time");
				}
				Monitor.Wait(gate, (int)Math.Min(left, 1000L));
			}
			byte[] first = received.Peek();
			int n = Math.Min(count, first.Length - receivedAt);
			Buffer.BlockCopy(first, receivedAt, buffer, offset, n);
			receivedAt += n;
			receivedBytes -= n;
			if (receivedAt >= first.Length)
			{
				received.Dequeue();
				receivedAt = 0;
			}
			return n;
		}
	}

	private void Write(byte[] buffer, int offset, int count)
	{
		while (count > 0)
		{
			int n = Math.Min(count, MaxChunk);
			lock (gate)
			{
				while (toSendBytes >= MaxOut && Writable)
				{
					Monitor.Wait(gate, 1000);
				}
				if (!Writable)
				{
					throw new IOException(failure ?? "the connection is closed");
				}
				Queue(SteamHub.Data, buffer, offset, n);
			}
			offset += n;
			count -= n;
		}
	}

	private bool Writable => failure == null && !closed && !finished;

	private void Queue(byte type, byte[] data, int offset, int count)
	{
		toSend.Enqueue(SteamHub.Packet(type, Token, data, offset, count));
		toSendBytes += count;
	}

	/// The next packet to send, left in the queue until Sent.
	internal byte[] Next()
	{
		lock (gate)
		{
			return (toSend.Count > 0) ? toSend.Peek() : null;
		}
	}

	internal void Sent()
	{
		lock (gate)
		{
			toSendBytes -= toSend.Dequeue().Length - SteamHub.Header;
			StuckSinceMs = 0L;
			Monitor.PulseAll(gate);
		}
	}

	internal void Receive(byte[] packet, int length)
	{
		int n = length - SteamHub.Header;
		if (n <= 0)
		{
			return;
		}
		lock (gate)
		{
			if (closed || ended || failure != null)
			{
				return;
			}
			if (ServerSide && receivedBytes + n > MaxInServer)
			{
				failure = "sent faster than the server reads";
				received.Clear();
				receivedBytes = 0L;
				receivedAt = 0;
			}
			else
			{
				byte[] data = new byte[n];
				Buffer.BlockCopy(packet, SteamHub.Header, data, 0, n);
				received.Enqueue(data);
				receivedBytes += n;
			}
			Monitor.PulseAll(gate);
		}
	}

	/// The other end sends no more.
	internal void Ended()
	{
		lock (gate)
		{
			ended = true;
			Monitor.PulseAll(gate);
		}
	}

	internal void Fail(string why)
	{
		lock (gate)
		{
			if (failure == null)
			{
				failure = why;
			}
			toSend.Clear();
			toSendBytes = 0L;
			Monitor.PulseAll(gate);
		}
	}

	internal override void EndSend()
	{
		lock (gate)
		{
			if (Writable)
			{
				finished = true;
				Queue(SteamHub.Fin, null, 0, 0);
			}
		}
	}

	internal override void Shutdown()
	{
		Close();
	}

	internal override void Abort()
	{
		Close();
	}

	internal override void Close()
	{
		lock (gate)
		{
			if (closed)
			{
				return;
			}
			closed = true;
			if (failure == null)
			{
				Queue(SteamHub.Reset, null, 0, 0);
			}
			Monitor.PulseAll(gate);
		}
	}
}
