using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using Lang = ProbablyTogether.UI.Lang;
using Object = UnityEngine.Object;

namespace ProbablyTogether.Systems;

public sealed class VsRules
{
	public string run = "";

	public string name = "";

	/// buyout: the first shop owned outright wins, settled at a bedtime; days: the best score at the last day's bedtime.
	public string mode = "buyout";

	/// The run ends at the bedtime of this day at the latest.
	public int days = 14;

	public int bedSeconds = 120;

	/// The bedtime timer cannot end a day sooner than this after its morning.
	public int minDaySeconds;

	/// New shops skip the game's intro (the lobby's setting; a trade that cannot play it always skips).
	public bool skipIntro = true;

	/// Faction orders and the broker on the request board.
	public bool marketAdditions = true;

	public string difficulty = "normal";

	/// Days the lobby has started: one more after every bedtime.
	public int lobbyDay = 1;

	public bool ended;

	/// Every player's trade, perks, are dealt at random on their own copy.
	public bool randomTrade;

	public bool randomPerks;

	/// Uniquely Qualified: a trade one player has is theirs alone, across the run.
	public bool ownTrades = true;
}

public sealed class VsRow
{
	public int player;

	public string name = "";

	public ulong steam;

	public string spec = "";

	public int day;

	public int cash;

	public int debt;

	/// Owned items at full value, contraband apart; machines and the trash are not counted.
	public int stock;

	public int contraband;

	/// What the shop started with at full value (cash and items): the score counts from it.
	public int start;

	/// What the shop paid to own its property outright, as the host saw it on the day it was owned; counts in full.
	public int property;

	/// What the shop has paid for Joe Wild's network upgrades it holds.
	public int invested;

	/// The same when the run first counted it (-1: not yet); half of what is spent since adds to the score.
	public int investedStart = -1;

	/// The game holds the shop as owned outright.
	public bool owned;

	/// The run ended early and the player chose to stop: the row keeps its last numbers.
	public bool retired;

	/// Times the player started their shop again after a run ended early.
	public int resets;

	/// The order in which shops first had the cash for the buyout, as the host saw it (1: the first; 0: not yet). Breaks a tie.
	public int affordSeq;

	/// The shop's starting perks (ids).
	public List<string> perks = new List<string>();

	/// Cash change since this game day began, and over the whole previous game day.
	public int pnlToday;

	public int pnlYesterday;

	public Dictionary<string, int> rep = new Dictionary<string, int>();

	/// starting, morning, open, closed, out, night, over, offline
	public string state = "starting";

	public bool ready;

	public bool held;

	public int saveDay;

	public string saveHash = "";

	public int copyDay;

	public string copyHash = "";

	/// Rival Shops: the shop's display case, for the others' view-only look (VersusShowcase).
	public List<VsShowItem> show = new List<VsShowItem>();

	/// The score: cash, stock at half value and contraband at a quarter, less debt and the start.
	public int Worth => cash + stock / 2 + contraband / 4 - debt - start + (owned ? property : 0) + ((investedStart >= 0) ? (Math.Max(0, invested - investedStart) / 2) : 0);

	public bool InSync
	{
		get
		{
			if (saveHash.Length > 0)
			{
				return saveHash == copyHash;
			}
			return false;
		}
	}
}

public sealed class MsgVsStatus
{
	public string spec = "";

	public int day;

	public int cash;

	public int debt;

	public int stock;

	public int contraband;

	public int start;

	public int invested;

	public bool owned;

	public List<string> perks = new List<string>();

	public int pnlToday;

	public int pnlYesterday;

	public Dictionary<string, int> rep = new Dictionary<string, int>();

	public string state = "";

	public int saveDay;

	public string saveHash = "";

	public List<VsShowItem> show = new List<VsShowItem>();

	/// Open with a customer the game will not let the day end on (the landlord, a scripted visit).
	public bool held;
}

public sealed class MsgVsBoard
{
	public VsRules rules;

	public List<VsRow> rows = new List<VsRow>();

	/// Seconds until bedtime is forced, or -1 while nobody is ready.
	public int secondsLeft = -1;

	/// The same in milliseconds, so every copy counts down from the same moment.
	public int msLeft = -1;

	/// Timer milliseconds per real millisecond: 1, or the lab's time scale on a rig host (BedPace).
	public int pace = 1;

	/// On the run's end: the bedtime timer ran out.
	public bool timedOut;
}

public sealed class MsgVsBed
{
	public bool ready;
}

public sealed class MsgVsNight
{
	public int day;

	public bool timeout;
}

public sealed class MsgVsSave
{
	public int day;

	public string hash = "";

	public int part;

	public int parts;

	public string data = "";

	/// Written after the shop opened: the host keeps it as the latest copy, not as the morning's.
	public bool midday;
}

public sealed class MsgVsSaved
{
	public int day;

	public string hash = "";

	public bool ok;

	public string why = "";
}

/// Versus mode: every player runs a shop of their own in their own save; the host keeps a checked copy of every
/// player's latest save, the board (cash minus debt) and the shared bedtime. The game layer sees a solo game
/// (Net.Role reads Off); this system talks over the session through Net.Link.
public static class Versus
{
	private sealed class Upload
	{
		public int Day;

		public string Hash = "";

		public string[] Parts = new string[0];

		public int Got;

		public bool Midday;
	}

	internal const string KStatus = "vs.status";

	internal const string KBoard = "vs.board";

	internal const string KBed = "vs.bed";

	internal const string KNight = "vs.night";

	internal const string KSave = "vs.save";

	internal const string KSaved = "vs.saved";

	internal const string KEnd = "vs.end";

	private const int PartChars = 600000;

	internal static VsRules Rules;

	private static readonly Dictionary<int, VsRow> rows = new Dictionary<int, VsRow>();

	private static List<VsRow> board = new List<VsRow>();

	private static int boardSecondsLeft = -1;

	private static int boardMsLeft = -1;

	private static float boardAt;

	private static int boardPace = 1;

	// Host
	private static readonly Dictionary<int, Upload> uploads = new Dictionary<int, Upload>();

	private static long bedDeadlineMs;

	/// When the lobby day's morning came, on the host's clock.
	private static long dayStartMs;

	private static long bedEvalMs;

	private const long HeldMs = 60000L;

	private static int bedPace;

	/// Rig only (--br-bed-gametime on a bot copy): the bedtime timer and the shortest day count at the lab's time scale.
	internal static int BedPace
	{
		get
		{
			if (bedPace == 0)
			{
				bedPace = (ProbablyTogether.Bots.BotRunner.Enabled && Args.Has("--br-bed-gametime")) ? Math.Max(1, (int)ProbablyTogether.Bots.BotTimeScale.Factor) : 1;
			}
			return bedPace;
		}
	}

	/// The host's bedtime clock.
	private static long BedMs => Clock.Ms * BedPace;

	/// The bedtime timer's end, no sooner than the shortest day allows.
	private static long ForcedBedMs => (bedDeadlineMs > 0) ? Math.Max(bedDeadlineMs, dayStartMs + (long)(Rules?.minDaySeconds ?? 0) * 1000L) : 0L;

	private static bool boardDirty;

	private static float boardSentAt;

	// Folders
	private static string runFolder;

	private static string prevOverride;

	private static bool foldersSet;

	// This copy's own shop
	private static bool picking;

	private static float pickIdleSince = -1f;

	private static bool loadStarted;

	private static bool shopUp;

	private static bool localReady;

	private static bool nightPending;

	private static float closeWaitUntil = -1f;

	private static int nightFromDay;

	private static bool saveDirty;

	private static int savedSlot = -1;

	private static bool savedMidday;

	/// Mid-day copies kept as a shop's latest copy only.
	internal static int MiddayCopies;

	private static string lastSaveHash = "";

	private static int lastSaveDay;

	private static float statusAt;

	private static string lastStatus = "";

	internal static bool NightAllowed;

	/// The lobby day whose bedtime the coming night ends.
	internal static int NightLobbyDay;

	/// What this copy's own shop was dealt at random (null: picked).
	internal static string DealtTrade;

	internal static List<string> DealtPerks;

	internal static int NightsRun;

	internal static int NightsForced;

	internal static int UploadsSent;

	internal static int CopiesStored;

	internal static int CopiesRefused;

	internal static int SavesConfirmed;

	internal static int BoardsSeen;

	internal static string LastSavedWhy = "";

	internal static string LastProblem = "";

	internal static bool FromArgs => Args.Has("--br-versus");

	internal static bool Ended => Rules != null && Rules.ended;

	internal static bool LocalReady => localReady;

	internal static bool ShopUp => shopUp;

	/// A joiner on the game's new-game screens for their own shop.
	internal static bool Picking => picking && !loadStarted;

	/// The host's own trade, perks, dealt at random (its own choice; the rules' force applies to the others).
	private static bool hostRandomTrade;

	private static bool hostRandomPerks;

	internal static string RunFolder => runFolder;

	/// Times the run's files were put back to an earlier day this session; the systems that cache them read them again.
	internal static int Loads;

	internal static string RunKey => (Rules?.run ?? "") + "#" + Loads.ToString(CultureInfo.InvariantCulture);

	internal static string FolderKey => (runFolder == null) ? null : (runFolder + "#" + Loads.ToString(CultureInfo.InvariantCulture));

	internal static IReadOnlyList<VsRow> Board => board;

	internal static bool MarketAdditions => Rules?.marketAdditions ?? true;

	internal static bool HeldNow => board.Any((VsRow r) => r.held);

	/// The timer is stopped, waiting on a customer the day cannot end on.
	internal static bool TimerHeld
	{
		get
		{
			int secondsLeft = SecondsLeft;
			return secondsLeft >= 0 && secondsLeft <= HeldMs / 1000 && HeldNow;
		}
	}

	internal static int SecondsLeft
	{
		get
		{
			if (boardSecondsLeft < 0)
			{
				return -1;
			}
			double num2 = (double)(Time.realtimeSinceStartup - boardAt) * (double)boardPace;
			int num = ((boardMsLeft >= 0) ? Math.Max(0, (int)Math.Ceiling((double)boardMsLeft / 1000.0 - num2)) : Math.Max(0, boardSecondsLeft - (int)num2));
			// The host holds the timer at a minute while a shop has a customer the day cannot end on.
			return HeldNow ? Math.Max(num, Math.Min((int)(HeldMs / 1000), boardSecondsLeft)) : num;
		}
	}

	internal static VsRow Row(int player)
	{
		if (Net.LinkServer)
		{
			rows.TryGetValue(player, out var value);
			return value;
		}
		return board.FirstOrDefault((VsRow r) => r.player == player);
	}

	private static readonly Dictionary<string, KeyValuePair<Action<int, JToken>, Action<JToken>>> kinds = new Dictionary<string, KeyValuePair<Action<int, JToken>, Action<JToken>>>(StringComparer.Ordinal);

	/// A versus message kind of another system ("vs.<name>.*"): its host side and its player side (either may be null).
	internal static void RegisterKind(string kind, Action<int, JToken> onServer, Action<JToken> onClient)
	{
		kinds[kind] = new KeyValuePair<Action<int, JToken>, Action<JToken>>(onServer, onClient);
	}

	internal static bool Owns(string kind)
	{
		return kind != null && kind.StartsWith("vs.", StringComparison.Ordinal);
	}

	// ---- Starting

	internal static void StartFromArgs()
	{
		ServerConfig cfg = ServerConfig.Load();
		cfg.versus = true;
		if (Args.Has("--br-versus-resume"))
		{
			string text0 = LatestRun(Paths.Root);
			string text1 = (text0 == null) ? "no unfinished run in the folder" : HostResume(cfg, text0, Paths.Override);
			if (text1 != null)
			{
				Log.Error("versus: the run could not continue: " + text1);
			}
			return;
		}
		string why = HostBegin(cfg, cfg.newRun.difficulty);
		if (why != null)
		{
			Log.Error("versus: the run could not start: " + why);
			return;
		}
		Rules.randomTrade = cfg.forceRandomTrade;
		Rules.randomPerks = cfg.forceRandomPerks;
		Rules.ownTrades = cfg.playerOwnership;
		SetHostRandom(cfg.newRun.randomTrade || cfg.forceRandomTrade, cfg.newRun.randomPerks || cfg.forceRandomPerks);
		WriteRun();
		autoScenario = cfg.newRun.scenario;
		autoPerks = Args.Get("--br-versus-perks");
	}

	internal static void SetHostRandom(bool trade, bool perks)
	{
		hostRandomTrade = trade;
		hostRandomPerks = perks;
	}

	private static string autoScenario;

	private static string autoPerks;

	/// The lobby's start: the own shop starts on the next tick, not after the menu's usual wait.
	private static bool autoNow;

	/// A lobby player's own random choices for their shop.
	private static bool lobbyRandomTrade;

	private static bool lobbyRandomPerks;

	/// The host is in its lobby: neither its new shop nor its continued one starts yet.
	internal static bool Held;

	/// A player whose own shop loads by itself, without the new-game screens: continued, restored from the host, or chosen ahead.
	internal static bool OwnLoadPending => Net.Versus && !Net.LinkServer && !Held && !loadStarted && (continueSlot >= 0 || restoreSlot >= 0 || autoScenario != null);

	/// The run's rows: the shops on the board, those of a continued run included (offline until back).
	internal static IEnumerable<VsRow> Rows => rows.Values;

	/// The run's shops as this copy knows them: the host's rows, a player's board.
	internal static IEnumerable<VsRow> RunRows => Net.LinkServer ? rows.Values : board;

	/// The own shop's trade was dealt in the lobby: it starts with it, and shows it as dealt.
	private static bool ownDealt;

	private static bool lobbyDealt;

	/// Host, the lobby's Start: its own trade was dealt in the lobby.
	internal static void HostDealt()
	{
		ownDealt = true;
	}

	/// Host, the lobby's Start: a continued run's own shop loads on the next tick.
	internal static void Release()
	{
		Held = false;
		menuSince = Time.realtimeSinceStartup - 10f;
	}

	/// A lobby player: when the run's welcome comes, the own shop starts with these, without the new-game screens.
	/// dealt: the host dealt this trade at random in the lobby.
	internal static void StartWith(string trade, IEnumerable<string> perks, bool randomTrade, bool randomPerks, bool dealt = false)
	{
		lobbyDealt = dealt;
		lobbyTrade = string.IsNullOrEmpty(trade) ? "APPRENTICE" : trade;
		lobbyPerks = string.Join(",", perks ?? new List<string>());
		lobbyRandomTrade = randomTrade;
		lobbyRandomPerks = randomPerks;
	}

	private static string lobbyTrade;

	private static string lobbyPerks;

	/// Host: the run's lobby makes way for another save; the server and the lobby's players stay.
	internal static void DetachLobby(bool dropFolder)
	{
		string text = runFolder;
		Server.RemoveHost("the host changed the save");
		Net.Versus = false;
		RestoreFolders();
		Reset();
		Rules = null;
		Held = false;
		RandomStarts.ForceTrade = false;
		RandomStarts.ForcePerks = false;
		try
		{
			DirectoryInfo directoryInfo = new DirectoryInfo(text ?? "");
			if (dropFolder && directoryInfo.Exists && directoryInfo.GetFiles("save_*.es3", SearchOption.AllDirectories).Length == 0)
			{
				directoryInfo.Delete(recursive: true);
			}
		}
		catch
		{
		}
	}

	/// Host: leaves the run its lobby opened, before any shop started; a new run's folder goes with it.
	internal static void LeaveLobby(string why, bool dropFolder)
	{
		string text = runFolder;
		Leave(why);
		RestoreFolders();
		Reset();
		Rules = null;
		Held = false;
		RandomStarts.ForceTrade = false;
		RandomStarts.ForcePerks = false;
		if (!dropFolder || string.IsNullOrEmpty(text))
		{
			return;
		}
		try
		{
			DirectoryInfo directoryInfo = new DirectoryInfo(text);
			if (directoryInfo.Exists && directoryInfo.GetFiles("save_*.es3", SearchOption.AllDirectories).Length == 0)
			{
				directoryInfo.Delete(recursive: true);
				Log.Info("versus: the unstarted run's folder is gone (" + text + ")");
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the unstarted run's folder stayed: " + ex.Message);
		}
	}

	/// Host, the lobby's Start of a new run: the host's own shop starts with what NewGameData holds.
	internal static void HostStartNow()
	{
		Held = false;
		WriteRun();
		if (OnStartGame())
		{
			LoadShopScene();
		}
	}

	private static float menuSince = -1f;

	/// Host: the session for a new versus run. The host's own shop starts after this, on the game's own new-game path.
	internal static string HostBegin(ServerConfig cfg, string difficulty, string baseFolder = null, string restoreTo = null)
	{
		bool flag = baseFolder == null;
		string text0 = Paths.Override;
		Reset();
		hostRandomTrade = false;
		hostRandomPerks = false;
		Rules = new VsRules
		{
			run = "vs-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture),
			name = cfg.name ?? "",
			mode = (cfg.versusMode == "days") ? "days" : "buyout",
			days = cfg.versusDays,
			bedSeconds = cfg.readyTimeoutSeconds,
			minDaySeconds = Math.Max(0, Math.Min(60, cfg.versusMinDayMinutes)) * 60,
			marketAdditions = cfg.versusMarketAdditions,
			difficulty = string.IsNullOrEmpty(difficulty) ? "normal" : difficulty
		};
		if (!UseRunFolder(baseFolder ?? Paths.Root, flag ? text0 : restoreTo))
		{
			return "the run's folder could not be made";
		}
		Net.Versus = true;
		Net.Role = Role.Host;
		Net.LocalPlayer = 0;
		if (!Server.Start(cfg))
		{
			Leave("could not listen");
			return "port " + cfg.port + " is not usable";
		}
		Server.ShopReady = true;
		PlayerInfo host = Server.AddHost(ServerMode.HostName(), ServerMode.HostSteamId()).Info;
		OnJoined(host);
		WriteRun();
		dayStartMs = BedMs;
		Log.Info("versus: run " + Rules.run + " '" + Rules.name + "' is open on port " + cfg.port + ": " + Rules.days + " day(s), bedtime timer " + Rules.bedSeconds + " s, difficulty " + Rules.difficulty + "; folder " + runFolder);
		return null;
	}

	/// Points the game's saves at the run's folder under baseFolder; restoreTo is the folder in use after the run.
	private static bool UseRunFolder(string baseFolder, string restoreTo)
	{
		if (!foldersSet)
		{
			prevOverride = restoreTo;
		}
		if (!Paths.SetOverride(baseFolder + "/versus/" + Rules.run))
		{
			return false;
		}
		foldersSet = true;
		Paths.KeepSettings = true;
		runFolder = Paths.Root;
		return true;
	}

	/// The rules, and what the host holds of this player's shop (to continue it, or restore it on rejoin).
	internal static JToken RulesFor(PlayerInfo p)
	{
		JObject jObject = JObject.FromObject(Rules, Wire.Serializer);
		VsRow vsRow = (p != null && p.SteamId != 0L) ? rows.Values.FirstOrDefault((VsRow r) => r.steam == p.SteamId) : null;
		if (vsRow != null)
		{
			ReadCopyRecord(vsRow);
			jObject["copyHash"] = vsRow.copyHash ?? "";
			jObject["copyDay"] = vsRow.copyDay;
		}
		return jObject;
	}

	/// A joiner: the server runs a versus run. Pick a trade and perks on the game's screens and start a shop of one's own.
	internal static void ClientWelcome(JToken rules)
	{
		Reset();
		try
		{
			Rules = rules.ToObject<VsRules>(Wire.Serializer) ?? new VsRules();
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the run's rules are unreadable (" + ex.Message + "); defaults");
			Rules = new VsRules();
		}
		if (string.IsNullOrEmpty(Rules.run))
		{
			Rules.run = "vs-unnamed";
		}
		UseRunFolder(Paths.Root, Paths.Override);
		RandomStarts.ForceTrade = Rules.randomTrade;
		RandomStarts.ForcePerks = Rules.randomPerks;
		ProbablyTogether.UI.RandomBoxes.ResetJoin();
		try
		{
			ProbablyTogether.UI.JoinMenu.OnJoined();
			// A versus join stays on the menu for the new-game screens: the join window closes here.
			ProbablyTogether.UI.JoinMenu.CloseDialog();
			ProbablyTogether.UI.HostPanels.CloseJoin();
		}
		catch
		{
		}
		Log.Info("versus: joined run " + Rules.run + " '" + Rules.name + "' on lobby day " + Rules.lobbyDay + " of " + Rules.days + " (difficulty " + Rules.difficulty + ", bedtime timer " + Rules.bedSeconds + " s" + (Rules.randomTrade ? ", random trades" : "") + (Rules.randomPerks ? ", random perks" : "") + "); folder " + runFolder);
		string text2 = ((string)rules["copyHash"]) ?? "";
		KeyValuePair<int, string> keyValuePair = LocalSave();
		if (text2.Length > 0)
		{
			if (keyValuePair.Key >= 0 && keyValuePair.Value == text2)
			{
				Log.Info("versus: our save for this run matches the host's copy (" + text2.Substring(0, Math.Min(12, text2.Length)) + "): continuing it");
				continueSlot = keyValuePair.Key;
			}
			else
			{
				Log.Info("versus: our save for this run is " + ((keyValuePair.Key < 0) ? "missing" : "not the host's copy") + ": asking the host for its copy");
				restoreSlot = (keyValuePair.Key >= 0) ? keyValuePair.Key : 1;
				ToHost(KRestoreAsk, new MsgVsBed());
			}
			return;
		}
		if (keyValuePair.Key >= 0)
		{
			Log.Info("versus: the host has no copy of our shop yet; continuing our own save (slot " + keyValuePair.Key + ")");
			continueSlot = keyValuePair.Key;
			return;
		}
		if (lobbyTrade != null)
		{
			autoScenario = lobbyTrade;
			autoPerks = lobbyPerks;
			autoNow = true;
			ProbablyTogether.UI.RandomBoxes.JoinTrade = lobbyRandomTrade;
			ProbablyTogether.UI.RandomBoxes.JoinPerks = lobbyRandomPerks;
			ownDealt = lobbyDealt;
			lobbyDealt = false;
			lobbyTrade = null;
			lobbyPerks = null;
			Log.Info("versus: our own shop starts with what we chose in the lobby (" + autoScenario + ")");
			return;
		}
		string text = Args.Get("--br-versus-scenario");
		if (!string.IsNullOrEmpty(text))
		{
			autoScenario = text;
			autoPerks = Args.Get("--br-versus-perks");
			return;
		}
		OpenPicking();
	}

	private static void OpenPicking()
	{
		try
		{
			NewGameData instance = NewGameData.Instance;
			instance.saveSlot = -1;
			instance.saveFile = null;
			instance.startingPerks = new List<StartingPerk>();
			NewGameSpecializationUI.Open();
			picking = true;
			pickIdleSince = -1f;
			ProbablyTogether.UI.Notices.Show(Lang.Trf("Rival Shops run '{0}': pick your trade and perks for your own shop. The difficulty is the host's ({1}).", Rules.name, Rules.difficulty), "versus");
			Log.Info("versus: the game's new-game screens are up for our own shop");
		}
		catch (Exception ex)
		{
			LastProblem = "new game screens: " + ex.Message;
			Log.Error("versus: the new-game screens did not open: " + ex);
			Leave("the new-game screens did not open");
		}
	}

	/// The game's Start on its new-game screens. True: let the game start the run itself.
	internal static bool OnStartGame()
	{
		if (!Net.Versus || loadStarted || !ProbablyTogether.UI.Ui.AtMenu)
		{
			return false;
		}
		if (!picking && !Net.LinkHost)
		{
			return false;
		}
		NewGameData instance = NewGameData.Instance;
		instance.saveSlot = -1;
		instance.saveFile = null;
		instance.isLoadFromMainMenu = false;
		instance.disableTutorialHint = true;
		instance.difficultyId = Rules.difficulty;
		bool flag = !ownDealt && (Net.LinkHost ? hostRandomTrade : (ProbablyTogether.UI.RandomBoxes.TradeOn || Rules.randomTrade));
		bool flag2 = Net.LinkHost ? hostRandomPerks : (ProbablyTogether.UI.RandomBoxes.PerksOn || Rules.randomPerks);
		RandomStarts.DealOwn(instance, flag, flag2);
		if (ownDealt)
		{
			RandomStarts.ShowTrade = instance.startType.ToString();
		}
		DealtTrade = (flag || ownDealt) ? instance.startType.ToString() : null;
		ownDealt = false;
		DealtPerks = flag2 ? (instance.startingPerks ?? new List<StartingPerk>()).Select((StartingPerk p) => p.id).ToList() : null;
		picking = false;
		loadStarted = true;
		KeepStartChoice(instance);
		Log.Info("versus: our own shop starts (" + instance.startType.ToString() + ", " + instance.difficultyId + ", " + ((instance.startingPerks != null) ? instance.startingPerks.Count : 0) + " perk(s))");
		return true;
	}

	private static void AutoStart()
	{
		NewGameData instance = NewGameData.Instance;
		if (instance == null || !Enum.TryParse<NewGameData.StartType>(autoScenario ?? "", ignoreCase: true, out NewGameData.StartType result) || (int)result == 0)
		{
			Log.Warn("versus: unknown trade '" + autoScenario + "', the water merchant instead");
			result = (NewGameData.StartType)1;
		}
		instance.startingPerks = new List<StartingPerk>();
		foreach (string item in (autoPerks ?? "").Split(new char[1] { ',' }, StringSplitOptions.RemoveEmptyEntries))
		{
			StartingPerk startingPerk = Perks.Def(item.Trim());
			if (startingPerk != null)
			{
				instance.startingPerks.Add(startingPerk);
			}
		}
		instance.startType = result;
		instance.startScenarioId = "";
		instance.skipIntro = SkipsIntro(instance.startType);
		instance.endlessMode = false;
		autoScenario = null;
		picking = true;
		OnStartGame();
		LoadShopScene();
	}

	// ---- Joins and leaves (host)

	internal static void OnJoined(PlayerInfo p)
	{
		if (!Net.LinkServer || p == null)
		{
			return;
		}
		VsRow vsRow0 = (p.SteamId != 0L) ? rows.Values.FirstOrDefault((VsRow r) => r.steam == p.SteamId && r.player != p.Id) : null;
		if (vsRow0 != null)
		{
			rows.Remove(vsRow0.player);
			Log.Info("versus: " + p.Name + " is back (was player " + vsRow0.player + ")");
			Returns++;
			VersusFixer.PlayerMoved(vsRow0.player, p.Id);
			VersusGossip.PlayerMoved(vsRow0.player, p.Id);
			vsRow0.player = p.Id;
			rows[p.Id] = vsRow0;
		}
		if (!rows.TryGetValue(p.Id, out var value))
		{
			value = new VsRow
			{
				player = p.Id
			};
			rows[p.Id] = value;
		}
		value.name = p.Name;
		value.steam = p.SteamId;
		if (!value.retired)
		{
			value.state = "starting";
		}
		ReadCopyRecord(value);
		boardDirty = true;
		VersusEffects.OnJoined(p);
	}

	internal static void OnLeft(PlayerInfo p)
	{
		if (p != null && rows.TryGetValue(p.Id, out var value))
		{
			value.state = "offline";
			value.ready = false;
			uploads.Remove(p.Id);
			boardDirty = true;
			Log.Info("versus: " + p.Name + " left the run; their row stays on the board, offline");
		}
	}

	internal static void ClientLost(string why)
	{
		if (Rules != null)
		{
			Log.Info("versus: the link to the host is gone (" + why + "); back to the main menu, as in co-op");
			if (Game.ShopLoaded)
			{
				Game.ToMainMenu("the host is gone");
			}
		}
		picking = false;
		localReady = false;
		nightPending = false;
		lobbyTrade = null;
		lobbyPerks = null;
		lobbyDealt = false;
	}

	/// Ends this copy's part in the run: the host closes the lobby, a player disconnects.
	internal static void Leave(string why)
	{
		Log.Info("versus: leaving the run (" + why + ")");
		if (Net.LinkHost)
		{
			Server.Stopping = true;
			Server.Goodbye(why);
			Server.StopListening();
			Server.ResetAfterHost();
			Net.Players.Clear();
			Net.LocalPlayer = 0;
			Net.Role = Role.Off;
			Net.Versus = false;
		}
		else if (Net.LinkOnline)
		{
			Client.Disconnect(why);
		}
		Net.Versus = false;
		picking = false;
	}

	private static void RestoreFolders()
	{
		if (!foldersSet)
		{
			return;
		}
		foldersSet = false;
		if (prevOverride != null)
		{
			Paths.SetOverride(prevOverride);
		}
		else
		{
			Paths.ClearOverride();
			Paths.KeepSettings = false;
		}
		prevOverride = null;
	}

	private static void Reset()
	{
		rows.Clear();
		board = new List<VsRow>();
		uploads.Clear();
		boardSecondsLeft = -1;
		boardMsLeft = -1;
		bedDeadlineMs = 0L;
		bedEvalMs = 0L;
		picking = false;
		loadStarted = false;
		shopUp = false;
		localReady = false;
		nightPending = false;
		closeWaitUntil = -1f;
		saveDirty = false;
		lastSaveHash = "";
		lastSaveDay = 0;
		lastStatus = "";
		NightAllowed = false;
		startValue = -1;
		stockAt = -10f;
		cashDay = -1;
		pnlYesterday = 0;
		VersusFixer.Reset();
		VersusEffects.Reset();
		continueSlot = -1;
		restoreSlot = -1;
		restoreParts = null;
		rollingBack = false;
		AwaitingChoice = false;
		choiceMade = false;
		Retired = false;
		resetDay = 0;
		resetSlot = -1;
		ownDealt = false;
	}

	// ---- A run that ends early, a rejoin, a resumed run

	internal const string KOut = "vs.run.out";

	internal const string KReset = "vs.run.reset";

	internal const string KRestoreAsk = "vs.run.restoreask";

	internal const string KRestore = "vs.run.restore";

	internal const string KRollback = "vs.run.rollback";

	/// The host put the run back to an earlier day: the copy that comes is loaded in place.
	private static bool rollingBack;

	internal static int Rollbacks;

	private static int continueSlot = -1;

	private static int restoreSlot = -1;

	private static string[] restoreParts;

	private static int restoreGot;

	private static bool choiceMade;

	/// The run ended early (death, eviction): this copy's player is asked to stop or start again.
	internal static bool AwaitingChoice { get; private set; }

	/// This player stopped after an earlier game-over: their score is frozen on the board while they play on.
	/// The host's row says so too, which covers a copy that rejoined.
	internal static bool Stopped
	{
		get
		{
			if (!Retired)
			{
				return Row(Net.LocalPlayer)?.retired ?? false;
			}
			return true;
		}
	}

	/// Shops this copy started again after stopping, with the score kept frozen.
	internal static int FrozenRestarts;

	internal static int Resets;

	internal static int Restores;

	internal static int Continues;

	/// Host: players who came back to their row.
	internal static int Returns;

	internal static bool Retired;

	private static string StartChoiceFile => runFolder + "/start-choice.json";

	/// The trade and perks this copy's shop started with, for a reset.
	private static void KeepStartChoice(NewGameData ngd)
	{
		try
		{
			File.WriteAllText(StartChoiceFile, new JObject
			{
				["startType"] = ngd.startType.ToString(),
				["perks"] = new JArray((ngd.startingPerks ?? new List<StartingPerk>()).Where((StartingPerk p) => p != null).Select((StartingPerk p) => p.id)),
				["endless"] = ngd.endlessMode
			}.ToString());
		}
		catch (Exception ex)
		{
			Log.Warn("versus: the shop's start could not be kept: " + ex.Message);
		}
	}

	/// The newest save of this copy in the run's folder (slot, hash), or slot -1.
	private static KeyValuePair<int, string> LocalSave()
	{
		try
		{
			FileInfo fileInfo = new DirectoryInfo(runFolder).GetFiles("save_*.es3").Where((FileInfo f) => System.Text.RegularExpressions.Regex.IsMatch(f.Name, "^save_\\d+\\.es3$")).OrderByDescending((FileInfo f) => f.LastWriteTimeUtc).FirstOrDefault();
			if (fileInfo != null)
			{
				int key = int.Parse(fileInfo.Name.Substring(5, fileInfo.Name.Length - 9), CultureInfo.InvariantCulture);
				return new KeyValuePair<int, string>(key, Hash(File.ReadAllBytes(fileInfo.FullName)));
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: our save in the run's folder could not be read: " + ex.Message);
		}
		return new KeyValuePair<int, string>(-1, "");
	}

	/// The shop scene, behind the menu's own fade to black when the menu is up, as the game's own start does.
	private static void LoadShopScene()
	{
		Game.LoadShopScene();
	}

	/// Whether a new shop of this trade skips the game's intro: the run's setting, or a trade that cannot play it.
	internal static bool SkipsIntro(NewGameData.StartType trade)
	{
		return Rules == null || Rules.skipIntro || (StartingScenario.GetByStartType(trade)?.skipIntro ?? false);
	}

	/// Loads this copy's shop from its save in the run's folder.
	private static void LoadSave(int slot)
	{
		NewGameData instance = NewGameData.Instance;
		instance.saveSlot = slot;
		instance.saveFile = null;
		instance.isLoadFromMainMenu = false;
		loadStarted = true;
		picking = false;
		Continues++;
		Log.Info("versus: our shop continues from slot " + slot);
		LoadShopScene();
	}

	private static void ServerRestoreAsk(int player)
	{
		if (!rows.TryGetValue(player, out var value))
		{
			return;
		}
		string text = CopyFolder(value) + "/save.es3";
		if (!File.Exists(text))
		{
			Log.Warn("versus: " + value.name + " asked for their copy, but the host has none");
			return;
		}
		byte[] array = File.ReadAllBytes(text);
		string text2 = Convert.ToBase64String(Gzip(array));
		int num = Math.Max(1, (text2.Length + PartChars - 1) / PartChars);
		for (int i = 0; i < num; i++)
		{
			int num2 = i * PartChars;
			ToPlayer(player, KRestore, new MsgVsSave
			{
				day = value.copyDay,
				hash = Hash(array),
				part = i,
				parts = num,
				data = text2.Substring(num2, Math.Min(PartChars, text2.Length - num2))
			});
		}
		Log.Info("versus: " + value.name + "'s copy (day " + value.copyDay + ", " + array.Length / 1024 + " KB) goes back to them in " + num + " part(s)");
	}

	private static void OnRestore(MsgVsSave m)
	{
		if (m == null || restoreSlot < 0 || m.parts < 1 || m.part < 0 || m.part >= m.parts)
		{
			return;
		}
		if (restoreParts == null || restoreParts.Length != m.parts)
		{
			restoreParts = new string[m.parts];
			restoreGot = 0;
		}
		if (restoreParts[m.part] == null)
		{
			restoreParts[m.part] = m.data ?? "";
			restoreGot++;
		}
		if (restoreGot < restoreParts.Length)
		{
			return;
		}
		try
		{
			byte[] array = Gunzip(Convert.FromBase64String(string.Concat(restoreParts)));
			if (Hash(array) != m.hash)
			{
				Log.Warn("versus: the host's copy arrived damaged; not used");
				return;
			}
			string text = Paths.Under(SaveFiles.Slot(restoreSlot));
			bool flag = File.Exists(text) && Hash(File.ReadAllBytes(text)) == m.hash;
			if (!flag)
			{
				// Our own newer save stays in the game's history for this slot.
				if (File.Exists(text))
				{
					SaveFiles.RotateIntoHistory(restoreSlot);
				}
				File.WriteAllBytes(text, array);
			}
			Restores++;
			Log.Info("versus: our shop is restored from the host's copy (day " + m.day + ", slot " + restoreSlot + ")" + (flag ? "; it was our save already" : ""));
			if (rollingBack)
			{
				rollingBack = false;
				ProbablyTogether.UI.Notices.Show(Lang.Trf("The host went back to day {0}.", m.day.ToString(CultureInfo.InvariantCulture)), "versus");
				ReloadOwnShop(restoreSlot);
			}
			else
			{
				ProbablyTogether.UI.Notices.Show(Lang.Trf("Your shop was restored from the host's copy of day {0}.", m.day.ToString(CultureInfo.InvariantCulture)), "versus");
				continueSlot = restoreSlot;
			}
		}
		catch (Exception ex)
		{
			Log.Error("versus: restoring our shop threw: " + ex);
		}
		finally
		{
			restoreSlot = -1;
			restoreParts = null;
		}
	}

	private static void OnRollback(MsgVsNight m)
	{
		if (m == null || Rules == null || Net.LinkServer)
		{
			return;
		}
		Rules.lobbyDay = m.day;
		PlayerStore store = Game.Store;
		int num = (store != null && store.saveSlotId >= 0) ? store.saveSlotId : LocalSave().Key;
		rollingBack = true;
		restoreSlot = (num >= 0) ? num : 1;
		restoreParts = null;
		Log.Info("versus: the host put the run back to lobby day " + m.day + ": asking for our copy of that day");
		ToHost(KRestoreAsk, new MsgVsBed());
	}

	/// The host goes back to the run's lobby: every player goes into it still connected; the session's own state goes
	/// with the menu and the run continues from its folder at the lobby's Start.
	internal static bool HostToLobby()
	{
		if (!Net.LinkHost || runFolder == null)
		{
			return false;
		}
		Server.ToLobby("the host went back to the lobby");
		Net.Versus = false;
		Game.ToMainMenu("the host went back to the lobby");
		return true;
	}

	/// The host puts the run back to a kept day while everyone plays on: every connected shop loads its copy of that
	/// day in place. Null when under way; else the reason it was not.
	internal static string HostRollback(string dayName)
	{
		if (!Net.LinkHost || runFolder == null || Rules == null)
		{
			return "not hosting a run";
		}
		string text = VersusDays.Rollback(runFolder, dayName);
		if (text != null)
		{
			return text;
		}
		PlayerStore store = Game.Store;
		int num = (store != null && store.saveSlotId >= 0) ? store.saveSlotId : LocalSave().Key;
		VersusDays.ApplyHost(num);
		ReloadRun();
		int num2 = 0;
		foreach (VsRow item in rows.Values.ToList())
		{
			if (item.player != Net.LocalPlayer && item.player > 0 && item.state != "offline" && item.copyHash.Length > 0)
			{
				ToPlayer(item.player, KRollback, new MsgVsNight
				{
					day = Rules.lobbyDay
				});
				num2++;
			}
		}
		Rollbacks++;
		Log.Info("versus: the run is back on lobby day " + Rules.lobbyDay + "; " + num2 + " connected shop(s) load their copy of it");
		ReloadOwnShop(num);
		return null;
	}

	/// The run's record and the board as run.json has them.
	private static void ReloadRun()
	{
		JObject jObject = JObject.Parse(File.ReadAllText(runFolder + "/run.json"));
		VsRules vsRules = jObject.ToObject<VsRules>(Wire.Serializer);
		if (vsRules != null)
		{
			vsRules.run = Rules.run;
			Rules = vsRules;
		}
		foreach (JToken item in (jObject["players"] as JArray) ?? new JArray())
		{
			ulong.TryParse(((string)item["steam"]) ?? "", out var steam);
			string name = ((string)item["name"]) ?? "";
			VsRow vsRow = rows.Values.FirstOrDefault((VsRow r) => (steam != 0L) ? (r.steam == steam) : (r.name == name));
			if (vsRow == null)
			{
				continue;
			}
			vsRow.spec = ((string)item["spec"]) ?? vsRow.spec;
			vsRow.day = ((int?)item["day"]) ?? vsRow.day;
			vsRow.cash = ((int?)item["cash"]) ?? vsRow.cash;
			vsRow.debt = ((int?)item["debt"]) ?? vsRow.debt;
			vsRow.stock = ((int?)item["stock"]) ?? vsRow.stock;
			vsRow.contraband = ((int?)item["contraband"]) ?? vsRow.contraband;
			vsRow.start = ((int?)item["start"]) ?? vsRow.start;
			vsRow.invested = ((int?)item["invested"]) ?? vsRow.invested;
			vsRow.property = ((int?)item["property"]) ?? 0;
			vsRow.investedStart = ((int?)item["investedStart"]) ?? -1;
			vsRow.owned = ((bool?)item["owned"]) ?? false;
			vsRow.retired = ((bool?)item["retired"]) ?? false;
			vsRow.resets = ((int?)item["resets"]) ?? 0;
			vsRow.affordSeq = ((int?)item["affordSeq"]) ?? 0;
			vsRow.perks = ((item["perks"] as JArray) ?? new JArray()).Select((JToken t) => (string)t).Where((string t) => !string.IsNullOrEmpty(t)).ToList();
			if (vsRow.retired)
			{
				vsRow.state = "over";
			}
		}
		foreach (VsRow value in rows.Values)
		{
			value.ready = false;
			ReadCopyRecord(value);
		}
		uploads.Clear();
		bedDeadlineMs = 0L;
		bedEvalMs = 0L;
		dayStartMs = BedMs;
		boardDirty = true;
	}

	/// This copy's shop loads again from its slot without leaving the run.
	private static void ReloadOwnShop(int slot)
	{
		shopUp = false;
		picking = false;
		localReady = false;
		nightPending = false;
		closeWaitUntil = -1f;
		saveDirty = false;
		lastSaveHash = "";
		lastSaveDay = 0;
		lastStatus = "";
		startValue = -1;
		stockAt = -10f;
		cashDay = -1;
		pnlYesterday = 0;
		AwaitingChoice = false;
		choiceMade = false;
		NightAllowed = false;
		VersusFixer.Reset();
		VersusEffects.Reset();
		Loads++;
		try
		{
			PlayerStore store = Game.Store;
			if (store != null)
			{
				store.Reset();
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: PlayerStore.Reset: " + ex.Message);
		}
		Game.ResetShopStatics();
		NewGameData instance = NewGameData.Instance;
		instance.saveSlot = slot;
		instance.saveFile = null;
		instance.isLoadFromMainMenu = false;
		loadStarted = true;
		Log.Info("versus: our shop loads again from slot " + slot + " (lobby day " + (Rules?.lobbyDay ?? 0) + ")");
		LoadShopScene();
	}

	/// The game-over screen is up: ask once whether to stop or start again.
	private static void RunEndTick()
	{
		if (!shopUp || choiceMade || AwaitingChoice || Ended)
		{
			return;
		}
		PlayerStore store = Game.Store;
		if (store != null && LocalState(store) == "over")
		{
			AwaitingChoice = true;
			Log.Info("versus: our run ended early (day " + Game.Day + "); stop or start again");
		}
	}

	/// Freeze: the board keeps this shop's score as it is and bedtime no longer waits for it; the player goes on in a new
	/// shop with the same trade and perks on the lobby's day, which counts for nothing. A frozen player whose shop fails
	/// again is asked again.
	internal static void ChooseOut()
	{
		if (!AwaitingChoice)
		{
			return;
		}
		bool flag = !Stopped;
		Retired = true;
		FrozenRestarts++;
		if (flag)
		{
			SendStatus(force: true);
			ToHost(KOut, new MsgVsBed
			{
				ready = true
			});
		}
		Log.Info("versus: " + (flag ? "we are out of the race; our score is frozen" : "our shop failed again; our score stays frozen") + " and a new shop starts");
		StartAgain(scored: false);
	}

	/// A reset's new game: the lobby day it starts on (0: none pending), and the slot it replaces (-1: a new slot).
	private static int resetDay;

	private static int resetSlot = -1;

	private const string StartDayKey = "bellun.vs.startDay";

	/// The game day this shop started on: 1, or the lobby's day when a reset started it.
	internal static int StartDayOf(PlayerStore store)
	{
		if (store?.modData != null && store.modData.TryGetValue(StartDayKey, out var value) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) && result > 1)
		{
			return result;
		}
		return 1;
	}

	/// This shop's own day count: day 1 is the day it started on.
	internal static int ShopDay
	{
		get
		{
			StoreStation station = Game.Station;
			return (station == null) ? 0 : (station.dayCounter - StartDayOf(Game.Store) + 1);
		}
	}

	/// PlayerStore.StartNewGame, before: a reset's new game counts its days from the lobby's day.
	internal static void BeforeNewGame(PlayerStore store)
	{
		store.startingDay = (Net.Versus && resetDay > 1) ? resetDay : 1;
	}

	/// PlayerStore.StartNewGame, after: the start day is kept in the save; the rent countdown follows the calendar.
	internal static void AfterNewGame(PlayerStore store)
	{
		if (!Net.Versus || resetDay <= 1)
		{
			resetDay = 0;
			return;
		}
		store.ModData()[StartDayKey] = resetDay.ToString(CultureInfo.InvariantCulture);
		store.dayUntilRent = store.GetRentDayCounter();
		Log.Info("versus: our new shop starts on day " + StoreStation.Instance.dayCounter + ", the lobby's day; rent in " + store.dayUntilRent + " day(s)");
		resetDay = 0;
	}

	/// PlayerStore.LoadGame, after: the start day does not travel in the game's own fields.
	internal static void AfterLoadGame(PlayerStore store)
	{
		if (Net.Versus)
		{
			store.startingDay = StartDayOf(store);
		}
	}

	/// SaveFiles.NextFreeSlotId: a reset's first save takes the old shop's slot. -1 lets the game pick.
	internal static int TakeResetSlot()
	{
		int num = Net.Versus ? resetSlot : (-1);
		resetSlot = -1;
		if (num >= 0)
		{
			Log.Info("versus: the new shop saves in slot " + num + "; the old shop's save goes to the game's history for that slot");
		}
		return num;
	}

	/// Start again: a fresh shop with the same trade and perks, on the lobby's day, so the days stay in step.
	internal static void ChooseReset()
	{
		if (!AwaitingChoice)
		{
			return;
		}
		Retired = false;
		StartAgain(scored: true);
	}

	/// A new shop with the same trade and perks on the lobby's day. Scored: the host counts it from its own start;
	/// otherwise the row keeps its frozen score.
	private static void StartAgain(bool scored)
	{
		AwaitingChoice = false;
		choiceMade = false;
		NewGameData instance = NewGameData.Instance;
		try
		{
			JObject jObject = File.Exists(StartChoiceFile) ? JObject.Parse(File.ReadAllText(StartChoiceFile)) : new JObject();
			if (Enum.TryParse<NewGameData.StartType>(((string)jObject["startType"]) ?? "", ignoreCase: true, out var result))
			{
				instance.startType = result;
				instance.startScenarioId = StartingScenario.GetByStartType(result)?.id ?? "";
			}
			instance.startingPerks = ((jObject["perks"] as JArray) ?? new JArray()).Select((JToken t) => Perks.Def((string)t)).Where((StartingPerk p) => p != null).ToList();
			instance.endlessMode = (bool?)jObject["endless"] ?? false;
		}
		catch (Exception ex)
		{
			Log.Warn("versus: our shop's start could not be read (" + ex.Message + "); starting with what the game has");
		}
		instance.saveSlot = -1;
		instance.saveFile = null;
		instance.isLoadFromMainMenu = false;
		instance.skipIntro = true;
		instance.disableTutorialHint = true;
		instance.difficultyId = Rules.difficulty;
		try
		{
			if (File.Exists(StartFile))
			{
				File.Delete(StartFile);
			}
		}
		catch
		{
		}
		startValue = -1;
		stockAt = -10f;
		cashDay = -1;
		pnlYesterday = 0;
		shopUp = false;
		loadStarted = true;
		lastSaveHash = "";
		lastSaveDay = 0;
		lastStatus = "";
		localReady = false;
		nightPending = false;
		// The new game starts on the lobby's day and writes over the old shop's slot (the game keeps the old file in its history).
		resetDay = Math.Max(1, Rules.lobbyDay);
		PlayerStore store = Game.Store;
		resetSlot = (store != null && store.saveSlotId >= 0) ? store.saveSlotId : LocalSave().Key;
		VersusFixer.TakeJobs();
		Resets++;
		if (scored)
		{
			ToHost(KReset, new MsgVsBed
			{
				ready = true
			});
		}
		Log.Info("versus: our shop starts again (" + instance.startType.ToString() + ", " + instance.startingPerks.Count + " perk(s)) on lobby day " + resetDay + (resetSlot >= 0 ? (", in slot " + resetSlot) : "") + "; the days played are lost");
		LoadShopScene();
	}

	private static void ServerRunEnd(int player, bool reset)
	{
		if (!rows.TryGetValue(player, out var value))
		{
			return;
		}
		if (reset)
		{
			// The row keeps the player and counts the reset; the numbers are the new shop's from its first status on.
			value.resets++;
			value.state = "starting";
			value.retired = false;
			value.affordSeq = 0;
			value.start = 0;
			value.invested = 0;
			value.property = 0;
			value.investedStart = -1;
			value.cash = 0;
			value.debt = 0;
			value.stock = 0;
			value.contraband = 0;
			value.owned = false;
			value.pnlToday = 0;
			value.pnlYesterday = 0;
			value.saveDay = 0;
			value.saveHash = "";
			value.ready = false;
			Log.Info("versus: " + value.name + " starts their shop again on lobby day " + Rules.lobbyDay + " (reset " + value.resets + ")");
		}
		else
		{
			value.retired = true;
			value.state = "over";
			value.ready = false;
			Log.Info("versus: " + value.name + " is out of the run; their score stays at " + value.Worth);
		}
		boardDirty = true;
		WriteRun();
	}

	/// Host: continues a versus run from its folder. Null when under way.
	internal static string HostResume(ServerConfig cfg, string folder, string restoreTo)
	{
		JObject jObject;
		try
		{
			jObject = JObject.Parse(File.ReadAllText(folder + "/run.json"));
		}
		catch (Exception ex)
		{
			return "the run's record is unreadable: " + ex.Message;
		}
		Reset();
		Rules = jObject.ToObject<VsRules>(Wire.Serializer) ?? new VsRules();
		dayStartMs = BedMs;
		if (Rules.ended)
		{
			return "that run is over";
		}
		string fullName = System.IO.Directory.GetParent(System.IO.Directory.GetParent(folder).FullName).FullName.Replace('\\', '/');
		if (!UseRunFolder(fullName, restoreTo))
		{
			return "the run's folder could not be used";
		}
		if (VersusDays.HostPending)
		{
			VersusDays.ApplyHost(LocalSave().Key);
		}
		foreach (JToken item in (jObject["players"] as JArray) ?? new JArray())
		{
			ulong.TryParse(((string)item["steam"]) ?? "", out var result);
			VsRow vsRow = new VsRow
			{
				player = ((int?)item["player"]) ?? 0,
				name = ((string)item["name"]) ?? "",
				steam = result,
				spec = ((string)item["spec"]) ?? "",
				day = ((int?)item["day"]) ?? 0,
				cash = ((int?)item["cash"]) ?? 0,
				debt = ((int?)item["debt"]) ?? 0,
				stock = ((int?)item["stock"]) ?? 0,
				contraband = ((int?)item["contraband"]) ?? 0,
				start = ((int?)item["start"]) ?? 0,
				owned = ((bool?)item["owned"]) ?? false,
				retired = ((bool?)item["retired"]) ?? false,
				resets = ((int?)item["resets"]) ?? 0,
				affordSeq = ((int?)item["affordSeq"]) ?? 0,
				perks = ((item["perks"] as JArray) ?? new JArray()).Select((JToken t) => (string)t).Where((string t) => !string.IsNullOrEmpty(t)).ToList(),
				state = (((bool?)item["retired"]) ?? false) ? "over" : "offline"
			};
			// Ids of the last session are not reused: a negative key until the player is back.
			vsRow.player = -1 - rows.Count;
			ReadCopyRecord(vsRow);
			rows[vsRow.player] = vsRow;
		}
		Net.Versus = true;
		Net.Role = Role.Host;
		Net.LocalPlayer = 0;
		if (!Server.Start(cfg))
		{
			Leave("could not listen");
			return "port " + cfg.port + " is not usable";
		}
		Server.ShopReady = true;
		PlayerInfo host = Server.AddHost(ServerMode.HostName(), ServerMode.HostSteamId()).Info;
		OnJoined(host);
		KeyValuePair<int, string> keyValuePair = LocalSave();
		if (keyValuePair.Key < 0)
		{
			return "the host's own save of the run is missing";
		}
		continueSlot = keyValuePair.Key;
		WriteRun();
		Log.Info("versus: run " + Rules.run + " '" + Rules.name + "' continues on port " + cfg.port + " at lobby day " + Rules.lobbyDay + " of " + Rules.days + " with " + rows.Count + " shop(s) on the board");
		return null;
	}

	/// The newest unfinished versus run under baseFolder/versus, or null.
	internal static string LatestRun(string baseFolder)
	{
		try
		{
			DirectoryInfo directoryInfo = new DirectoryInfo(baseFolder + "/versus");
			if (!directoryInfo.Exists)
			{
				return null;
			}
			foreach (DirectoryInfo item in directoryInfo.GetDirectories().OrderByDescending((DirectoryInfo d) => d.LastWriteTimeUtc))
			{
				string path = item.FullName + "/run.json";
				if (File.Exists(path) && !(((bool?)JObject.Parse(File.ReadAllText(path))["ended"]) ?? false))
				{
					return item.FullName.Replace('\\', '/');
				}
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: looking for a run to continue threw: " + ex.Message);
		}
		return null;
	}

	// ---- Frames

	internal static void OnServerFrame(int player, string kind, JToken d)
	{
		if (kinds.TryGetValue(kind, out var value0))
		{
			try
			{
				value0.Key?.Invoke(player, d);
			}
			catch (Exception ex1)
			{
				Log.Error("versus: " + kind + " from " + Net.PlayerName(player) + " threw: " + ex1);
			}
			return;
		}
		if (VersusFixer.Owns(kind))
		{
			try
			{
				VersusFixer.OnServerFrame(player, kind, d);
			}
			catch (Exception ex0)
			{
				Log.Error("versus: " + kind + " from " + Net.PlayerName(player) + " threw: " + ex0);
			}
			return;
		}
		try
		{
			switch (kind)
			{
			case KStatus:
				ServerStatus(player, Wire.To<MsgVsStatus>(d));
				break;
			case KBed:
				ServerBed(player, Wire.To<MsgVsBed>(d)?.ready ?? false);
				break;
			case KSave:
				ServerSave(player, Wire.To<MsgVsSave>(d));
				break;
			case KOut:
				ServerRunEnd(player, reset: false);
				break;
			case KReset:
				ServerRunEnd(player, reset: true);
				break;
			case KRestoreAsk:
				ServerRestoreAsk(player);
				break;
			default:
				Log.Warn("versus: unexpected " + kind + " from " + Net.PlayerName(player));
				break;
			}
		}
		catch (Exception ex)
		{
			Log.Error("versus: " + kind + " from " + Net.PlayerName(player) + " threw: " + ex);
		}
	}

	internal static void OnClientFrame(string kind, JToken d)
	{
		if (kinds.TryGetValue(kind, out var value0))
		{
			try
			{
				value0.Value?.Invoke(d);
			}
			catch (Exception ex1)
			{
				Log.Error("versus: " + kind + " threw: " + ex1);
			}
			return;
		}
		if (VersusFixer.Owns(kind))
		{
			try
			{
				VersusFixer.OnClientFrame(kind, d);
			}
			catch (Exception ex0)
			{
				Log.Error("versus: " + kind + " threw: " + ex0);
			}
			return;
		}
		try
		{
			switch (kind)
			{
			case KBoard:
				ApplyBoard(Wire.To<MsgVsBoard>(d));
				break;
			case KNight:
				OnNight(Wire.To<MsgVsNight>(d));
				break;
			case KSaved:
				OnSaved(Wire.To<MsgVsSaved>(d));
				break;
			case KRestore:
				OnRestore(Wire.To<MsgVsSave>(d));
				break;
			case KRollback:
				OnRollback(Wire.To<MsgVsNight>(d));
				break;
			case KEnd:
			{
				MsgVsBoard msgVsBoard = Wire.To<MsgVsBoard>(d);
				BedtimeCues.NightCalled(msgVsBoard?.timedOut ?? false);
				ApplyBoard(msgVsBoard);
				OnEnd();
				break;
			}
			default:
				Log.Warn("versus: unexpected " + kind + " from the host");
				break;
			}
		}
		catch (Exception ex)
		{
			Log.Error("versus: " + kind + " threw: " + ex);
		}
	}

	internal static void ToHost(string kind, object msg)
	{
		if (Net.LinkHost)
		{
			OnServerFrame(Net.LocalPlayer, kind, JToken.FromObject(msg, Wire.Serializer));
		}
		else if (Net.LinkOnline && Client.Connected)
		{
			Client.Send(Wire.Encode(kind, msg));
		}
	}

	/// Host: to every player and this copy.
	internal static void Broadcast(string kind, object msg)
	{
		ToAll(kind, msg);
	}

	internal static void ToPlayer(int player, string kind, object msg)
	{
		if (player == Net.LocalPlayer)
		{
			OnClientFrame(kind, JToken.FromObject(msg, Wire.Serializer));
		}
		else if (Server.ByPlayer.TryGetValue(player, out var value))
		{
			value.Conn.Send(Wire.Encode(kind, msg));
		}
	}

	private static void ToAll(string kind, object msg)
	{
		Server.SendToJoined(Wire.Encode(kind, msg), -1);
		OnClientFrame(kind, JToken.FromObject(msg, Wire.Serializer));
	}

	// ---- Status and board

	private static MsgVsStatus ReadStatus()
	{
		MsgVsStatus msgVsStatus = new MsgVsStatus
		{
			saveDay = lastSaveDay,
			saveHash = lastSaveHash
		};
		PlayerStore store = Game.Store;
		if (!shopUp || store == null || !Game.ShopLoaded)
		{
			msgVsStatus.state = (shopUp ? "loading" : "starting");
			return msgVsStatus;
		}
		msgVsStatus.spec = store.startType.ToString();
		msgVsStatus.day = Game.Day;
		msgVsStatus.cash = store.playerCash;
		msgVsStatus.debt = Debt(store);
		if (store.storeReputations != null)
		{
			foreach (StoreReputation storeReputation in store.storeReputations)
			{
				if (storeReputation != null && !string.IsNullOrEmpty(storeReputation.factionId))
				{
					msgVsStatus.rep[storeReputation.factionId] = storeReputation.GetReputation();
				}
			}
		}
		ReadStock(msgVsStatus);
		msgVsStatus.start = StartValue(msgVsStatus);
		msgVsStatus.invested = Invested(store);
		msgVsStatus.owned = store.IsPropertyPaid;
		msgVsStatus.perks = (store.startingPerks ?? new List<StartingPerk>()).Where((StartingPerk p) => p != null).Select((StartingPerk p) => p.id).ToList();
		TrackDayCash(store);
		msgVsStatus.pnlToday = store.playerCash - dayStartCash;
		msgVsStatus.pnlYesterday = pnlYesterday;
		msgVsStatus.state = LocalState(store);
		msgVsStatus.held = msgVsStatus.state == "open" && !store.CanEndDay();
		msgVsStatus.show = VersusShowcase.Current();
		return msgVsStatus;
	}

	private static float stockAt = -10f;

	private static int stockValue;

	private static int contrabandValue;

	private static int startValue = -1;

	/// Owned items at the game's own value, read every few seconds.
	private static void ReadStock(MsgVsStatus m)
	{
		if (Time.realtimeSinceStartup - stockAt >= 3f)
		{
			stockAt = Time.realtimeSinceStartup;
			int num = 0;
			int num2 = 0;
			try
			{
				EmporiumEntry instance = EmporiumEntry.Instance;
				HashSet<GameItem> hashSet = new HashSet<GameItem>();
				if ((Object)(object)instance != (Object)null && instance.trashInvElement != null)
				{
					List<GameItem> list = new List<GameItem>();
					GraphUtils.CollectAllChildrenType(instance.trashInvElement, list);
					hashSet.UnionWith(list);
				}
				foreach (GameItem item in ((Object)(object)instance != (Object)null) ? instance.GetAllOwnedItems() : new List<GameItem>())
				{
					if (item == null || hashSet.Contains(item) || Specs.Machine(item) || item.IsTag("IMPORTANT_TAG") || item.IsGameItemType("DOCUMENT"))
					{
						continue;
					}
					int num3 = (int)Math.Min(int.MaxValue, Math.Max(0L, item.GetCurrentValue(useRetailMarkup: false, withChild: false, includeEvents: true, forceMarkup: false, 0L)));
					if (ContrabandHelper.IsContraband(item))
					{
						num2 += num3;
					}
					else
					{
						num += num3;
					}
				}
			}
			catch (Exception ex)
			{
				if (Log.Allow("versus|stock", 30000L, out var skipped))
				{
					Log.Warn("versus: reading the stock threw" + Log.More(skipped) + ": " + ex.Message);
				}
			}
			stockValue = num;
			contrabandValue = num2;
		}
		m.stock = stockValue;
		m.contraband = contrabandValue;
	}

	private static string StartFile => runFolder + "/start.json";

	/// The shop's start at full value, fixed the first time it is read and kept in the run's folder.
	/// What the shop paid for the Joe Wild's network upgrades it holds, at their prices when bought.
	private static int Invested(PlayerStore ps)
	{
		long num = 0L;
		try
		{
			if (ps?.networkUpgrade != null)
			{
				foreach (NetworkUpgrade value in ps.networkUpgrade.Values)
				{
					if (value != null && value.IsUnlocked() && value.cost > 0)
					{
						num += value.cost;
					}
				}
			}
		}
		catch
		{
		}
		return (int)Math.Min(100000000L, num);
	}

	private static int StartValue(MsgVsStatus m)
	{
		if (startValue >= 0)
		{
			return startValue;
		}
		try
		{
			if (runFolder != null && File.Exists(StartFile))
			{
				startValue = ((int?)JObject.Parse(File.ReadAllText(StartFile))["start"]) ?? -1;
			}
		}
		catch
		{
		}
		if (startValue < 0)
		{
			startValue = Math.Max(0, m.cash + m.stock + m.contraband - m.debt);
			try
			{
				if (runFolder != null)
				{
					File.WriteAllText(StartFile, new JObject
					{
						["run"] = Rules?.run ?? "",
						["start"] = startValue,
						["cash"] = m.cash,
						["stock"] = m.stock,
						["contraband"] = m.contraband
					}.ToString());
				}
			}
			catch (Exception ex)
			{
				Log.Warn("versus: the start could not be kept: " + ex.Message);
			}
			Log.Info("versus: our start is " + startValue + " (cash " + m.cash + ", stock " + m.stock + ", contraband " + m.contraband + ")");
		}
		return startValue;
	}

	/// The buyout at the price of the lobby's day, the same for every shop on the same day.
	internal static int BuyPrice()
	{
		DifficultyRules rules = Difficulty.Rules;
		int num = 0;
		int num2 = Rules?.lobbyDay ?? 1;
		if (num2 > rules.propertyPriceIncreaseStartDay)
		{
			num = Math.Min(rules.propertyPriceIncreaseCap, (num2 - rules.propertyPriceIncreaseStartDay) * rules.propertyPriceIncreasePerDay);
		}
		return rules.propertyBasePrice + num;
	}

	internal static bool Buyout => Rules != null && Rules.mode != "days";

	private static int cashDay = -1;

	private static int dayStartCash;

	private static int pnlYesterday;

	/// Cash at the start of each game day, for the day's profit and the previous day's.
	private static void TrackDayCash(PlayerStore ps)
	{
		int day = Game.Day;
		if (day == cashDay)
		{
			return;
		}
		if (cashDay >= 0 && day == cashDay + 1)
		{
			pnlYesterday = ps.playerCash - dayStartCash;
		}
		else
		{
			pnlYesterday = 0;
		}
		cashDay = day;
		dayStartCash = ps.playerCash;
	}

	/// What the shop still owes: the game's own repayment schedule (weeks left times the weekly payment).
	internal static int Debt(PlayerStore ps)
	{
		if (ps == null || ps.mortgageWeekLeft <= 0 || ps.mortgageWeeklyPayment <= 0)
		{
			return 0;
		}
		return ps.mortgageWeekLeft * ps.mortgageWeeklyPayment;
	}

	private static string LocalState(PlayerStore ps)
	{
		try
		{
			GameOverUIManager instance = GameOverUIManager.Instance;
			if ((Object)(object)instance != (Object)null && (Object)(object)instance.uiPanel != (Object)null && instance.uiPanel.activeSelf)
			{
				return "over";
			}
		}
		catch
		{
		}
		if (NightAllowed || nightPending)
		{
			return "night";
		}
		switch ((int)ps.storeState)
		{
		case 1:
			return "open";
		case 2:
			return "morning";
		default:
			if (!AtHome(ps))
			{
				return "out";
			}
			return "closed";
		}
	}

	/// Before a night the timer started: the night's services down the game's list, each kept only while the cash
	/// left covers it, so the night never takes the shop below zero.
	private static void PayWhatCashCovers(PlayerStore ps)
	{
		if (ps?.storeService == null)
		{
			return;
		}
		try
		{
			StoreService.GetDebrisRemovalService()?.UpdateCost();
			StoreService.GetCurrentConverterService()?.UpdateCost();
			long cash = ps.playerCash;
			foreach (StoreService item in ps.storeService)
			{
				if (item != null && item.unlocked && item.isMandatory)
				{
					item.isUsing = true;
					cash -= item.cost;
				}
			}
			List<string> list = new List<string>();
			foreach (StoreService item2 in ps.storeService)
			{
				if (item2 == null || !item2.unlocked || item2.isMandatory || !item2.isUsing)
				{
					continue;
				}
				if (item2.IsOnCooldown())
				{
					item2.isUsing = false;
				}
				else if (item2.cost <= cash)
				{
					cash -= item2.cost;
				}
				else
				{
					item2.isUsing = false;
					list.Add(item2.displayName);
				}
			}
			if (list.Count > 0)
			{
				ServicesSkipped += list.Count;
				Log.Info("versus: the night's services skipped for want of cash: " + string.Join(", ", list));
				ProbablyTogether.UI.Notices.Show(Lang.Trf("Not enough credits tonight for {0}.", string.Join(", ", list)), "versus");
			}
		}
		catch (Exception ex)
		{
			Log.Warn("versus: checking the night's services threw: " + ex.Message);
		}
	}

	public static int ServicesSkipped;

	/// A day ended past the landlord left the calendar's days until rent below zero: back to the days until rent day.
	private static void RepairRentDays(PlayerStore ps)
	{
		if (ps != null && ps.dayUntilRent < 0)
		{
			int dayUntilRent = ps.dayUntilRent;
			ps.dayUntilRent = ps.GetRentDayCounter();
			RentRepaired++;
			Log.Info("versus: the days until rent were " + dayUntilRent + "; now " + ps.dayUntilRent);
		}
	}

	public static int RentRepaired;

	private static bool AtHome(PlayerStore ps)
	{
		if ((int)ps.playerLocation != 0)
		{
			return false;
		}
		return !DayNightOuting.IsOut;
	}

	internal static void SendStatus(bool force)
	{
		VersusBookings.Tick();
		MsgVsStatus msgVsStatus = ReadStatus();
		string text = Wire.Encode(KStatus, msgVsStatus, out var json) != null ? json : "";
		if (!force && text == lastStatus && Time.realtimeSinceStartup - statusAt < 10f)
		{
			return;
		}
		lastStatus = text;
		statusAt = Time.realtimeSinceStartup;
		ToHost(KStatus, msgVsStatus);
	}

	private static void ServerStatus(int player, MsgVsStatus m)
	{
		if (m == null || !rows.TryGetValue(player, out var value) || value.retired)
		{
			return;
		}
		VersusBookings.OnStatus(player, value.steam);
		string state = value.state;
		value.spec = m.spec ?? "";
		value.day = m.day;
		value.cash = m.cash;
		value.debt = Math.Max(0, m.debt);
		value.rep = m.rep ?? new Dictionary<string, int>();
		value.state = m.state ?? "";
		value.saveDay = m.saveDay;
		value.saveHash = m.saveHash ?? "";
		value.stock = Math.Max(0, m.stock);
		value.contraband = Math.Max(0, m.contraband);
		// The run's record of a shop's start stands; a copy that lost its own (a duplicated run) would count its whole shop.
		value.start = (value.start > 0) ? value.start : Math.Max(0, m.start);
		value.invested = Math.Max(0, m.invested);
		if (value.investedStart < 0)
		{
			value.investedStart = value.invested;
		}
		if (m.owned && !value.owned)
		{
			Log.Info("versus: " + value.name + " owns their shop outright (day " + m.day + ")");
			VersusMood.Buyout(value.name);
		}
		value.owned = m.owned;
		if (value.affordSeq == 0 && (value.owned || value.cash >= BuyPrice()))
		{
			value.affordSeq = rows.Values.Max((VsRow r) => r.affordSeq) + 1;
			Log.Info("versus: " + value.name + " has the cash for the buyout (shop " + value.affordSeq + " to get there)");
		}
		if (value.owned && value.property <= 0)
		{
			value.property = BuyPrice();
			Log.Info("versus: " + value.name + "'s property counts " + value.property + " toward their score");
		}
		value.perks = m.perks ?? new List<string>();
		value.pnlToday = m.pnlToday;
		value.pnlYesterday = m.pnlYesterday;
		value.show = m.show ?? new List<VsShowItem>();
		if (m.held != value.held)
		{
			Log.Info("versus: " + value.name + (m.held ? " has a customer the day cannot end on; the bedtime timer waits" : " can end the day again"));
		}
		value.held = m.held;
		if (value.state != "closed" && value.ready && !NightAllowed)
		{
			value.ready = false;
		}
		if (state != value.state)
		{
			Log.Info("versus: " + value.name + " is now " + value.state + " (day " + value.day + ", cash " + value.cash + ", debt " + value.debt + ")");
		}
		boardDirty = true;
	}

	private static MsgVsBoard BuildBoard()
	{
		return new MsgVsBoard
		{
			rules = Rules,
			rows = Ranked(rows.Values),
			secondsLeft = (bedDeadlineMs > 0) ? ((int)Math.Max(0L, (ForcedBedMs - BedMs + 999) / 1000)) : (-1),
			msLeft = (bedDeadlineMs > 0) ? ((int)Math.Min(int.MaxValue, Math.Max(0L, ForcedBedMs - BedMs))) : (-1),
			pace = BedPace
		};
	}

	internal static List<VsRow> Ranked(IEnumerable<VsRow> list)
	{
		bool buyout = Buyout;
		return list.OrderByDescending((VsRow r) => buyout && r.owned).ThenByDescending((VsRow r) => r.Worth).ThenBy((VsRow r) => (r.affordSeq > 0) ? r.affordSeq : int.MaxValue).ThenBy((VsRow r) => r.player).ToList();
	}

	private static void ApplyBoard(MsgVsBoard m)
	{
		if (m == null)
		{
			return;
		}
		if (m.rules != null && !Net.LinkServer)
		{
			Rules = m.rules;
		}
		board = m.rows ?? new List<VsRow>();
		boardSecondsLeft = m.secondsLeft;
		boardMsLeft = (m.secondsLeft >= 0) ? m.msLeft : (-1);
		boardAt = Time.realtimeSinceStartup;
		boardPace = Math.Max(1, m.pace);
		BoardsSeen++;
		VsRow vsRow = board.FirstOrDefault((VsRow r) => r.player == Net.LocalPlayer);
		if (vsRow != null && !vsRow.ready && localReady && !nightPending)
		{
			localReady = false;
		}
	}

	internal static string BoardLine()
	{
		List<string> list = new List<string>();
		int num = 1;
		foreach (VsRow item in board)
		{
			list.Add(num++ + ". " + item.name + " " + item.Worth + " (" + item.state + ", day " + item.day + ((item.ready ? ", ready" : "") + (item.owned ? ", owned" : "") + (item.InSync ? ", copy ok" : "")) + ")");
		}
		return string.Join("; ", list);
	}

	// ---- Bedtime

	/// The local player asks to go to bed, or takes it back.
	internal static void PressBed(bool on)
	{
		if (!Net.Versus || Ended)
		{
			return;
		}
		if (on)
		{
			PlayerStore store = Game.Store;
			string text = (store == null) ? "The shop is not up." : (((int)store.storeState != 0) ? "Close the shop first." : ((!AtHome(store)) ? "Come back from tonight's trip first." : null));
			if (text != null)
			{
				ProbablyTogether.UI.Notices.Show(Lang.Tr(text), "versus");
				return;
			}
		}
		if (localReady == on)
		{
			return;
		}
		localReady = on;
		SendStatus(force: true);
		ToHost(KBed, new MsgVsBed
		{
			ready = on
		});
		if (on)
		{
			ProbablyTogether.UI.Notices.Show(Lang.Tr("Ready for bed. The night starts when every shop is ready."), "versus");
		}
	}

	private static void ServerBed(int player, bool on)
	{
		if (Ended || !rows.TryGetValue(player, out var value) || value.ready == on)
		{
			return;
		}
		value.ready = on;
		if (on && bedDeadlineMs <= 0)
		{
			bedDeadlineMs = BedMs + (long)Rules.bedSeconds * 1000L;
		}
		if (!rows.Values.Any((VsRow r) => r.ready))
		{
			bedDeadlineMs = 0L;
		}
		Log.Info("versus: " + value.name + (on ? " is ready for bed" : " is not ready any more") + "; ready " + rows.Values.Count((VsRow r) => r.ready) + " of " + Awaited().Count);
		boardDirty = true;
		EvaluateBed();
	}

	/// The shops bedtime waits for: connected, with a shop up and the run not over for them.
	private static List<VsRow> Awaited()
	{
		return rows.Values.Where((VsRow r) => Server.ByPlayer.ContainsKey(r.player) && r.state != "starting" && r.state != "loading" && r.state != "over" && r.state != "offline" && !r.retired).ToList();
	}

	private static void EvaluateBed()
	{
		if (!Net.LinkServer || Ended || Rules == null)
		{
			return;
		}
		List<VsRow> list = Awaited();
		long ms = BedMs;
		long num = ((bedEvalMs > 0) ? Math.Max(0L, ms - bedEvalMs) : 0);
		bedEvalMs = ms;
		if (list.Count == 0)
		{
			return;
		}
		// While a shop has a customer the day cannot end on, the timer stops at a minute left until they are gone.
		if (bedDeadlineMs > 0 && ForcedBedMs - ms <= HeldMs && list.Any((VsRow r) => r.held))
		{
			bedDeadlineMs += num;
			dayStartMs += num;
		}
		bool flag = list.All((VsRow r) => r.ready);
		bool flag2 = bedDeadlineMs > 0 && ms >= ForcedBedMs;
		if (!flag && !flag2)
		{
			return;
		}
		int lobbyDay = Rules.lobbyDay;
		string text = flag ? ("every shop is ready (" + list.Count + ")") : ("the bedtime timer ran out (" + list.Count((VsRow r) => r.ready) + " of " + list.Count + " ready after " + Rules.bedSeconds + " s)");
		foreach (VsRow value in rows.Values)
		{
			value.ready = false;
		}
		bedDeadlineMs = 0L;
		dayStartMs = BedMs;
		bool flag3 = Buyout && rows.Values.Any((VsRow r) => r.owned);
		if (flag3 || lobbyDay >= Rules.days)
		{
			Rules.ended = true;
			WriteRun();
			Log.Info("versus: day " + lobbyDay + " of " + Rules.days + " is over (" + text + "): the run ends (" + (flag3 ? ("bought out: " + string.Join(", ", rows.Values.Where((VsRow r) => r.owned).Select((VsRow r) => r.name))) : "the last day") + "); " + BoardText(Ranked(rows.Values)));
			MsgVsBoard msgVsBoard = BuildBoard();
			msgVsBoard.timedOut = !flag;
			ToAll(KEnd, msgVsBoard);
			return;
		}
		Rules.lobbyDay = lobbyDay + 1;
		WriteRun();
		Log.Info("versus: bedtime of lobby day " + lobbyDay + ": " + text + "; every shop sleeps now");
		ToAll(KNight, new MsgVsNight
		{
			day = lobbyDay,
			timeout = !flag
		});
		boardDirty = true;
	}

	internal static string BoardText(List<VsRow> list)
	{
		return string.Join(", ", list.Select((VsRow r, int i) => i + 1 + ". " + r.name + " " + r.Worth));
	}

	private static void OnNight(MsgVsNight m)
	{
		if (m == null)
		{
			return;
		}
		localReady = false;
		nightPending = true;
		nightFromDay = Game.Day;
		NightLobbyDay = m.day;
		// The board with the new day may come after this; the day is known now.
		if (Rules != null && !Net.LinkServer && Rules.lobbyDay <= m.day)
		{
			Rules.lobbyDay = m.day + 1;
		}
		closeWaitUntil = -1f;
		BedtimeCues.NightCalled(m.timeout);
		Log.Info("versus: bedtime of lobby day " + m.day + (m.timeout ? " (the timer ran out)" : "") + ": our day " + nightFromDay + " ends");
		if (m.timeout)
		{
			ProbablyTogether.UI.Notices.Show(Lang.Tr("Bedtime: the timer ran out and the night starts."), "versus");
		}
	}

	/// Runs the night the host called, once the shop can sleep: an open shop is closed first, a trip comes home first.
	private static void NightTick()
	{
		if (!nightPending)
		{
			return;
		}
		PlayerStore store = Game.Store;
		if (store == null || !Game.ShopLoaded)
		{
			return;
		}
		if (LocalState(store) == "over" && !NightAllowed)
		{
			nightPending = false;
			return;
		}
		float realtimeSinceStartup = Time.realtimeSinceStartup;
		if ((int)store.storeState != 0)
		{
			if (closeWaitUntil < 0f)
			{
				closeWaitUntil = realtimeSinceStartup + 3f;
				NightsForced++;
				Log.Info("versus: the shop is still " + (((int)store.storeState == 1) ? "open" : "in its morning") + " at bedtime: the game closes it");
				List<string> waiting = VersusVisitors.Waiting(store);
				try
				{
					StoreShutterButton.Instance.EndAndClose();
				}
				catch (Exception ex)
				{
					Log.Error("versus: closing the shop threw: " + ex);
				}
				VersusVisitors.BookTomorrow(store, waiting);
			}
			return;
		}
		if (closeWaitUntil > 0f && realtimeSinceStartup < closeWaitUntil)
		{
			return;
		}
		if (!AtHome(store))
		{
			return;
		}
		EndOfDayUIManager instance = EndOfDayUIManager.Instance;
		if ((Object)(object)instance == (Object)null)
		{
			return;
		}
		nightPending = false;
		closeWaitUntil = -1f;
		VersusEffects.NightStarts();
		NightAllowed = true;
		PayWhatCashCovers(store);
		try
		{
			instance.OnEndDayButtonClick();
			NightsRun++;
		}
		catch (Exception ex2)
		{
			Log.Error("versus: the end-of-day button threw: " + ex2);
		}
		finally
		{
			NightAllowed = false;
		}
	}

	private static void OnEnd()
	{
		localReady = false;
		nightPending = false;
		// The run's own end screen takes the place of a stop-or-start-again question.
		AwaitingChoice = false;
		Log.Info("versus: the run is over: " + BoardText(board));
		ProbablyTogether.UI.VersusEndScreen.Pend();
	}

	// ---- Save copies

	/// The game wrote this copy's save (Versus.SavedPatch).
	internal static void OnSlotWritten(int slot, bool midday)
	{
		if (Net.Versus && slot >= 0)
		{
			savedSlot = slot;
			savedMidday = midday;
			saveDirty = true;
		}
	}

	private static void SaveTick()
	{
		if (!saveDirty || savedSlot < 0)
		{
			return;
		}
		saveDirty = false;
		string text = Paths.Under(SaveFiles.Slot(savedSlot));
		byte[] array;
		try
		{
			array = File.ReadAllBytes(text);
		}
		catch (Exception ex)
		{
			Log.Warn("versus: our save " + text + " could not be read for the host's copy: " + ex.Message);
			return;
		}
		string text2 = Hash(array);
		int day = Game.Day;
		bool midday = savedMidday;
		lastSaveHash = text2;
		lastSaveDay = day;
		if (Net.LinkHost)
		{
			StoreCopy(Net.LocalPlayer, day, text2, array, midday);
			SendStatus(force: true);
			return;
		}
		string text3 = Convert.ToBase64String(Gzip(array));
		int num = Math.Max(1, (text3.Length + PartChars - 1) / PartChars);
		for (int i = 0; i < num; i++)
		{
			int num2 = i * PartChars;
			ToHost(KSave, new MsgVsSave
			{
				day = day,
				hash = text2,
				part = i,
				parts = num,
				data = text3.Substring(num2, Math.Min(PartChars, text3.Length - num2)),
				midday = midday
			});
		}
		UploadsSent++;
		Log.Info("versus: our day " + day + (midday ? " mid-day" : "") + " save (" + array.Length / 1024 + " KB, " + text2.Substring(0, 12) + ") goes to the host in " + num + " part(s)");
		SendStatus(force: true);
	}

	private static void ServerSave(int player, MsgVsSave m)
	{
		if (m == null || m.parts < 1 || m.parts > 64 || m.part < 0 || m.part >= m.parts || string.IsNullOrEmpty(m.hash))
		{
			return;
		}
		if (!uploads.TryGetValue(player, out var value) || value.Hash != m.hash || value.Parts.Length != m.parts)
		{
			value = new Upload
			{
				Day = m.day,
				Hash = m.hash,
				Parts = new string[m.parts],
				Midday = m.midday
			};
			uploads[player] = value;
		}
		if (value.Parts[m.part] == null)
		{
			value.Parts[m.part] = m.data ?? "";
			value.Got++;
		}
		if (value.Got < value.Parts.Length)
		{
			return;
		}
		uploads.Remove(player);
		byte[] array;
		try
		{
			array = Gunzip(Convert.FromBase64String(string.Concat(value.Parts)));
		}
		catch (Exception ex)
		{
			CopiesRefused++;
			Log.Warn("versus: " + Net.PlayerName(player) + "'s save did not unpack: " + ex.Message);
			ToPlayer(player, KSaved, new MsgVsSaved
			{
				day = value.Day,
				hash = value.Hash,
				ok = false,
				why = "unreadable"
			});
			return;
		}
		string text = Hash(array);
		if (text != value.Hash)
		{
			CopiesRefused++;
			Log.Warn("versus: " + Net.PlayerName(player) + "'s save arrived as " + text.Substring(0, 12) + ", not the " + value.Hash.Substring(0, Math.Min(12, value.Hash.Length)) + " they sent: not kept");
			ToPlayer(player, KSaved, new MsgVsSaved
			{
				day = value.Day,
				hash = value.Hash,
				ok = false,
				why = "hash mismatch"
			});
			return;
		}
		StoreCopy(player, value.Day, text, array, value.Midday);
	}

	private static void StoreCopy(int player, int day, string hash, byte[] bytes, bool midday)
	{
		if (!rows.TryGetValue(player, out var value))
		{
			return;
		}
		string text = CopyFolder(value);
		try
		{
			System.IO.Directory.CreateDirectory(text);
			File.WriteAllBytes(text + "/save.es3", bytes);
			JObject jObject = new JObject
			{
				["player"] = value.name,
				["steam"] = value.steam.ToString(CultureInfo.InvariantCulture),
				["day"] = day,
				["hash"] = hash,
				["bytes"] = bytes.Length,
				["at"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
				["midday"] = midday
			};
			File.WriteAllText(text + "/copy.json", jObject.ToString());
			WriteRun();
			// The lobby day's entry keeps the morning's copy; a mid-day save is only the shop's latest copy.
			if (midday)
			{
				MiddayCopies++;
			}
			else
			{
				VersusDays.CopyStored(runFolder, CopyDir(value), bytes, jObject.ToString(), Net.LinkHost && player == Net.LocalPlayer);
			}
		}
		catch (Exception ex)
		{
			CopiesRefused++;
			Log.Error("versus: the copy of " + value.name + "'s save could not be written: " + ex.Message);
			ToPlayer(player, KSaved, new MsgVsSaved
			{
				day = day,
				hash = hash,
				ok = false,
				why = "the host could not write it"
			});
			return;
		}
		value.copyDay = day;
		value.copyHash = hash;
		CopiesStored++;
		boardDirty = true;
		Log.Info("versus: copy of " + value.name + "'s day " + day + (midday ? " mid-day" : "") + " save kept (" + bytes.Length / 1024 + " KB, " + hash.Substring(0, 12) + ")");
		ToPlayer(player, KSaved, new MsgVsSaved
		{
			day = day,
			hash = hash,
			ok = true
		});
	}

	private static void OnSaved(MsgVsSaved m)
	{
		if (m != null)
		{
			LastSavedWhy = (m.ok ? "ok" : m.why);
			if (m.ok)
			{
				SavesConfirmed++;
			}
			else
			{
				Log.Warn("versus: the host did not keep our day " + m.day + " save: " + m.why + "; it is sent again");
				if (m.hash == lastSaveHash)
				{
					saveDirty = true;
				}
			}
		}
	}

	private static string CopyFolder(VsRow r)
	{
		return runFolder + "/players/" + CopyDir(r);
	}

	internal static string CopyDir(VsRow r)
	{
		return (r.steam != 0L) ? r.steam.ToString(CultureInfo.InvariantCulture) : ("player" + r.player);
	}

	private static void ReadCopyRecord(VsRow r)
	{
		try
		{
			string path = CopyFolder(r) + "/copy.json";
			if (File.Exists(path))
			{
				JObject jObject = JObject.Parse(File.ReadAllText(path));
				r.copyDay = ((int?)jObject["day"]) ?? 0;
				r.copyHash = ((string)jObject["hash"]) ?? "";
			}
		}
		catch
		{
		}
	}

	/// The run's record changed (a hire): written to run.json.
	internal static void RunChanged()
	{
		WriteRun();
	}

	private static void WriteRun()
	{
		if (!Net.LinkServer || runFolder == null)
		{
			return;
		}
		try
		{
			JObject jObject = JObject.FromObject(Rules, Wire.Serializer);
			jObject["hires"] = VersusFixer.HiresRecord();
			jObject["players"] = JArray.FromObject(Ranked(rows.Values).Select((VsRow r) => new { r.player, r.name, steam = r.steam.ToString(CultureInfo.InvariantCulture), r.spec, r.day, r.cash, r.debt, r.stock, r.contraband, r.start, r.property, r.invested, r.investedStart, r.owned, r.retired, r.resets, r.affordSeq, worth = r.Worth, r.state, r.perks }), Wire.Serializer);
			File.WriteAllText(runFolder + "/run.json", jObject.ToString());
		}
		catch (Exception ex)
		{
			Log.Warn("versus: run.json could not be written: " + ex.Message);
		}
	}

	internal static string Hash(byte[] bytes)
	{
		using SHA256 sHA = SHA256.Create();
		return BitConverter.ToString(sHA.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
	}

	private static byte[] Gzip(byte[] bytes)
	{
		using MemoryStream memoryStream = new MemoryStream();
		using (GZipStream gZipStream = new GZipStream(memoryStream, System.IO.Compression.CompressionLevel.Optimal))
		{
			gZipStream.Write(bytes, 0, bytes.Length);
		}
		return memoryStream.ToArray();
	}

	private static byte[] Gunzip(byte[] bytes)
	{
		using MemoryStream stream = new MemoryStream(bytes);
		using GZipStream gZipStream = new GZipStream(stream, CompressionMode.Decompress);
		using MemoryStream memoryStream = new MemoryStream();
		gZipStream.CopyTo(memoryStream);
		return memoryStream.ToArray();
	}

	// ---- Tick

	/// Core.Tick, while in a versus session.
	internal static void Tick()
	{
		try
		{
			if (autoScenario != null && autoNow && !Held && ProbablyTogether.UI.Ui.AtMenu && (Object)(object)NewGameData.Instance != (Object)null)
			{
				autoNow = false;
				menuSince = -1f;
				AutoStart();
			}
			if (autoScenario != null && !Held && ProbablyTogether.UI.Ui.AtMenu && (Object)(object)NewGameData.Instance != (Object)null)
			{
				// The menu's own jobs (the bot runner among them) start after 2 s on the menu.
				if (menuSince < 0f)
				{
					menuSince = Time.realtimeSinceStartup;
				}
				else if (Time.realtimeSinceStartup - menuSince > 3f)
				{
					menuSince = -1f;
					AutoStart();
				}
			}
			if (continueSlot >= 0 && !Held && ProbablyTogether.UI.Ui.AtMenu && (Object)(object)NewGameData.Instance != (Object)null)
			{
				// Counted from when the menu came up: a join from a settled menu loads at once.
				if (menuSince < 0f)
				{
					menuSince = Time.realtimeSinceStartup - Core.MenuUpFor;
				}
				else if (Time.realtimeSinceStartup - menuSince > 3f)
				{
					menuSince = -1f;
					int num0 = continueSlot;
					continueSlot = -1;
					LoadSave(num0);
				}
			}
			PickTick();
			RunEndTick();
			if (!shopUp && loadStarted && Game.ShopLoaded)
			{
				shopUp = true;
				Log.Info("versus: our own shop is up (" + Game.Store.startType.ToString() + ", day " + Game.Day + ", cash " + Game.Store.playerCash + ", slot " + Game.Store.saveSlotId + ")");
				RepairRentDays(Game.Store);
				VersusFixer.LoadJobs();
				VersusEffects.LoadWaiting();
				VersusEffects.LoadReplacements();
				VersusEffects.CheckLoad();
				VersusFixerPhone.Ensure();
				SendStatus(force: true);
				if (Game.Store.saveSlotId >= 0 && File.Exists(Paths.Under(SaveFiles.Slot(Game.Store.saveSlotId))))
				{
					OnSlotWritten(Game.Store.saveSlotId, (int)Game.Store.storeState != 2);
				}
			}
			if (shopUp)
			{
				NightTick();
				SaveTick();
				if (Time.realtimeSinceStartup - statusAt >= 1f)
				{
					SendStatus(force: false);
				}
			}
			if (Net.LinkServer)
			{
				EvaluateBed();
				if (boardDirty && Time.realtimeSinceStartup - boardSentAt >= 0.5f)
				{
					boardDirty = false;
					boardSentAt = Time.realtimeSinceStartup;
					ToAll(KBoard, BuildBoard());
				}
				else if (bedDeadlineMs > 0 && Time.realtimeSinceStartup - boardSentAt >= 5f)
				{
					boardDirty = true;
				}
			}
		}
		catch (Exception ex)
		{
			if (Log.Allow("versus|tick", 10000L, out var skipped))
			{
				Log.Error("versus: tick threw" + Log.More(skipped) + ": " + ex);
			}
		}
	}

	/// A joiner who closes the game's new-game screens leaves the run.
	private static void PickTick()
	{
		if (!picking || loadStarted)
		{
			return;
		}
		if (!ProbablyTogether.UI.Ui.AtMenu)
		{
			return;
		}
		if (NewGameScreenOpen)
		{
			pickIdleSince = -1f;
			return;
		}
		if (pickIdleSince < 0f)
		{
			pickIdleSince = Time.realtimeSinceStartup;
		}
		else if (Time.realtimeSinceStartup - pickIdleSince > 1.5f)
		{
			Log.Info("versus: the new-game screens were closed before the shop started");
			Leave("closed the new-game screens");
		}
	}

	private static bool NewGameScreenOpen
	{
		get
		{
			try
			{
				CustomUIManager instance = CustomUIManager.Instance;
				if ((Object)(object)instance == (Object)null)
				{
					return false;
				}
				foreach (string item in new string[3] { "new_game_specialization", "new_game_perks", "new_game_difficulty" })
				{
					CustomUIWindow window = instance.GetWindow(item);
					if (window != null && window.IsAlive)
					{
						return true;
					}
				}
			}
			catch
			{
			}
			return false;
		}
	}

	/// Every frame: back on the menu after playing a versus shop, the folders go back.
	[SystemTick]
	private static void MenuTick()
	{
		if (foldersSet && ProbablyTogether.UI.Ui.AtMenu && (shopUp || !Net.Versus))
		{
			if (Net.Versus)
			{
				Leave("back on the menu");
			}
			RestoreFolders();
			Reset();
			Rules = null;
			RandomStarts.ForceTrade = false;
			RandomStarts.ForcePerks = false;
		}
	}
}
