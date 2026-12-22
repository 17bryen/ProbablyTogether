using System;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProbablyTogether.Systems;

/// Sound cues for the Rival Shops bedtime timer, read from the seconds left this copy shows: a chime when it starts,
/// another at one minute, a click at 5 to 1 and the bedroll when the timer runs out and the night starts.
public static class BedtimeCues
{
	private const float StartGap = 5f;

	private const float NightGrace = 2f;

	private const string TickClip = "click_vintage";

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
				Play(Source((EmporiumAudioPlayer p) => p.audioButton2), null);
			}
		}
		// A shop holding the day pauses the timer on the host: no cues until it runs again.
		if (Versus.Board.Any((VsRow r) => r.held))
		{
			return;
		}
		mostSeen = Math.Max(mostSeen, left);
		if (!minuteDone && mostSeen > 60 && left <= 60)
		{
			minuteDone = true;
			if (left > 5)
			{
				OneMinute++;
				Play(Source((EmporiumAudioPlayer p) => p.audioButton3), null);
			}
		}
		// One click per whole second, at most once each: a later board that adds time back plays nothing again.
		if (left >= 1 && left <= 5 && left < lastTick)
		{
			lastTick = left;
			Ticks++;
			PlayTick();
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
		Play(Source((EmporiumAudioPlayer p) => p.audioBedroll), null);
	}

	private static AudioSource Source(Func<EmporiumAudioPlayer, AudioSource> pick)
	{
		EmporiumAudioPlayer player = EmporiumAudioPlayer.Instance;
		return ((Object)(object)player == (Object)null) ? null : pick(player);
	}

	private static void PlayTick()
	{
		AudioClip clip = null;
		AudioSource source = null;
		try
		{
			if (AudioManager.Exists && (Object)(object)AudioManager.Instance.audioDirectory != (Object)null && AudioManager.Instance.audioDirectory.HasAudioClip(TickClip))
			{
				source = AudioManager.Instance.audioSource3;
				clip = AudioManager.Instance.audioDirectory.GetAudioClip(TickClip);
			}
		}
		catch
		{
		}
		if ((Object)(object)source == (Object)null || (Object)(object)clip == (Object)null)
		{
			source = Source((EmporiumAudioPlayer p) => p.audioButton1);
			clip = null;
		}
		Play(source, clip);
	}

	/// PlayOneShot on the game's own source (its clip when none is given), under the game's volume.
	private static void Play(AudioSource source, AudioClip clip)
	{
		if (DayLog.Replaying || !Game.ShopLoaded || (Object)(object)source == (Object)null)
		{
			return;
		}
		try
		{
			AudioClip use = ((Object)(object)clip != (Object)null) ? clip : source.clip;
			if ((Object)(object)use != (Object)null)
			{
				source.PlayOneShot(use);
			}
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
