using System;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProbablyTogether.Systems;

/// Sound cues for the Rival Shops bedtime timer, read from the seconds left this copy shows: a soft chime when it
/// starts, a lower one at one minute, a short one each second from 5 to 1 and a high one when the night starts.
public static class BedtimeCues
{
	private const float StartGap = 5f;

	private const float NightGrace = 2f;

	public static int Started;

	public static int OneMinute;

	public static int Ticks;

	public static int Zero;

	private static bool active;

	private static float lastStartAt = -100f;

	private static float endedAt = -100f;

	private static int lastTick;

	private static int mostSeen;

	private static bool minuteDone;

	private static bool zeroDone;

	[SystemTick]
	private static void Tick()
	{
		if (!Net.Versus)
		{
			active = false;
			return;
		}
		int left = Versus.SecondsLeft;
		float now = Time.realtimeSinceStartup;
		if (left < 0)
		{
			if (active)
			{
				active = false;
				endedAt = now;
			}
			return;
		}
		if (!active)
		{
			active = true;
			lastTick = int.MaxValue;
			mostSeen = left;
			minuteDone = false;
			zeroDone = false;
			if (now - lastStartAt >= StartGap)
			{
				lastStartAt = now;
				Started++;
				Play(ref startClip, 659.25f, 1.6f, 0.22f);
			}
		}
		mostSeen = Math.Max(mostSeen, left);
		if (!minuteDone && mostSeen > 60 && left <= 60)
		{
			minuteDone = true;
			if (left > 5)
			{
				OneMinute++;
				Play(ref minuteClip, 523.25f, 1.8f, 0.22f);
			}
		}
		// One click per whole second, at most once each: a later board that adds time back plays nothing again.
		if (left >= 1 && left <= 5 && left < lastTick)
		{
			lastTick = left;
			Ticks++;
			Play(ref tickClip, 783.99f, 0.5f, 0.16f);
		}
	}

	/// The host called the night (or the run's end); a timer that ran out on a shown countdown gets the last cue.
	internal static void NightCalled(bool timedOut)
	{
		if (!timedOut || zeroDone || !Net.Versus)
		{
			return;
		}
		if (!active && Time.realtimeSinceStartup - endedAt > NightGrace)
		{
			return;
		}
		zeroDone = true;
		lastTick = 0;
		Zero++;
		Play(ref zeroClip, 1046.5f, 2f, 0.22f);
	}

	private static AudioClip startClip;

	private static AudioClip minuteClip;

	private static AudioClip tickClip;

	private static AudioClip zeroClip;

	/// One soft struck note: a near-pure tone with two faint overtones, a gentle attack and a long fade.
	private static AudioClip Chime(float hz, float seconds, float amp)
	{
		int rate = 44100;
		int n = (int)(rate * seconds);
		float[] data = new float[n];
		for (int i = 0; i < n; i++)
		{
			float t = (float)i / (float)rate;
			float attack = Mathf.Min(1f, t / 0.012f);
			float v = Mathf.Exp(-4f * t / seconds) * Mathf.Sin(2f * Mathf.PI * hz * t) + 0.18f * Mathf.Exp(-8.8f * t / seconds) * Mathf.Sin(4f * Mathf.PI * hz * t) + 0.05f * Mathf.Exp(-14f * t / seconds) * Mathf.Sin(6f * Mathf.PI * hz * t);
			data[i] = amp * attack * v / 1.23f;
		}
		AudioClip clip = AudioClip.Create("pt_bedtime_" + Mathf.RoundToInt(hz), n, 1, rate, false);
		clip.SetData(data, 0);
		return clip;
	}

	/// PlayOneShot of the chime on the game's own UI source, under the game's volume; made once, then kept.
	private static void Play(ref AudioClip clip, float hz, float seconds, float amp)
	{
		if (DayLog.Replaying || !Game.ShopLoaded)
		{
			return;
		}
		try
		{
			EmporiumAudioPlayer player = EmporiumAudioPlayer.Instance;
			AudioSource source = ((Object)(object)player == (Object)null) ? null : player.audioButton2;
			if ((Object)(object)source == (Object)null)
			{
				return;
			}
			if ((Object)(object)clip == (Object)null)
			{
				clip = Chime(hz, seconds, amp);
			}
			source.PlayOneShot(clip);
		}
		catch (Exception ex)
		{
			if (Log.Allow("bedtime|cue", 60000L, out var skipped))
			{
				Log.Warn("bedtime: a timer cue threw" + Log.More(skipped) + ": " + ex.Message);
			}
		}
	}
}
