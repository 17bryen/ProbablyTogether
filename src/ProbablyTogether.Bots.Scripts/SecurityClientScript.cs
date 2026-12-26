using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace ProbablyTogether.Bots.Scripts;

public abstract class SecurityClientScript : BotScript
{
	protected static readonly string[] Record = new string[5] { "sec.fp", "sec.part", "cash", "sec.rep", "sec.slips" };

	public override BotRole Role => BotRole.Client;

	public override float TimeoutSeconds => 1300f;

	protected void Joined()
	{
		WaitFor("joined", 180f, () => Net.IsClient && Net.LocalPlayer > 0, () => "player " + Net.LocalPlayer);
		WaitFor("live", 240f, () => Steady(), () => "scene " + BotProbes.Scene + ", state " + Net.ClientState + ", replaying " + DayLog.Replaying);
	}

	/// This copy's shop is up and not reloading or replaying: its probes show the shop, not a load in progress.
	protected static bool Steady()
	{
		return Net.IsLive && BotProbes.InShop && Game.ShopLoaded && !Snapshot.IsLoading && !DayLog.Replaying;
	}

	protected BotStep Cmd(string name, string cmd, string arg = "", int n = 0)
	{
		return Do(name, delegate
		{
			Net.ToServer("bot.sec", new SecBotCmd
			{
				cmd = cmd,
				arg = arg,
				n = n
			});
			return "sent " + cmd + " " + arg + " " + n;
		});
	}

	protected BotStep WaitServer(string name, float timeout, Func<IReadOnlyDictionary<string, string>, bool> check, params string[] show)
	{
		int id = -1;
		float lastAsk = -10f;
		Dictionary<string, string> last = null;
		BotStep botStep = Step(name, timeout, delegate(BotStep st)
		{
			if (id >= 0)
			{
				Dictionary<string, string> dictionary = BotProbes.TakeReply(id);
				if (dictionary != null)
				{
					last = dictionary;
					id = -1;
					if (check(dictionary))
					{
						st.Detail = "server " + BotProbes.Format(dictionary, show) + " after " + st.Elapsed.ToString("F1", CultureInfo.InvariantCulture) + " s";
						return StepStatus.Pass;
					}
				}
			}
			if (id < 0 && Time.realtimeSinceStartup - lastAsk > 1.5f)
			{
				lastAsk = Time.realtimeSinceStartup;
				id = BotProbes.AskServer();
			}
			return StepStatus.Running;
		});
		botStep.TimeoutDetail = () => "server " + ((last == null) ? "never answered" : BotProbes.Format(last, show)) + " after " + timeout.ToString("F0", CultureInfo.InvariantCulture) + " s";
		return botStep;
	}

	protected static string Mine(string key)
	{
		return BotProbes.Read(key);
	}

	protected static int N(string keyOrNumber)
	{
		if (int.TryParse(keyOrNumber, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result))
		{
			return result;
		}
		if (!int.TryParse(Mine(keyOrNumber), NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
		{
			return -9999;
		}
		return result;
	}

	protected BotStep WaitPhase(string name, int n, float timeout)
	{
		string value;
		int result;
		return WaitServer(name, timeout, (IReadOnlyDictionary<string, string> v) => v.TryGetValue("secbot.phase", out value) && int.TryParse(value, out result) && result >= n, "secbot.phase", "sec.lock", "sec.cust");
	}

	/// Resyncs this bot asked for on purpose; any other one means this copy differed from the server.
	protected int AskedByBot;

	private List<string> sampleKeys = new List<string>();

	private Dictionary<string, string> sampleMine;

	private Dictionary<string, string> sampleTheirs;

	/// Samples the server and this copy at one moment of the server's message stream, taken only while this shop is steady.
	/// A reload between the ask and the answer drops that answer and asks again; a real difference fails.
	protected void SameAll(string prefix, params string[] probes)
	{
		List<string> keys = new List<string>(probes) { "story.hash" };
		Dictionary<string, string> mine = new Dictionary<string, string>(StringComparer.Ordinal);
		Dictionary<string, string> theirs = new Dictionary<string, string>(StringComparer.Ordinal);
		sampleKeys = keys;
		sampleMine = mine;
		sampleTheirs = theirs;
		int id = -1;
		int loads = -1;
		int dropped = 0;
		BotStep botStep = Step(prefix + "-ask", 60f, delegate(BotStep st)
		{
			if (!Steady())
			{
				if (id >= 0)
				{
					dropped++;
				}
				id = -1;
				return StepStatus.Running;
			}
			if (id < 0)
			{
				loads = SecurityProbes.Loads;
				id = BotProbes.AskServer();
				return StepStatus.Running;
			}
			Dictionary<string, string> dictionary = BotProbes.TakeReply(id);
			if (dictionary == null)
			{
				return StepStatus.Running;
			}
			id = -1;
			if (SecurityProbes.Loads != loads)
			{
				dropped++;
				return StepStatus.Running;
			}
			mine.Clear();
			theirs.Clear();
			foreach (string key in keys)
			{
				mine[key] = Mine(key);
				theirs[key] = dictionary.TryGetValue(key, out var value) ? value : null;
			}
			st.Detail = "server " + BotProbes.Format(dictionary, "role", "scene", "day", "cash", "players") + " in " + st.Elapsed.ToString("F1", CultureInfo.InvariantCulture) + " s" + ((dropped > 0) ? (", " + dropped + " answer(s) dropped for a reload") : "");
			return StepStatus.Pass;
		});
		botStep.TimeoutDetail = () => "no answer while this shop was steady (state " + Net.ClientState + ", loading " + Snapshot.IsLoading + ", replaying " + DayLog.Replaying + ")";
		foreach (string text in keys)
		{
			Same(prefix + "-" + text.Replace("sec.", "").Replace("story.hash", "story"), text, mine, theirs);
		}
		Check(prefix + "-no-desync", () => Digest.ReloadsAsked == 0 && Snapshot.AskCount == AskedByBot, () => "reloads asked for a digest mismatch " + Digest.ReloadsAsked + ", resyncs asked " + Snapshot.AskCount + " (by this bot " + AskedByBot + ")");
	}

	/// Compares more keys of the sample the SameAll before it took; a difference here does not stop the run.
	protected void SameSoft(string prefix, params string[] probes)
	{
		sampleKeys.AddRange(probes);
		foreach (string text in probes)
		{
			Same(prefix + "-" + text.Replace("sec.", ""), text, sampleMine, sampleTheirs).Soft();
		}
	}

	private BotStep Same(string name, string probe, Dictionary<string, string> mine, Dictionary<string, string> theirs)
	{
		return Step(name, 0f, delegate(BotStep st)
		{
			mine.TryGetValue(probe, out var value);
			theirs.TryGetValue(probe, out var value2);
			if (value2 == null)
			{
				st.Detail = "server sent no '" + probe + "'";
				return StepStatus.Fail;
			}
			st.Detail = probe + " here " + value + ", server " + value2;
			return (value == value2 && !string.IsNullOrEmpty(value)) ? StepStatus.Pass : StepStatus.Fail;
		});
	}

	private static string At(IReadOnlyDictionary<string, string> v, string key)
	{
		if (!v.TryGetValue(key, out var value))
		{
			return null;
		}
		return value;
	}

	/// Idle here and on the server: an officer walks out on each copy's own clock, so one copy can be idle first.
	protected BotStep WaitIdle(string name, float timeout)
	{
		WaitFor(name, timeout, () => Mine("sec.visit") == "" && Mine("sec.officers") == "0" && Mine("sec.arresting") == "0" && Mine("sec.shot") == "0" && Mine("sec.shootout") == "0", () => "cust=" + Mine("sec.cust") + " officers=" + Mine("sec.officers") + " arresting=" + Mine("sec.arresting") + " shot=" + Mine("sec.shot") + " shootout=" + Mine("sec.shootout"));
		return WaitServer(name + "-server", timeout, (IReadOnlyDictionary<string, string> v) => At(v, "sec.visit") == "" && At(v, "sec.officers") == "0" && At(v, "sec.arresting") == "0" && At(v, "sec.shot") == "0" && At(v, "sec.shootout") == "0", "sec.visit", "sec.officers", "sec.arresting", "sec.shot", "sec.shootout");
	}
}
