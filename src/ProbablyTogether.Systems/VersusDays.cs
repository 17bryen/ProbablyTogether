using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace ProbablyTogether.Systems;

/// A Rival Shops run's earlier days, kept by the host: for each lobby day, every shop's copy of that morning and the
/// run's own files, in days/day<N>_<stamp>/ of the run's folder. As many days are kept as the game's own save history.
internal static class VersusDays
{
	internal sealed class Day
	{
		public string Name = "";

		public string Path = "";

		public int LobbyDay;

		public DateTime At;

		public string Host = "";

		public bool Frozen;

		/// Kept by a host who plays a shop of the run: the day needs the host's own copy.
		public bool Hosted;

		public int Cash;

		public readonly List<KeyValuePair<string, string>> Players = new List<KeyValuePair<string, string>>();
	}

	internal const string FilePrefix = "vsday:";

	private const string Record = "day.json";

	private const string CurrentFile = "current.txt";

	internal static int Kept;

	internal static int RolledBack;

	internal static string LastRollback = "";

	private static byte[] pendingHost;

	internal static string DaysFolder(string runFolder)
	{
		return runFolder + "/days";
	}

	/// The host stored a shop's copy (Versus.StoreCopy): it goes into the lobby day's entry too.
	internal static void CopyStored(string runFolder, string dir, byte[] bytes, string record, bool hostsOwn)
	{
		VsRules rules = Versus.Rules;
		if (runFolder == null || rules == null || rules.ended)
		{
			return;
		}
		try
		{
			Day day = Current(runFolder);
			if (day == null || day.LobbyDay != rules.lobbyDay)
			{
				day = Begin(runFolder, rules.lobbyDay);
			}
			string path = day.Path + "/players/" + dir;
			System.IO.Directory.CreateDirectory(path);
			File.WriteAllBytes(path + "/save.es3", bytes);
			File.WriteAllText(path + "/copy.json", record);
			if (hostsOwn)
			{
				day.Host = dir;
			}
			if (!day.Frozen)
			{
				foreach (string file in System.IO.Directory.GetFiles(runFolder, "*.json"))
				{
					File.Copy(file, day.Path + "/" + System.IO.Path.GetFileName(file), overwrite: true);
				}
				// Once every shop playing now has its copy here, the run's files stay as they were that morning.
				day.Frozen = Versus.Rows.Where((VsRow r) => r.state != "offline" && !r.retired).All((VsRow r) => File.Exists(day.Path + "/players/" + Versus.CopyDir(r) + "/save.es3"));
			}
			WriteRecord(day);
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the copy was not kept with lobby day " + rules.lobbyDay + "'s saves: " + ex.Message);
		}
	}

	private static Day Begin(string runFolder, int lobbyDay)
	{
		DateTime now = DateTime.Now;
		string name = "day" + lobbyDay.ToString(CultureInfo.InvariantCulture) + "_" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
		Day day = new Day
		{
			Name = name,
			Path = DaysFolder(runFolder) + "/" + name,
			LobbyDay = lobbyDay,
			At = now,
			Hosted = Net.LinkHost
		};
		System.IO.Directory.CreateDirectory(day.Path);
		WriteRecord(day);
		SetCurrent(runFolder, name);
		Kept++;
		Trim(runFolder, name);
		Log.Info("versus: lobby day " + lobbyDay + "'s saves are kept in days/" + name);
		return day;
	}

	private static void WriteRecord(Day day)
	{
		JObject jObject = new JObject
		{
			["lobbyDay"] = day.LobbyDay,
			["at"] = day.At.ToString("o", CultureInfo.InvariantCulture),
			["host"] = day.Host,
			["hosted"] = day.Hosted,
			["frozen"] = day.Frozen
		};
		File.WriteAllText(day.Path + "/" + Record, jObject.ToString());
	}

	private static void SetCurrent(string runFolder, string name)
	{
		File.WriteAllText(DaysFolder(runFolder) + "/" + CurrentFile, name);
	}

	/// The day the run is on now: the one the last copies went into, or the one rolled back to.
	internal static Day Current(string runFolder)
	{
		try
		{
			string path = DaysFolder(runFolder) + "/" + CurrentFile;
			return File.Exists(path) ? Read(DaysFolder(runFolder) + "/" + File.ReadAllText(path).Trim()) : null;
		}
		catch
		{
			return null;
		}
	}

	private static Day Read(string path)
	{
		try
		{
			if (!File.Exists(path + "/" + Record))
			{
				return null;
			}
			JObject jObject = JObject.Parse(File.ReadAllText(path + "/" + Record));
			Day day = new Day
			{
				Name = System.IO.Path.GetFileName(path),
				Path = path.Replace('\\', '/'),
				LobbyDay = ((int?)jObject["lobbyDay"]) ?? 0,
				Host = ((string)jObject["host"]) ?? "",
				Frozen = ((bool?)jObject["frozen"]) ?? false,
				Hosted = ((bool?)jObject["hosted"]) ?? false
			};
			DateTime.TryParse(((string)jObject["at"]) ?? "", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out day.At);
			if (File.Exists(path + "/run.json"))
			{
				foreach (JToken item in (JObject.Parse(File.ReadAllText(path + "/run.json"))["players"] as JArray) ?? new JArray())
				{
					string steam = ((string)item["steam"]) ?? "";
					day.Players.Add(new KeyValuePair<string, string>(steam, ((string)item["name"]) ?? ""));
					if (((int?)item["player"]) == 0 || (day.Host.Length > 0 && steam == day.Host))
					{
						day.Cash = ((int?)item["cash"]) ?? 0;
					}
				}
			}
			return day;
		}
		catch
		{
			return null;
		}
	}

	/// Every day kept that can be rolled back to, the newest first.
	internal static List<Day> List(string runFolder)
	{
		List<Day> list = new List<Day>();
		try
		{
			DirectoryInfo directoryInfo = new DirectoryInfo(DaysFolder(runFolder));
			if (!directoryInfo.Exists)
			{
				return list;
			}
			foreach (DirectoryInfo item in directoryInfo.GetDirectories("day*"))
			{
				Day day = Read(item.FullName);
				if (day != null && Complete(day))
				{
					list.Add(day);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the run's earlier days could not be listed: " + ex.Message);
		}
		return list.OrderByDescending((Day d) => d.At).ToList();
	}

	/// The days before the current one, for the list's drawer.
	internal static List<Day> Earlier(string runFolder)
	{
		string current = Current(runFolder)?.Name;
		return List(runFolder).Where((Day d) => d.Name != current).ToList();
	}

	private static bool Complete(Day day)
	{
		return File.Exists(day.Path + "/run.json") && (day.Host.Length > 0 ? File.Exists(day.Path + "/players/" + day.Host + "/save.es3") : !day.Hosted);
	}

	private static void Trim(string runFolder, string keep)
	{
		int max = Math.Max(1, EmporiumOption.SaveHistoryDays);
		DirectoryInfo directoryInfo = new DirectoryInfo(DaysFolder(runFolder));
		List<Day> list = directoryInfo.GetDirectories("day*").Select((DirectoryInfo d) => Read(d.FullName) ?? new Day { Name = d.Name, Path = d.FullName }).OrderByDescending((Day d) => d.At).ToList();
		foreach (Day item in list.Skip(max))
		{
			if (item.Name == keep)
			{
				continue;
			}
			try
			{
				System.IO.Directory.Delete(item.Path, recursive: true);
				Log.Info("versus: days/" + item.Name + " is older than the saves kept and is removed");
			}
			catch (Exception ex)
			{
				Log.Warn("versus: days/" + item.Name + " could not be removed: " + ex.Message);
			}
		}
	}

	internal static Day Find(string runFolder, string name)
	{
		if (string.IsNullOrEmpty(name) || name.IndexOfAny(new char[3] { '/', '\\', ':' }) >= 0 || name.Contains(".."))
		{
			return null;
		}
		Day day = Read(DaysFolder(runFolder) + "/" + name);
		return (day != null && Complete(day)) ? day : null;
	}

	/// The run's files and every shop's copy go back to that day; the host's own save follows with ApplyHost.
	/// Null when done; else the reason it was not.
	internal static string Rollback(string runFolder, string name)
	{
		Day day = Find(runFolder, name);
		if (day == null)
		{
			return "that day is no longer kept";
		}
		try
		{
			HashSet<string> hashSet = new HashSet<string>(System.IO.Directory.GetFiles(day.Path, "*.json").Select(System.IO.Path.GetFileName).Where((string f) => f != Record), StringComparer.OrdinalIgnoreCase);
			foreach (string file in System.IO.Directory.GetFiles(runFolder, "*.json"))
			{
				if (!hashSet.Contains(System.IO.Path.GetFileName(file)))
				{
					File.Delete(file);
				}
			}
			foreach (string item in hashSet)
			{
				File.Copy(day.Path + "/" + item, runFolder + "/" + item, overwrite: true);
			}
			string text = runFolder + "/players";
			System.IO.Directory.CreateDirectory(text);
			HashSet<string> hashSet2 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (System.IO.Directory.Exists(day.Path + "/players"))
			{
				foreach (string dir in System.IO.Directory.GetDirectories(day.Path + "/players"))
				{
					string fileName = System.IO.Path.GetFileName(dir);
					hashSet2.Add(fileName);
					System.IO.Directory.CreateDirectory(text + "/" + fileName);
					foreach (string file2 in System.IO.Directory.GetFiles(dir))
					{
						File.Copy(file2, text + "/" + fileName + "/" + System.IO.Path.GetFileName(file2), overwrite: true);
					}
				}
			}
			// A shop that joined after that day has no copy of it.
			foreach (string dir2 in System.IO.Directory.GetDirectories(text))
			{
				if (!hashSet2.Contains(System.IO.Path.GetFileName(dir2)))
				{
					System.IO.Directory.Delete(dir2, recursive: true);
				}
			}
			pendingHost = (day.Host.Length > 0) ? File.ReadAllBytes(day.Path + "/players/" + day.Host + "/save.es3") : null;
			SetCurrent(runFolder, day.Name);
			RolledBack++;
			LastRollback = day.Name;
			Log.Info("versus: the run goes back to lobby day " + day.LobbyDay + " (days/" + day.Name + "): its files and " + hashSet2.Count + " shop copy(ies)");
			return null;
		}
		catch (Exception ex)
		{
			Log.Error("versus: going back to days/" + name + " threw: " + ex);
			return "the run's files could not be put back: " + ex.Message;
		}
	}

	/// The host's own save takes its copy of the day rolled back to; the newer save stays in the game's history.
	/// Runs with the run's folder as the game's save folder.
	internal static void ApplyHost(int slot)
	{
		byte[] array = pendingHost;
		pendingHost = null;
		if (array == null || slot < 0)
		{
			return;
		}
		try
		{
			if (File.Exists(Paths.Under(SaveFiles.Slot(slot))))
			{
				SaveFiles.RotateIntoHistory(slot);
			}
			File.WriteAllBytes(Paths.Under(SaveFiles.Slot(slot)), array);
			Log.Info("versus: the host's shop (slot " + slot + ") is back on the day rolled back to");
		}
		catch (Exception ex)
		{
			Log.Error("versus: the host's save could not be put back: " + ex.Message);
		}
	}

	internal static bool HostPending => pendingHost != null;
}
