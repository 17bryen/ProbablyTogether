using System;
using System.Collections.Generic;

namespace ProbablyTogether.Systems;

/// Versus: what customers and visitors say, one sentence a bubble. A line of several bubbles is kept as one string with
/// a break between bubbles, so it can go over the wire or into a save as it is.
internal static class VersusTalk
{
	internal const char Break = '\n';

	internal static string Join(params string[] bubbles)
	{
		return string.Join(Break.ToString(), bubbles);
	}

	/// The line as one text, for logs, slips and bots.
	internal static string Flat(string text)
	{
		return (text ?? "").Replace(Break, ' ');
	}

	internal static List<string> Bubbles(string text)
	{
		List<string> list = new List<string>();
		foreach (string text2 in (text ?? "").Split(Break))
		{
			string text3 = text2.Trim();
			if (text3.Length > 0)
			{
				list.Add(text3);
			}
		}
		if (list.Count == 0)
		{
			list.Add("");
		}
		return list;
	}

	/// The first bubble goes on this line, the others on new lines put right after it (before its next line). The end
	/// action and the choices move to the last bubble. Returns the last bubble's line.
	internal static Dialogue Say(Dialogue first, string title, string text)
	{
		List<string> list = Bubbles(text);
		first.SetText(title, list[0]);
		Dialogue dialogue = first;
		for (int i = 1; i < list.Count; i++)
		{
			Dialogue next = new Dialogue();
			next.SetText(title, list[i]);
			next.portrait = first.portrait;
			next.priority = first.priority;
			next.isMainDialog = first.isMainDialog;
			next.nextDialogue = dialogue.nextDialogue;
			dialogue.nextDialogue = next;
			dialogue = next;
		}
		if (dialogue != first)
		{
			dialogue.endAction = first.endAction;
			dialogue.endActionDelay = first.endActionDelay;
			first.endAction = null;
			dialogue.choices = first.choices;
			first.choices = new List<(GameItem, Dialogue, Action)>();
		}
		return dialogue;
	}
}
