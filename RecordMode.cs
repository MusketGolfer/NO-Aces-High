using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NuclearOption.Networking;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Developer tool: puts an ace in staged dogfights and films them, with nobody at the controls. Dormant unless the
/// game is started with -noahRecord, e.g.
///   NuclearOption.exe -autoHost -mission "Free Flight" -socket Offline -state SinglePlayer -noahRecord
///     [-noahOut &lt;folder&gt;] [-noahAircraft Revoker] [-noahBandit &lt;name&gt;] [-noahOnly &lt;scenario&gt;]
/// Each scenario spawns a tier 3 ace and an ordinary hostile AI fighter placed to provoke one manoeuvre (a tailgater,
/// a chaser, a crossing target, a missile shot from behind or head-on). The ace's own triggers decide what to fly;
/// nothing is forced. A two-shot camera frames the ace with the bandit (or the missile once it is close), frames are
/// saved on a fixed 30 fps game clock, and record-log.txt gets a second-by-second account: separation, who is behind
/// whom, missiles fired and whether they missed. The game quits when it has finished.
/// </summary>
internal static class RecordMode
{
    private const int Fps = 30;

    /// <summary>-noahNoVideo: run and log the scenarios without saving frames (airframe sweeps).</summary>
    private static bool NoVideo => _noVideoForced || Environment.GetCommandLineArgs().Any(a => a.Equals("-noahNoVideo", StringComparison.OrdinalIgnoreCase));
    private static bool _noVideoForced;
    private static float _lastFrameReal; // set when the disk fills, so the run carries on and logs instead of dying

    internal static bool Requested => Environment.GetCommandLineArgs().Any(a => a.Equals("-noahRecord", StringComparison.OrdinalIgnoreCase));

    private static string Arg(string name, string fallback)
    {
        var args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return fallback;
    }

    private sealed class Scenario
    {
        public string Name;
        public float AceSpeed;
        public Vector3 BanditOffset;   // in the ace's frame: x right, y up, z forward (metres)
        public float BanditYaw;        // bandit heading relative to the ace's, degrees
        public float BanditSpeed;
        public float Seconds;
        public string Expect;
        public int Aces = 1;
        public int Tier = 3;
        public bool BanditNearWingman;
        public int BanditWingmen;       // plain AI wingmen flying with the bandit (wingman split tests)
        public float Fuel = -1f;       // set the aces' fuel share at the start (retreat tests)
        public bool EmptyWeapons;      // empty every weapon station at the start (winchester test)
        public bool BanditGunsOnly;    // the bandit keeps only its guns: a pure gun chase, no missile defence muddying it
        public Vector2? At;            // start at this map position (global x, z) instead of the usual spread
        public Vector3? Heading;       // the ace's starting heading (world), instead of toward the spawn side's base
        public float AltitudeAgl;      // start this high above the ground below (0: the usual 3,000 m)
        public float ForceKulbitWithin; // staged: the ace flies Staged when the bandit closes inside this range (metres)
        public Manoeuvre Staged = Manoeuvre.Kulbit;
        public bool BanditNoFlares;     // staged: the bandit carries no flares, so the shot lands
        public bool OverSea;            // start over open sea (the first patch of sea found), AltitudeAgl above the water
        public float KillBanditAfter;   // remove the bandit this many seconds in: what do the aces do with nothing left to fight?
        public string Mission;          // a ground mission (cas, strike): builds a defended target area at GroundAt
        public string MemberRoles;      // comma-separated roles for the members (blank entries: decided by the plan)
        public Vector2 GroundAt = new(8000f, 28000f);
        public string TestBed = "defended";
        public bool Support;            // a friendly ace flight (the bandit's side) launched against the aces at the start // defended (SAM, AA, armour), fleet (ships at sea), convoy (vehicles on the move)
    }

    private static readonly Scenario[] Scenarios =
    {
        new() { Name = "Cobra-tailgater", AceSpeed = 125f, BanditOffset = new Vector3(0f, 0f, -700f), BanditYaw = 0f, BanditSpeed = 220f, Seconds = 26f,
                Expect = "Cobra as the bandit overruns, then a snap onto it" },
        new() { Name = "Herbst-chaser", AceSpeed = 140f, BanditOffset = new Vector3(150f, 0f, -3500f), BanditYaw = 0f, BanditSpeed = 175f, Seconds = 26f,
                Expect = "Herbst, nose round onto the chaser" },
        new() { Name = "Kulbit-crosser", AceSpeed = 170f, BanditOffset = new Vector3(4000f, 0f, 2500f), BanditYaw = -90f, BanditSpeed = 200f, Seconds = 24f,
                Expect = "Kulbit snap onto the crossing bandit and a missile shot" },
        new() { Name = "Missile-from-behind", AceSpeed = 200f, BanditOffset = new Vector3(0f, 200f, -7000f), BanditYaw = 0f, BanditSpeed = 260f, Seconds = 34f,
                Expect = "the bandit fires; defensive Cobra and flares, missile overshoots" },
        new() { Name = "Missile-head-on", AceSpeed = 200f, BanditOffset = new Vector3(300f, 0f, 14000f), BanditYaw = 180f, BanditSpeed = 230f, Seconds = 34f,
                Expect = "the bandit fires; post-stall break and flares, missile misses" },
        new() { Name = "Bell-pursuer", AceSpeed = 210f, BanditOffset = new Vector3(0f, -300f, -3000f), BanditYaw = 0f, BanditSpeed = 235f, Seconds = 32f,
                Expect = "Kvochur's Bell: zoom, hang, fall onto the pursuer below and shoot" },
        new() { Name = "YawBell-tailsitter-right", AceSpeed = 160f, BanditOffset = new Vector3(60f, 20f, -600f), BanditYaw = 0f, BanditSpeed = 165f, Seconds = 26f,
                Expect = "yaw-roll bell to the right: pitch and yaw, roll at the stall horn, come round behind the bandit" },
        new() { Name = "YawBell-tailsitter-left", AceSpeed = 160f, BanditOffset = new Vector3(-60f, 20f, -600f), BanditYaw = 0f, BanditSpeed = 165f, Seconds = 26f,
                Expect = "yaw-roll bell to the left" },
        new() { Name = "Merge-head-on", AceSpeed = 220f, BanditOffset = new Vector3(150f, 0f, 6000f), BanditYaw = 180f, BanditSpeed = 220f, Seconds = 40f,
                Expect = "head-on merge, then a turning fight: the ace should win it" },
        new() { Name = "Team-cover", Aces = 2, BanditNearWingman = true, AceSpeed = 200f, BanditOffset = new Vector3(0f, 0f, -700f), BanditYaw = 0f, BanditSpeed = 215f, Seconds = 32f,
                Expect = "the lead comes round onto the bandit sitting on the wingman (cover call)" },
        new() { Name = "Team-pincer", Aces = 2, AceSpeed = 210f, BanditOffset = new Vector3(0f, 0f, 7000f), BanditYaw = 180f, BanditSpeed = 210f, Seconds = 40f,
                Expect = "two aces split to the flanks of a head-on bandit and squeeze it" },
        new() { Name = "Formation-ingress", Aces = 4, AceSpeed = 220f, BanditOffset = new Vector3(0f, 0f, 40000f), BanditYaw = 180f, BanditSpeed = 200f, Seconds = 45f,
                Expect = "a tight four-ship holding slots inside ~70 m, running dark while its side tracks the bandit, breaking to engage at 25 km" },
        new() { Name = "Formation-break", Aces = 4, AceSpeed = 230f, BanditOffset = new Vector3(400f, 300f, 27000f), BanditYaw = 180f, BanditSpeed = 260f, Seconds = 50f,
                Expect = "a four-ship breaks formation into a fight without any two aces coming close" },
        new() { Name = "Bingo-retreat", AceSpeed = 230f, BanditOffset = new Vector3(0f, 0f, -3000f), BanditYaw = 0f, BanditSpeed = 260f, Seconds = 30f, Fuel = 0.1f,
                Expect = "bingo call and a run for the edge, with a radar missile over the shoulder at the chaser" },
        new() { Name = "Terrain-mask", At = new Vector2(8000f, 23000f), Heading = Vector3.forward, AltitudeAgl = 300f, AceSpeed = 230f,
                BanditOffset = new Vector3(0f, 1500f, -9000f), BanditYaw = 0f, BanditSpeed = 260f, Seconds = 50f,
                Expect = "low in the mountains with a missile-armed bandit high behind: the ace should keep ridges between them (terrain masking)" },
        new() { Name = "Valley-chase", At = new Vector2(8000f, 24000f), Heading = Vector3.forward, AltitudeAgl = 250f, AceSpeed = 230f,
                BanditOffset = new Vector3(0f, 20f, -1200f), BanditYaw = 0f, BanditSpeed = 250f, Seconds = 45f, BanditGunsOnly = true,
                Expect = "a gun-armed bandit close behind, low in the mountains: valley running, the ridge bait (tier 3), jinks" },
        new() { Name = "Six-1500", AceSpeed = 230f, BanditOffset = new Vector3(0f, 0f, -1500f), BanditYaw = 0f, BanditSpeed = 250f, Seconds = 40f, BanditGunsOnly = true,
                Expect = "a gun-armed bandit 1.5 km behind: the ace should spoil the gun solution (break, jink or reverse) rather than fly straight" },
        new() { Name = "Six-2500", AceSpeed = 230f, BanditOffset = new Vector3(0f, 0f, -2500f), BanditYaw = 0f, BanditSpeed = 260f, Seconds = 40f, BanditGunsOnly = true,
                Expect = "a gun-armed bandit 2.5 km behind and closing: the ace should not let it settle into a firing solution" },
        new() { Name = "Sea-dive", OverSea = true, AltitudeAgl = 1500f, AceSpeed = 390f, BanditOffset = new Vector3(0f, -1430f, 2500f), BanditYaw = 0f,
                BanditSpeed = 200f, Seconds = 30f, BanditGunsOnly = true,
                Expect = "fast and high over the sea with a bandit skimming the water just ahead: the ace dives on it and must pull out, not fly into the sea" },
        new() { Name = "Wingman-split", Aces = 4, AceSpeed = 230f, BanditOffset = new Vector3(0f, 0f, 22000f), BanditYaw = 180f, BanditSpeed = 230f,
                BanditWingmen = 2, Seconds = 90f,
                Expect = "a four-ship against a bandit with two wingmen: after the break, one ace splits off after a bandit wingman (split call) and comes back later" },
        new() { Name = "Target-gone", Aces = 2, AceSpeed = 230f, BanditOffset = new Vector3(0f, 0f, 8000f), BanditYaw = 180f, BanditSpeed = 230f, Seconds = 45f,
                KillBanditAfter = 4f,
                Expect = "the bandit vanishes 4 s in; after the game's 15 s with no target the aces leave for the edge instead of trying to land and ejecting" },
        new() { Name = "Strike-package", Aces = 4, Mission = "strike", At = new Vector2(8000f, 6000f), Heading = Vector3.forward, AltitudeAgl = 3000f, AceSpeed = 230f,
                BanditOffset = new Vector3(0f, 1500f, 30000f), BanditYaw = 180f, BanditSpeed = 230f, Seconds = 150f,
                Expect = "a four-ship strike package: radar hunter on the SAM first, attackers on the target area, an escort turning on the bandit" },
        new() { Name = "CAS-run", Aces = 2, Mission = "cas", At = new Vector2(8000f, 6000f), Heading = Vector3.forward, AltitudeAgl = 2000f, AceSpeed = 220f,
                BanditOffset = new Vector3(0f, 4000f, 60000f), BanditYaw = 180f, BanditSpeed = 200f, Seconds = 150f,
                Expect = "two aces on close air support: the armour fighting their own troops and the guns first" },
        new() { Name = "SEAD-lead", Aces = 1, Mission = "strike", MemberRoles = "sead", At = new Vector2(8000f, 6000f), Heading = Vector3.forward, AltitudeAgl = 3500f, AceSpeed = 230f,
                BanditOffset = new Vector3(0f, 4000f, 60000f), BanditYaw = 180f, BanditSpeed = 200f, Seconds = 120f,
                Expect = "one radar hunter: anti-radiation shots at the SAM from stand-off range" },
        new() { Name = "Fleet-strike", Aces = 4, Mission = "strike", TestBed = "fleet", AltitudeAgl = 3000f, AceSpeed = 230f,
                BanditOffset = new Vector3(0f, 4000f, 60000f), BanditYaw = 180f, BanditSpeed = 200f, Seconds = 150f,
                Expect = "a strike on a fleet: anti-ship weapons on the warship from outside its air defences, radar hunters on its radar" },
        new() { Name = "Convoy-CAS", Aces = 2, Mission = "cas", TestBed = "convoy", At = new Vector2(8000f, 6000f), Heading = Vector3.forward, AltitudeAgl = 2000f, AceSpeed = 220f,
                BanditOffset = new Vector3(0f, 4000f, 60000f), BanditYaw = 180f, BanditSpeed = 200f, Seconds = 150f,
                Expect = "close air support on a convoy on the move: the gun AA first, then the trucks" },
        new() { Name = "Squadron-duel", Aces = 2, Support = true, AceSpeed = 230f, BanditOffset = new Vector3(0f, 0f, 30000f), BanditYaw = 180f, BanditSpeed = 230f,
                Seconds = 120f, Expect = "a friendly support flight (matched size and tier) arrives and fights the hostile aces squadron against squadron" },
        new() { Name = "Helo-CAS", Aces = 2, Mission = "cas", TestBed = "convoy", At = new Vector2(8000f, 20000f), Heading = Vector3.forward, AltitudeAgl = 150f, AceSpeed = 55f,
                BanditOffset = new Vector3(0f, 4000f, 60000f), BanditYaw = 180f, BanditSpeed = 200f, Seconds = 150f,
                Expect = "two helicopter aces on close air support: low, popping up on the convoy, the gun AA first" },
        new() { Name = "Winchester-retreat", AceSpeed = 230f, BanditOffset = new Vector3(0f, 0f, -2500f), BanditYaw = 0f, BanditSpeed = 250f, Seconds = 15f, EmptyWeapons = true,
                Expect = "winchester call and a run for the edge" },
        // Staged for film: a Revoker closing on the ace's tail low over the ground; the ace Kulbits as it closes, the
        // bandit overshoots a dozen metres off, and the ace shoots it as the nose comes round.
        new() { Name = "Parthian-kulbit-deck", AceSpeed = 150f, BanditOffset = new Vector3(3f, 9f, -300f), BanditYaw = 0f, BanditSpeed = 262f, Seconds = 18f,
            AltitudeAgl = 820f, ForceKulbitWithin = 190f, Expect = "Kulbit as the bandit closes, an overshoot close by, and a shot at it mid-manoeuvre" },
        // The wider version: the bandit is still a few hundred metres back when the aces nose comes round, so a missile
        // can arm and hit while the ace is still in the flip.
        new() { Name = "Parthian-kulbit-wide", AceSpeed = 112f, BanditOffset = new Vector3(4f, 12f, -1100f), BanditYaw = 0f, BanditSpeed = 250f, Seconds = 16f,
            AltitudeAgl = 820f, ForceKulbitWithin = 750f, BanditNoFlares = true, Expect = "Kulbit with the bandit 750 m back, and a missile into it as the nose comes round" },
        new() { Name = "Parthian-bell-deck", AceSpeed = 150f, BanditOffset = new Vector3(3f, 9f, -300f), BanditYaw = 0f, BanditSpeed = 262f, Seconds = 18f,
            AltitudeAgl = 820f, ForceKulbitWithin = 190f, Staged = Manoeuvre.Bell, Expect = "Bell as the bandit closes, an overshoot close by, and a shot at it as the nose falls" },
        new() { Name = "Tier1-merge", Tier = 1, AceSpeed = 220f, BanditOffset = new Vector3(150f, 0f, 6000f), BanditYaw = 180f, BanditSpeed = 220f, Seconds = 40f,
                Expect = "a tier 1 ace hunts too, but softer and less accurately" },
    };

    private static readonly TwoShotCamera Camera = new();
    private static Aircraft _ace, _bandit;
    private static Unit _missile;

    internal static void Start(MonoBehaviour host)
    {
        Plugin.Log.LogInfo("Record mode: waiting for a single player mission.");
        host.StartCoroutine(Run());
    }

    private static IEnumerator Run()
    {
        string outDir = Arg("-noahOut", Path.Combine(BepInEx.Paths.GameRootPath, "NOAcesHigh-recordings"));
        string aceName = Arg("-noahAircraft", "Revoker");
        string banditName = Arg("-noahBandit", aceName);
        string only = Arg("-noahOnly", "");
        int repeats = int.TryParse(Arg("-noahRepeat", "1"), out var r) ? Mathf.Clamp(r, 1, 10) : 1;
        Directory.CreateDirectory(outDir);
        Log(outDir, $"start {DateTime.Now:O}");

        while (!(GameManager.gameState == GameState.SinglePlayer && Session.InMission))
            yield return new WaitForSecondsRealtime(1f);
        Log(outDir, "mission loaded");
        yield return new WaitForSecondsRealtime(8f);

        // -noahAircraft may list several airframes ("Shrike,Ifrit,Agni"): the scenarios run once for each, the bandit
        // flying the same jet unless -noahBandit names one.
        var aceList = aceName.Split(',').Select(n => n.Trim()).Where(n => n.Length > 0).ToList();
        bool banditGiven = Environment.GetCommandLineArgs().Any(x => x.Equals("-noahBandit", StringComparison.OrdinalIgnoreCase));
        var aceFrame = FindAirframe(aceList.FirstOrDefault() ?? aceName);
        var banditFrame = banditGiven ? FindAirframe(banditName) ?? aceFrame : aceFrame;
        if (aceFrame == null)
        {
            Log(outDir, $"no airframe matching '{aceName}'; quitting");
            Application.Quit();
            yield break;
        }
        Log(outDir, $"ace airframe {aceFrame.unitName} ({AirframeChecklist.Key(aceFrame)}), vectoring={AirframeChecklist.HasThrustVectoring(aceFrame)}; " +
                    $"bandit {banditFrame.unitName}");

        FactionHQ banditHQ = Factions.HQFor(Side.BDF) ?? FactionRegistry.GetAllHQs().FirstOrDefault(h => h != null);
        if (Environment.GetCommandLineArgs().Any(a => a.Equals("-noahSurvey", StringComparison.OrdinalIgnoreCase)))
        {
            yield return FlightTest.Survey(outDir, line => Log(outDir, line), only);
            Log(outDir, $"finished {DateTime.Now:O}");
            File.WriteAllText(Path.Combine(outDir, "ALL-DONE.txt"), DateTime.Now.ToString("O"));
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit();
            yield break;
        }
        if (Environment.GetCommandLineArgs().Any(a => a.Equals("-noahLiveryLab", StringComparison.OrdinalIgnoreCase)))
        {
            yield return LiveryLab.Run(line => Log(outDir, line), outDir, aceName);
            Log(outDir, $"finished {DateTime.Now:O}");
            File.WriteAllText(Path.Combine(outDir, "ALL-DONE.txt"), DateTime.Now.ToString("O"));
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit();
            yield break;
        }
        if (Environment.GetCommandLineArgs().Any(a => a.Equals("-noahAirframes", StringComparison.OrdinalIgnoreCase)))
        {
            DumpAirframes(line => Log(outDir, line));
            Log(outDir, $"finished {DateTime.Now:O}");
            File.WriteAllText(Path.Combine(outDir, "ALL-DONE.txt"), DateTime.Now.ToString("O"));
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit();
            yield break;
        }
        if (Environment.GetCommandLineArgs().Any(a => a.Equals("-noahLiveryFlight", StringComparison.OrdinalIgnoreCase)))
        {
            var argv = Environment.GetCommandLineArgs();
            yield return LiveryProbe.Flight(line => Log(outDir, line), outDir, argv[Array.IndexOf(argv, "-noahLiveryFlight") + 1], banditHQ);
            Log(outDir, $"finished {DateTime.Now:O}");
            File.WriteAllText(Path.Combine(outDir, "ALL-DONE.txt"), DateTime.Now.ToString("O"));
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit();
            yield break;
        }
        if (Environment.GetCommandLineArgs().Any(a => a.Equals("-noahEmblems", StringComparison.OrdinalIgnoreCase)))
        {
            try { Emblem.WriteGallery(Path.Combine(outDir, "emblems.png")); Log(outDir, "emblem gallery written"); }
            catch (Exception ex) { Log(outDir, "emblem gallery failed: " + ex); }
            File.WriteAllText(Path.Combine(outDir, "ALL-DONE.txt"), DateTime.Now.ToString("O"));
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit();
            yield break;
        }
        if (Environment.GetCommandLineArgs().Any(a => a.Equals("-noahTerrainScan", StringComparison.OrdinalIgnoreCase)))
        {
            TerrainScan(outDir);
            Log(outDir, $"finished {DateTime.Now:O}");
            File.WriteAllText(Path.Combine(outDir, "ALL-DONE.txt"), DateTime.Now.ToString("O"));
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit();
            yield break;
        }
        if (Environment.GetCommandLineArgs().Any(a => a.Equals("-noahRivals", StringComparison.OrdinalIgnoreCase)))
        {
            yield return RivalsTest(aceFrame, outDir);
            Log(outDir, $"finished {DateTime.Now:O}");
            File.WriteAllText(Path.Combine(outDir, "ALL-DONE.txt"), DateTime.Now.ToString("O"));
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit();
            yield break;
        }
        if (Environment.GetCommandLineArgs().Any(a => a.Equals("-noahSpawnModes", StringComparison.OrdinalIgnoreCase)))
        {
            yield return SpawnModesTest(aceFrame, outDir);
            Log(outDir, $"finished {DateTime.Now:O}");
            File.WriteAllText(Path.Combine(outDir, "ALL-DONE.txt"), DateTime.Now.ToString("O"));
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit();
            yield break;
        }
        foreach (var (flag, test) in new (string, Func<IEnumerator>)[] { ("-noahLowEntry", () => LowEntryTest(aceList, outDir)),
                     ("-noahLiveryIntro", () => LiveryIntroTest(aceFrame, outDir)), ("-noahLowShots", () => LowShotsTest(aceFrame, outDir)), ("-noahRolls", () => RollsTest(aceFrame, outDir)), ("-noahStealth", () => StealthTest(aceFrame, outDir)), ("-noahDuel", () => DuelTest(aceFrame, outDir)), ("-noahConvoy", () => ConvoyTest(aceFrame, outDir)) })
        {
            if (!Environment.GetCommandLineArgs().Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase))) continue;
            yield return test();
            Log(outDir, $"finished {DateTime.Now:O}");
            File.WriteAllText(Path.Combine(outDir, "ALL-DONE.txt"), DateTime.Now.ToString("O"));
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit();
            yield break;
        }
        if (Environment.GetCommandLineArgs().Any(a => a.Equals("-noahHud", StringComparison.OrdinalIgnoreCase)))
        {
            yield return HudDemo(aceFrame, banditHQ, outDir);
            Log(outDir, $"finished {DateTime.Now:O}");
            File.WriteAllText(Path.Combine(outDir, "ALL-DONE.txt"), DateTime.Now.ToString("O"));
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit();
            yield break;
        }
        int index = 0;
        foreach (var frameName in aceList)
        {
            var thisAce = FindAirframe(frameName);
            if (thisAce == null) { Log(outDir, $"no airframe matching '{frameName}'; skipped"); continue; }
            var thisBandit = banditGiven ? banditFrame : thisAce;
            if (aceList.Count > 1) Log(outDir, $"=== {thisAce.unitName} vs {thisBandit.unitName}");
            // -noahTiers "0,1,2,3": run every scenario at each tier; 0 is the baseline, a plain stock-AI jet in the
            // ace's place (same spawn, same skill as the bandit, no mod behaviour at all).
            var tiers = Arg("-noahTiers", "").Split(',').Select(x => int.TryParse(x.Trim(), out var v) ? v : -1).Where(v => v >= 0 && v <= 3).ToList();
            if (tiers.Count == 0) tiers.Add(-1);
            for (int rep = 0; rep < repeats; rep++)
            foreach (var sc in Scenarios)
            {
                if (only.Length > 0 && !only.Split(',').Any(o => o.Trim().Length > 0 && sc.Name.IndexOf(o.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                foreach (int tier in tiers)
                {
                    if (tier == 0 && sc.Aces > 1) continue; // the baseline is a single jet
                    index++;
                    yield return RunScenario(sc, index, thisAce, thisBandit, banditHQ, outDir, tier);
                    yield return new WaitForSecondsRealtime(2f);
                }
            }
        }

        Log(outDir, $"finished {DateTime.Now:O}");
        File.WriteAllText(Path.Combine(outDir, "ALL-DONE.txt"), DateTime.Now.ToString("O"));
        yield return new WaitForSecondsRealtime(1f);
        Application.Quit();
    }

    /// <summary>
    /// -noahHud: the player's side of an encounter, with the game's own view and UI left on. The local player joins
    /// the BDF in a jet; the threat gauge fills; a test squadron (with test-tone music from -noahMusic &lt;folder&gt;,
    /// if given) is launched at them 40 km out; the intro, red-chevron radio and the fight are filmed.
    /// </summary>
    /// <summary>
    /// -noahSpawnModes: puts the local player in a jet for BDF, adds an AI aircraft for each side, then fires every
    /// testing spawn mode in turn (4. Squadrons, Spawn mode) and logs where the flight appeared, which way it faced,
    /// whose side it flies for and what it went after, 1 s and 20 s in.
    /// </summary>
    /// <summary>
    /// -noahRivals: a random squadron is launched, two of its four pilots are marked lost and the fight is recorded
    /// as a withdrawal; then a returning squadron is rolled (chance forced to 1) and launched: same name, the two
    /// survivors' callsigns, two replacements, a tier up. The test squadron is forgotten again at the end.
    /// </summary>
    private static IEnumerator RivalsTest(AircraftDefinition airframe, string outDir)
    {
        string clip = "rivals";
        var bdf = Factions.HQFor(Side.BDF);
        var pala = Factions.HQFor(Side.PALA);
        var anchor = new GlobalPosition(0f, 4000f, 0f);
        var first = AceSpawner.SpawnAt(new SquadronDef { Tier = 2, Mission = "hunt", Aircraft = new List<string> { AirframeChecklist.Key(airframe) },
            Members = Enumerable.Range(0, 4).Select(i => new MemberDef { Lead = i == 0 }).ToList() }, anchor, null, bdf, 0, 20000f, null);
        if (first == null) { Log(outDir, $"{clip}: first launch failed"); yield break; }
        yield return new WaitForSecondsRealtime(2f);
        Log(outDir, $"{clip}: first {first.SquadronName} tier {first.Tier}: {string.Join(", ", first.Members.Select(m => m.Callsign))}");
        first.Members[1].Alive = false;
        first.Members[3].Alive = false;
        Rivals._testing = true;
        Rivals.OnEnd(first, "withdraw");
        Rivals._testing = false;
        string name = first.SquadronName;
        Encounters.DespawnActiveForTest();
        foreach (var m in first.Members) if (m.Aircraft != null) Despawn(m.Aircraft);
        yield return new WaitForSecondsRealtime(1f);
        float chance = Plugin.RivalReturnChance.Value;
        Plugin.RivalReturnChance.Value = 1f;
        var def = Rivals.TryReturn(Side.PALA);
        Plugin.RivalReturnChance.Value = chance;
        if (def == null) { Log(outDir, $"{clip}: nothing returned"); Rivals.Forget(name); yield break; }
        var back = AceSpawner.SpawnAt(def, anchor, null, bdf, 0, 20000f, null);
        yield return new WaitForSecondsRealtime(2f);
        if (back != null)
        {
            Rivals.OnLaunch(back);
            Log(outDir, $"{clip}: returned {back.SquadronName} tier {back.Tier}, prior meetings {back.PriorMeetings}, fallen {back.PriorFallen}: " +
                        string.Join(", ", back.Members.Select(m => m.Callsign)) + $"; keys for intro: {string.Join(",", Chatter.Keys(back, "intro"))}");
            Encounters.DespawnActiveForTest();
            foreach (var m in back.Members) if (m.Aircraft != null) Despawn(m.Aircraft);
        }
        else Log(outDir, $"{clip}: return launch failed");
        Rivals.Forget(name);
        Log(outDir, $"{clip}: test squadron {name} forgotten; same name as first: {back?.SquadronName == name}");
    }

    // ---- several squadrons, entry heights, rolls ---------------------------------------------------------

    /// <summary>Puts the local player in a jet for BDF, straight and level (nobody flies it).</summary>
    private static IEnumerator PlayerUp(AircraftDefinition airframe, GlobalPosition at, string outDir)
    {
        var bdf = Factions.HQFor(Side.BDF);
        if (!GameManager.GetLocalPlayer<Player>(out var player) || player == null || bdf == null) { Log(outDir, "no local player or side"); yield break; }
        player.SetFaction(bdf, skipPreventJoin: true);
        yield return new WaitForSecondsRealtime(1f);
        NetworkSceneSingleton<Spawner>.i.SpawnAircraft(player, airframe.unitPrefab, null, 1f,
            new LiveryKey(airframe.aircraftParameters.GetRandomLiveryForFaction(bdf.faction)),
            at, Quaternion.identity, Vector3.forward * 220f, null, bdf, "Player", 1f, 1f);
        float waited = 0f;
        while (Session.LocalAircraft == null && waited < 10f) { waited += Time.unscaledDeltaTime; yield return null; }
        Log(outDir, Session.LocalAircraft != null ? "player up" : "the player aircraft never arrived");
        try { SceneSingleton<GameplayUI>.i?.CloseJoinMenu(); SceneSingleton<DynamicMap>.i?.Minimize(); } catch { /* menus */ }
    }

    private static SquadronDef TestFlight(AircraftDefinition frame, string name, int n, string altitude, string shots = "classic") => new()
    {
        Squadron = name, Tier = 3, Naming = "classic", Mission = "hunt", Altitude = altitude, IntroShots = shots,
        Aircraft = new List<string> { AirframeChecklist.Key(frame) },
        Members = Enumerable.Range(0, n).Select(i => new MemberDef { Callsign = $"{name} {i + 1}", Lead = i == 0 }).ToList(),
    };

    /// <summary>Lowest height and losses of each flight while it is still on its way in.</summary>
    private sealed class LowWatch
    {
        public ActiveEncounter Enc;
        public float Min = float.MaxValue, Sum, Lost;
        public int N;
        public void Look()
        {
            foreach (var m in Enc.Members)
            {
                if (!m.Alive) continue;
                if (m.Aircraft == null || m.Aircraft.disabled) continue;
                Min = Mathf.Min(Min, m.Aircraft.radarAlt); Sum += m.Aircraft.radarAlt; N++;
            }
        }
        public override string ToString() => $"{Enc.SquadronName} ({Enc.Altitude}, {Formations.Label(Enc.Formation)}): lowest {Min:0} m, average {(N > 0 ? Sum / N : 0f):0} m above ground, {Enc.AliveCount}/{Enc.Members.Count} alive, {(Enc.FormationHeld ? "still inbound" : "broken")}";
    }

    /// <summary>-noahLowEntry: twelve low flights (six a side, the most there can be) from every quarter, 45 km out over hills and sea; 75 s.</summary>
    private static IEnumerator LowEntryTest(List<string> frames, string outDir)
    {
        yield return PlayerUp(FindAirframe(frames[0]), new GlobalPosition(8000f, 5000f, 24000f), outDir);
        var me = Session.LocalAircraft;
        if (me == null) yield break;
        var bdf = Factions.HQFor(Side.BDF); var pala = Factions.HQFor(Side.PALA);
        var watch = new List<LowWatch>();
        for (int i = 0; i < 12; i++)
        {
            var frame = FindAirframe(frames[i % frames.Count]);
            AceSpawner.Placement = (Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward, false);
            var enc = Encounters.LaunchTest(me, i % 2 == 0 ? bdf : pala, TestFlight(frame, $"Low{i}", i % 4 + 1, "low"), 45000f, true, false);
            if (enc != null) watch.Add(new LowWatch { Enc = enc });
            yield return new WaitForSecondsRealtime(0.7f);
        }
        Log(outDir, $"up: BDF {Encounters.UpFor(bdf)}, PALA {Encounters.UpFor(pala)}; {Encounters.StatusLine()}");
        float end = Time.time + 75f; int frames0 = Time.frameCount; float real0 = Time.realtimeSinceStartup;
        while (Time.time < end)
        {
            foreach (var w in watch) if (w.Enc.FormationHeld) w.Look();
            yield return new WaitForSeconds(0.25f);
        }
        foreach (var w in watch) Log(outDir, w.ToString());
        Log(outDir, $"average {(Time.frameCount - frames0) / (Time.realtimeSinceStartup - real0):0} fps with {watch.Sum(w => w.Enc.AliveCount)} aces up; HUD shows {Encounters.FocusAgainst(bdf, out int more)?.SquadronName} +{more}");
        foreach (var w in watch) Log(outDir, $"{w.Enc.SquadronName} seen on BDF's scope: {w.Enc.Members.Count(m => m.Aircraft != null && bdf.IsTargetBeingTracked(m.Aircraft))}/{w.Enc.Members.Count}, {(w.Enc.Members[0].Aircraft != null ? Vector3.Distance(w.Enc.Members[0].Aircraft.transform.position, me.transform.position) / 1000f : 0f):0} km out");
        Encounters.EndAll(true);
        yield return new WaitForSecondsRealtime(1f);
        Log(outDir, $"after End all: BDF {Encounters.UpFor(bdf)}, PALA {Encounters.UpFor(pala)}");
    }

    /// <summary>Test only: keeps an unflown player jet straight and level at its height, by its velocity.</summary>
    private static IEnumerator HoldLevel(Aircraft a)
    {
        var bodies = a.GetComponentsInChildren<Rigidbody>();
        while (a != null && !a.disabled)
        {
            // The nose too: flight aids can turn it slowly until the jet counts as pulling hard.
            Vector3 level = Vector3.Cross(a.transform.forward, Vector3.forward);
            foreach (var rb in bodies)
                if (rb != null && !rb.isKinematic) { rb.velocity = Vector3.forward * 200f; rb.angularVelocity = level; }
            yield return new WaitForFixedUpdate();
        }
    }

    /// <summary>Test only: logs missiles at the player's jet and the parts it loses, and the moment it leaves its course.</summary>
    private static IEnumerator WatchTumble(Aircraft a, string outDir)
    {
        float hp = -1f; bool warned = false, off = false;
        while (a != null && !a.disabled)
        {
            float now = a.partLookup.Where(p => p != null).Sum(p => Mathf.Max(0f, p.hitPoints));
            bool warn = a.GetMissileWarningSystem()?.IsWarning() ?? false, tipped = Vector3.Angle(a.transform.forward, a.rb.velocity) > 15f;
            if (hp >= 0f && now < hp - 0.5f || warn != warned || tipped != off)
                Log(outDir, $"    player's jet: parts {hp:0} -> {now:0}, {a.partLookup.Count(p => p == null || p.IsDetached())} gone, missile warning {warn}, off its course {tipped}, at {a.GlobalPosition().AsVector3():0}");
            // Nobody flies this jet, so it is not to be shot down: a hit made it tumble, and no entrance cuts away from that.
            if (warn) foreach (var m in a.GetMissileWarningSystem().knownMissiles.Where(m => m != null && !m.disabled).ToList())
            { Log(outDir, $"    removed a missile from {m.owner?.definition?.unitName}"); m.DisableUnit(); }
            hp = now; warned = warn; off = tipped;
            yield return null;
        }
        Log(outDir, "    player's jet lost");
    }

    /// <summary>-noahLowShots: every entrance flown by a low flight, over the hills to the south and over the sea to the north.</summary>
    private static IEnumerator LowShotsTest(AircraftDefinition frame, string outDir)
    {
        var bdf = Factions.HQFor(Side.BDF);
        bool seaOnly = Environment.GetCommandLineArgs().Contains("-noahSeaOnly");
        yield return PlayerUp(frame, new GlobalPosition(8000f, 5000f, seaOnly ? 40000f : 24000f), outDir);
        var me = Session.LocalAircraft;
        if (me == null) yield break;
        Plugin.Instance.StartCoroutine(HoldLevel(me));
        Plugin.Instance.StartCoroutine(WatchTumble(me, outDir));
        foreach (bool sea in seaOnly ? new[] { true } : new[] { false, true })
        foreach (var (shots, n) in new[] { ("bombburst", 6), ("peeloff", 4), ("vertical", 4), ("mirror", 2) })
        {
            AceSpawner.Placement = (sea ? Vector3.forward : Vector3.back, false);
            var enc = Encounters.LaunchTest(me, bdf, TestFlight(frame, "Low " + shots, n, "low", shots), 40000f, false, false);
            if (enc == null) { Log(outDir, $"{shots}: launch failed"); continue; }
            var w = new LowWatch { Enc = enc };
            float t0 = Time.realtimeSinceStartup; bool played = false; string flown = "";
            while (Time.realtimeSinceStartup - t0 < 45f && !(played && !IntroDirector.Active))
            {
                if (IntroDirector.Playing) { played = true; flown = $"{IntroDirector.Plan.Shots}, {(IntroDirector.CameraCut ? "cinematic" : "card only")}"; w.Look(); }
                yield return null;
            }
            // And the 10 s after it: they have to come out of the move alive too.
            float after = Time.time + 10f;
            while (Time.time < after) { w.Look(); yield return null; }
            Log(outDir, $"{(sea ? "sea" : "hills")} {shots} -> flown {flown}: {w}");
            Log(outDir, $"    player: nose {Vector3.Angle(me.transform.forward, me.rb.velocity):0} deg off its course, facing {me.transform.eulerAngles:0}, velocity {me.rb.velocity:0}, spin {me.rb.angularVelocity:0.00}, {me.radarAlt:0} m up, bodies {me.GetComponentsInChildren<Rigidbody>().Length}, disabled {me.disabled}");
            Encounters.EndAll(true);
            yield return new WaitForSecondsRealtime(1f);
        }
    }

    /// <summary>
    /// -noahDuel -noahSquadron "Name": the handmade squadron against as many tier 3 aces in the -noahAircraft jet, up to
    /// 100 s; who is left every 10 s, and the turns, speeds and losses in the log.
    /// </summary>
    private static IEnumerator DuelTest(AircraftDefinition frame, string outDir)
    {
        // -noahSolo: nobody else, head-on at the player, who flies straight on (how the squadron shoots at one jet).
        bool solo = Environment.GetCommandLineArgs().Any(x => x.Equals("-noahSolo", StringComparison.OrdinalIgnoreCase));
        yield return PlayerUp(frame, new GlobalPosition(8000f, 9000f, solo ? -25000f : 18000f), outDir);
        var me = Session.LocalAircraft;
        string want = Arg("-noahSquadron", "");
        var def = Squadrons.Handmade.FirstOrDefault(s => (s.Squadron ?? s.Key).IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0);
        if (me == null || def == null) { Log(outDir, $"no player, or no handmade squadron matching '{want}'"); yield break; }
        Log(outDir, $"{def.Squadron}: problems in its file: {(def.Problems is { Count: > 0 } ? string.Join(" | ", def.Problems) : "none")}");
        Plugin.Instance.StartCoroutine(HoldLevel(me)); // away from the fight
        Plugin.FriendlySupportChance.Value = 0f;
        AceSpawner.Placement = (solo ? Vector3.forward : Vector3.back, false);
        var a = Encounters.LaunchTest(me, Factions.HQFor(Side.BDF), def, 45000f, true, false);
        yield return new WaitForSecondsRealtime(2f);
        if (a == null) { Log(outDir, "launch failed"); yield break; }
        AceSpawner.Placement = (Vector3.back, false); // the humans in between
        var b = solo ? null : Encounters.LaunchSupport(a, 15000f, TestFlight(frame, "Humans", a.Members.Count, "medium"));
        yield return new WaitForSecondsRealtime(2f);
        foreach (var e in new[] { a, b })
            if (e != null) Log(outDir, $"{e.SquadronName}: tier {e.Tier}, {string.Join(", ", e.Members.Select(m => $"{m.Callsign} / {m.PilotName} [{m.Aircraft?.definition.unitName}, skill {m.Aircraft?.skill:0.0}, " +
                $"{string.Join("+", m.Aircraft?.weaponStations.Where(s => s?.WeaponInfo != null).Select(s => $"{s.Ammo}x{s.WeaponInfo.shortName}") ?? Array.Empty<string>())}]"))}");
        float t0 = Time.time, next = 0f;
        while (Time.time - t0 < 210f && !a.Ended && me != null && !me.disabled && a.AliveCount > 0 && (solo || b is { Ended: false, AliveCount: > 0 }))
        {
            if (Time.time - t0 >= next)
            {
                next += 10f;
                Log(outDir, $"t={Time.time - t0:0}s: {Encounters.FlightsSummary()}; {a.SquadronName} speeds {string.Join("/", a.Members.Where(m => m.Alive && m.Aircraft != null).Select(m => $"{m.Aircraft.speed * 3.6f:0}"))} km/h, " +
                              $"g {string.Join("/", a.Members.Where(m => m.Alive && m.Aircraft != null).Select(m => $"{m.Aircraft.gForce:0.0}"))}");
            }
            yield return null;
        }
        Log(outDir, $"end after {Time.time - t0:0} s{(me == null || me.disabled ? " (player lost)" : "")}: {a.SquadronName} {a.AliveCount}/{a.Members.Count}, Humans {b?.AliveCount}/{b?.Members.Count}");
    }

    /// <summary>
    /// -noahLiveryIntro -noahSquadron "Name": a squadron is launched at the player at real speed and its introduction
    /// plays. Were all of them painted when the camera first showed them?
    /// </summary>
    private static IEnumerator LiveryIntroTest(AircraftDefinition frame, string outDir)
    {
        yield return PlayerUp(frame, new GlobalPosition(8000f, 6000f, -25000f), outDir);
        var me = Session.LocalAircraft;
        var def = Squadrons.Handmade.FirstOrDefault(s => (s.Squadron ?? s.Key).IndexOf(Arg("-noahSquadron", ""), StringComparison.OrdinalIgnoreCase) >= 0);
        if (me == null || def == null) { Log(outDir, "no player or no such squadron"); yield break; }
        Plugin.Instance.StartCoroutine(HoldLevel(me));
        Plugin.FriendlySupportChance.Value = 0f;
        float t0 = Time.unscaledTime;
        var a = Encounters.LaunchTest(me, Factions.HQFor(Side.BDF), def, 40000f, false, false);
        var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        float painted = -1f, cut = -1f, next = 0f; int shots = 0;
        while (a != null && Time.unscaledTime - t0 < 38f && !(cut >= 0f && !IntroDirector.Playing))
        {
            float t = Time.unscaledTime - t0;
            if (painted < 0f && a.Members.Count > 0 && a.PendingSpawns.Count == 0 && a.Members.All(m => LiveryForge.WornBy(m.Aircraft) != null)) { painted = t; Log(outDir, $"intro: all {a.Members.Count} painted {t:0.0} s after the launch"); }
            bool away = IntroDirector.Playing && IntroDirector.CameraCut && IntroDirector.Clock >= IntroDirector.Plan.CutIn;
            if (away && cut < 0f) { cut = t; Log(outDir, $"intro: camera cuts to them at {t:0.0} s: {a.Members.Count(m => LiveryForge.WornBy(m.Aircraft) != null)} of {a.Members.Count} painted"); }
            if (away && t >= next)
            {
                next = t + 1.2f;
                yield return new WaitForEndOfFrame();
                tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false); tex.Apply(false);
                File.WriteAllBytes(Path.Combine(outDir, $"intro-{++shots:00}.jpg"), tex.EncodeToJPG(88));
            }
            yield return null;
        }
        Log(outDir, $"intro: over; {shots} pictures{(cut < 0f ? "; the camera never cut away" : "")}");
        UnityEngine.Object.Destroy(tex);
    }

    /// <summary>
    /// -noahConvoy -noahSquadron "Name": a squadron with a vital member goes for the player's side's airbase (one is handed
    /// to that side if it has none) while the player flies level far away. -noahRaid N: N ordinary AI jets of the
    /// -noahAircraft kind meet it on the way. -noahKill S: the vital aircraft is destroyed S seconds in.
    /// </summary>
    private static IEnumerator ConvoyTest(AircraftDefinition frame, string outDir)
    {
        yield return PlayerUp(frame, new GlobalPosition(-38000f, 6000f, -38000f), outDir); // the far corner
        var me = Session.LocalAircraft;
        string want = Arg("-noahSquadron", "Leviathan");
        var def = Squadrons.Handmade.FirstOrDefault(s => (s.Squadron ?? s.Key).IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0);
        if (me == null || def == null) { Log(outDir, $"no player, or no handmade squadron matching '{want}'"); yield break; }
        Plugin.Instance.StartCoroutine(HoldLevel(me));
        Plugin.FriendlySupportChance.Value = 0f;
        var bdf = Factions.HQFor(Side.BDF); var pala = Factions.HQFor(Side.PALA);
        var bases = FactionRegistry.airbaseLookup.Values.Where(b => b != null).ToList();
        Log(outDir, "airbases: " + string.Join("; ", bases.Select(b => $"{b.name} [{(b.CurrentHQ != null ? Factions.Short(b.CurrentHQ) : "nobody")}] at {b.transform.GlobalPosition().AsVector3():0}")));
        var goal = bases.FirstOrDefault(b => b.name == Arg("-noahBase", "airbase_city")) ?? bases.Where(b => !b.AttachedAirbase).OrderBy(b => b.transform.GlobalPosition().AsVector3().magnitude).FirstOrDefault();
        if (goal != null && goal.CurrentHQ != bdf) { HarmonyLib.AccessTools.Method(typeof(Airbase), "CaptureFaction")?.Invoke(goal, new object[] { bdf }); yield return new WaitForSecondsRealtime(3f); }
        Vector3 at = goal != null ? goal.transform.GlobalPosition().AsVector3() : Vector3.zero;
        Log(outDir, $"objective {goal?.name}; units there: " + string.Join(", ", UnitRegistry.allUnits.Where(u => u != null && !u.disabled && u.NetworkHQ == bdf && (u.GlobalPosition().AsVector3() - at).magnitude < 12000f)
            .GroupBy(u => $"{u.definition?.unitName} (armour {u.definition?.armorTier:0.#})").Select(g => $"{g.Count()}x {g.Key}")));
        Packages.Forced = Arg("-noahPackage", null);
        for (float w = Time.realtimeSinceStartup; !Strips.Ready && Time.realtimeSinceStartup - w < 120f;) yield return null;
        Log(outDir, $"open ground: {(Strips.Ready ? Strips.Found.Count + " places" : "not finished")} at {Time.realtimeSinceStartup:0} s; within 8-40 km of the objective: {Strips.Found.Count(s => new Vector2(s.Start.x - at.x, s.Start.z - at.z).magnitude is > 8000f and < 40000f)}");
        Vector3 from = at.x > 0f ? Vector3.left : Vector3.right; // over the longer side of the map
        float km = float.TryParse(Arg("-noahDistance", "45"), out var dkm) ? dkm : 45f;
        AceSpawner.Placement = (from, false);
        AceSpawner.TestAnchor = new GlobalPosition(at.x, me.GlobalPosition().y, at.z);
        if (float.TryParse(Arg("-noahHeight", ""), out var height)) AceSpawner.TestAltitude = height;
        var a = Encounters.LaunchTest(me, bdf, def, km * 1000f, !Environment.GetCommandLineArgs().Contains("-noahIntro"), false);
        yield return new WaitForSecondsRealtime(2f);
        AceSpawner.TestAnchor = null;
        if (a != null && goal != null) { a.MissionPoint = goal.transform.GlobalPosition(); a.MissionName = goal.name; }
        if (a == null) { Log(outDir, "launch failed"); yield break; }
        Log(outDir, $"{a.SquadronName}: tier {a.Tier}, mission {a.Mission} on {a.MissionName}; problems in its file: {(def.Problems is { Count: > 0 } ? string.Join(" | ", def.Problems) : "none")}");
        foreach (var m in a.Members)
            Log(outDir, $"  {m.Callsign} [{m.Aircraft?.definition.unitName}, {m.Role}, post {m.Post}{(m.Vital ? ", VITAL" : "")}, fuel {m.Aircraft?.GetFuelLevel():P0}]: " +
                        string.Join(" + ", m.Aircraft?.weaponStations.Where(s => s?.WeaponInfo != null).Select(s => $"{s.Ammo}x {s.WeaponInfo.shortName}") ?? Array.Empty<string>()));
        var one = Convoy.VitalAircraft(a);
        if (one == null) { Log(outDir, "no vital aircraft"); yield break; }
        yield return new WaitForSecondsRealtime(1f);
        foreach (var g in UnitRegistry.allUnits.Where(u => u != null && !u.disabled && u.NetworkHQ == bdf && u is not Aircraft && u is not Missile && (u.GlobalPosition().AsVector3() - at).magnitude < 12000f).GroupBy(u => u.definition?.unitName))
        {
            var u = g.First();
            var info = one.NetworkHQ.GetTrackingData(u.persistentID);
            var bomb = one.weaponStations.FirstOrDefault(s => s?.WeaponInfo != null && s.WeaponInfo.bomb);
            var ot = info != null && bomb != null ? CombatAI.AnalyzeTarget(bomb, one, info, out _, 0f, 30000f, 100f) : default;
            Log(outDir, $"  {g.Key}: known {g.Count(x => one.NetworkHQ.GetTrackingData(x.persistentID) != null)}/{g.Count()}, exact {g.Count(x => one.NetworkHQ.IsTargetPositionAccurate(x, 1000f))}, bomb worth {(bomb == null ? -1f : u.definition.GetOpportunity(bomb.WeaponInfo.effectiveness)):0.00}, chance {ot.opportunity:0.000}, {u.GetType().Name}, radarAlt {u.radarAlt:0}, bomb armour {bomb?.WeaponInfo.armorTierEffectiveness:0.#}, limits {bomb?.WeaponInfo.targetRequirements.minAltitude:0}-{bomb?.WeaponInfo.targetRequirements.maxAltitude:0} m");
        }
        var raiders = new List<Aircraft>();
        int raid = int.TryParse(Arg("-noahRaid", "0"), out var n) ? n : 0;
        for (int i = 0; i < raid; i++)
            raiders.Add(AceSpawner.SpawnPlain(frame, bdf, new GlobalPosition(at.x + from.x * 4000f, 6500f, at.z + (i - raid / 2f) * 900f), Quaternion.LookRotation(from), 260f, $"Raider {i + 1}", 1f));
        bool lost = false;
        float kill = float.TryParse(Arg("-noahKill", "-1"), out var ks) ? ks : -1f, t0 = Time.time, next = 0f, ended = -1f;
        var laser = one.GetComponentsInChildren<Laser>(true).FirstOrDefault();
        var shots = new Dictionary<Missile, (float seen, float lased, float burn, float km, float near)>();
        Log(outDir, $"laser against a radar missile: {one.weaponStations.Where(s => s?.WeaponInfo != null && s.WeaponInfo.energy).Select(s => $"weapon {s.WeaponInfo.effectiveness.antiMissile:0.00} x aircraft {one.definition.roleIdentity.antiMissile:0.00}").FirstOrDefault()}; bombs: aircraft's part against the ground {one.definition.roleIdentity.antiSurface:0.00}");
        string Busy(AceMember m)
        {
            try
            {
                var st = m.Aircraft.pilots[0].currentState as AIPilotCombatModes;
                var tg = HarmonyLib.AccessTools.Field(typeof(AIPilotCombatModes), "currentTarget")?.GetValue(st) as Unit;
                return $"{m.Callsign.Replace(" ", "")}={HarmonyLib.AccessTools.Field(typeof(AIPilotCombatModes), "attackMode")?.GetValue(st)}{(tg != null ? $">{tg.unitName} {(tg.transform.position - m.Aircraft.transform.position).magnitude / 1000f:0}km" : "")} with {m.Aircraft.weaponManager.currentWeaponStation?.WeaponInfo?.shortName}";
            }
            catch { return m.Callsign + "=?"; }
        }
        var turret = laser != null ? laser.GetComponentInParent<Turret>() ?? one.GetComponentsInChildren<Turret>(true).FirstOrDefault(x => x.GetWeapon() == laser) : null;
        var cones = turret != null ? HarmonyLib.AccessTools.Field(typeof(Turret), "firingCones")?.GetValue(turret) as FiringCone[] : null;
        if (turret != null && turret.HasFiringCone(out var coneFwd, out float coneAngle)) Log(outDir, $"laser turret: {cones?.Length} cone(s), first {coneAngle:0} deg round {one.transform.InverseTransformDirection(coneFwd):0.0}");
        else Log(outDir, $"laser turret: {(turret == null ? "none" : "no cone")}");
        string LaserState()
        {
            if (turret == null || one == null || one.disabled) return "";
            var inbound = shots.Keys.Where(m => m != null && !m.disabled).ToList();
            var hq = one.NetworkHQ;
            return $"; laser on {turret.GetTarget()?.unitName ?? "nothing"}{(turret.IsOnTarget() ? " (aimed)" : "")}, missiles {inbound.Count}, tracked {inbound.Count(m => hq.IsTargetPositionAccurate(m, 10f))}, in its cone {inbound.Count(m => cones == null || FiringConeChecker.VectorWithinFiringCones(cones, m.transform.position - turret.transform.position, out _))}, " +
                   $"missiles left {string.Join("/", a.Members.Where(m => !m.Vital && m.Aircraft != null).Select(m => m.Aircraft.weaponStations.Where(s => s?.WeaponInfo != null && s.WeaponInfo.missile).Sum(s => s.Ammo)))}; {string.Join(", ", a.Members.Where(m => !m.Vital && m.Aircraft != null && !m.Aircraft.disabled).Select(Busy))}";
        }
        var beam = laser != null ? HarmonyLib.AccessTools.Field(typeof(Laser), "beamRenderer")?.GetValue(laser) as Renderer : null;
        var laserTarget = HarmonyLib.AccessTools.Field(typeof(Weapon), "currentTarget");
        int bombs0 = one.weaponStations.Where(s => s?.WeaponInfo != null && s.WeaponInfo.bomb).Sum(s => s.Ammo), lost0 = Standing();
        int Standing() => UnitRegistry.allUnits.Count(u => u != null && !u.disabled && u.NetworkHQ == bdf && u is not Aircraft && u is not Missile && (u.GlobalPosition().AsVector3() - at).magnitude < 12000f);
        while (Time.time - t0 < (float.TryParse(Arg("-noahSeconds", "420"), out var most) ? most : 420f))
        {
            float t = Time.time - t0;
            if (kill > 0f && t > kill && one != null && !one.disabled) { kill = -1f; Log(outDir, $"t={t:0}s: destroying {one.unitName}"); one.DisableUnit(); }
            foreach (var u in UnitRegistry.allUnits)
                if (u is Missile { disabled: false } mi && mi.NetworkHQ == bdf && !shots.ContainsKey(mi) && one != null) shots[mi] = (t, -1f, 0f, 0f, float.MaxValue);
            foreach (var mi in shots.Keys.ToList())
            {
                if (mi == null || mi.disabled || one == null) continue;
                var s = shots[mi];
                float d = Vector3.Distance(mi.transform.position, one.transform.position);
                s.near = Mathf.Min(s.near, d);
                if (laser != null && beam != null && beam.enabled && laserTarget?.GetValue(laser) as Missile == mi) { if (s.lased < 0f) { s.lased = t; s.km = d / 1000f; } s.burn += Time.deltaTime; }
                shots[mi] = s;
            }
            if (t >= next)
            {
                next += 10f;
                string mode = "?";
                try { mode = HarmonyLib.AccessTools.Field(typeof(AIPilotCombatModes), "attackMode")?.GetValue(one.pilots[0].currentState as AIPilotCombatModes)?.ToString() ?? one.pilots[0].currentState?.GetType().Name; } catch { /* gone */ }
                Log(outDir, $"t={t:0}s: One {(one == null || one.disabled ? "DOWN" : $"{(one.GlobalPosition() - a.MissionPoint).magnitude / 1000f:0.0} km out, {one.GlobalPosition().y:0} m, {one.speed * 3.6f:0} km/h, {mode}, bombs {one.weaponStations.Where(s => s?.WeaponInfo != null && s.WeaponInfo.bomb).Sum(s => s.Ammo)}, charge {one.GetPowerSupply().GetChargeKJ():0} kJ, fuel {one.GetFuelLevel():P1}, {one.GetMass() / 1000f:0} t")}; " +
                              $"escorts at {string.Join("/", a.Members.Where(m => !m.Vital).Select(m => m.Aircraft == null || m.Aircraft.disabled ? "down" : one == null ? "-" : $"{Vector3.Distance(m.Aircraft.transform.position, one.transform.position) / 1000f:0.0}{(Convoy.ThreatFor(a, m.Aircraft) != null ? "*" : "")}"))} km; " +
                              $"raiders {raiders.Count(r => r != null && !r.disabled)}/{raid}; objective units {Standing()}/{lost0}{LaserState()}{Airlift.Describe(a)}{(a.Ended ? "; ENDED" : "")}");
                if (Airlift.Delivered(a).Any()) Log(outDir, "    delivered: " + string.Join("; ", Airlift.Delivered(a).Select(u => u == null ? "gone" : $"{u.definition?.unitName}{(u.disabled ? " LOST" : "")} {(u.GlobalPosition() - a.MissionPoint).magnitude / 1000f:0.0} km, {u.radarAlt:0} m up, {u.speed:0} m/s, tilt {Vector3.Angle(u.transform.up, Vector3.up):0}{(u is GroundVehicle gv && gv.GetHoldPosition() ? ", holding" : "")}, ammo {u.GetAmmoLevel():P0}")));
            }
            foreach (var m in a.Members.Where(m => m.Launched && m.Aircraft != null && !m.Aircraft.disabled))
                if (t >= next - 10f + Time.deltaTime * 0f && Mathf.Abs(next - 10f - t) < Time.deltaTime * 1.01f)
                    Log(outDir, $"    {m.Callsign} [{m.Role}]: {(m.Aircraft.GlobalPosition() - a.MissionPoint).magnitude / 1000f:0.0} km from the objective, {m.Aircraft.radarAlt:0} m up, {m.Aircraft.speed * 3.6f:0} km/h, fuel {m.Aircraft.GetFuelLevel():P0}, {string.Join(" ", m.Aircraft.weaponStations.Where(s => s?.WeaponInfo != null).Select(s => $"{s.Ammo}x{s.WeaponInfo.shortName}"))}; {Busy(m)}{(Encounters.IsEgressing(m.Aircraft) ? "; leaving" : "")}");
            if (a.Ended && ended < 0f) { ended = Time.time; Log(outDir, $"t={t:0}s: encounter over; One {(one == null || one.disabled ? "down" : "flying")}, {a.AliveCount}/{a.Members.Count} left, leaving: {a.Members.Count(m => m.Aircraft != null && Encounters.IsEgressing(m.Aircraft))}"); }
            if (ended > 0f && Time.time - ended > (one != null && !one.disabled ? 55f : 20f)) break; // bombs from 8 km fall for 40 s
            if (!lost && (me == null || me.disabled)) { lost = true; Log(outDir, "player lost"); if (!Airlift.Is(one)) break; } // (a delivery is followed to its end)
            yield return null;
        }
        foreach (var s in shots.Values.Where(s => s.lased >= 0f).Take(12))
            Log(outDir, $"laser: opened up at {s.km:0.0} km, {s.lased - s.seen:0.0} s after it was fired, burned {s.burn:0.0} s, it came no nearer than {s.near / 1000f:0.0} km");
        Log(outDir, $"end after {Time.time - t0:0} s: bombs dropped {bombs0 - (one != null ? one.weaponStations.Where(s => s?.WeaponInfo != null && s.WeaponInfo.bomb).Sum(s => s.Ammo) : 0)}/{bombs0}; objective units {Standing()}/{lost0}; missiles at them {shots.Count}, lasered {shots.Values.Count(s => s.lased >= 0f)}; One {(one == null || one.disabled ? "DOWN" : "alive")}, escorts lost {a.Members.Count(m => !m.Vital && !m.Alive)}, raiders left {raiders.Count(r => r != null && !r.disabled)}/{raid}");
    }

    /// <summary>
    /// -noahStealth: low, medium and high pairs come at the player from the same quarter, 60 km out, two of each; how far
    /// out each is when the player's side first tracks it, and how much of the way in it is tracked.
    /// </summary>
    private static IEnumerator StealthTest(AircraftDefinition frame, string outDir)
    {
        yield return PlayerUp(frame, new GlobalPosition(8000f, 4000f, -10000f), outDir);
        var me = Session.LocalAircraft;
        if (me == null) yield break;
        var bdf = Factions.HQFor(Side.BDF);
        var flights = new List<(ActiveEncounter enc, float[] s)>(); // s: first seen km, looks, tracked looks, nearest km
        string[] kinds = { "low", "medium", "high", "low", "medium", "high" };
        for (int i = 0; i < 6; i++)
        {
            AceSpawner.Placement = (Quaternion.Euler(0f, -25f + i * 10f, 0f) * Vector3.forward, false);
            var enc = Encounters.LaunchTest(me, bdf, TestFlight(frame, $"{kinds[i]}{i}", 2, kinds[i]), 60000f, true, false);
            if (enc != null) flights.Add((enc, new[] { -1f, 0f, 0f, 999f }));
            yield return new WaitForSecondsRealtime(0.7f);
        }
        float end = Time.time + 80f;
        while (Time.time < end && me != null && !me.disabled)
        {
            foreach (var (enc, s) in flights)
            {
                var a = enc.LeadMember?.Aircraft;
                if (!enc.FormationHeld || a == null || a.disabled) continue;
                float km = Vector3.Distance(a.transform.position, me.transform.position) / 1000f;
                bool seen = bdf.IsTargetBeingTracked(a);
                s[1]++; if (seen) { s[2]++; if (s[0] < 0f) s[0] = km; }
                s[3] = Mathf.Min(s[3], km);
            }
            yield return new WaitForSeconds(0.5f);
        }
        foreach (var (enc, s) in flights)
            Log(outDir, $"{enc.SquadronName} ({enc.Altitude}): first tracked {(s[0] < 0f ? "never" : $"at {s[0]:0} km")}, tracked {(s[1] > 0 ? s[2] / s[1] : 0f):P0} of the way in to {s[3]:0} km");
        Encounters.EndAll(true);
    }

    /// <summary>-noahRolls: the real launch rolls, sped up: the mission switch, two at once, the limit a side.</summary>
    private static IEnumerator RollsTest(AircraftDefinition frame, string outDir)
    {
        yield return PlayerUp(frame, new GlobalPosition(8000f, 5000f, 24000f), outDir);
        if (Session.LocalAircraft == null || !GameManager.GetLocalPlayer<Player>(out var player)) yield break;
        var bdf = Factions.HQFor(Side.BDF); var pala = Factions.HQFor(Side.PALA);
        Plugin.RollChance.Value = 1f; Plugin.RollInterval.Value = 15f; Plugin.Cooldown.Value = 0f; Plugin.MaxEncounters.Value = 3; Plugin.MaxAtOnce.Value = 2;
        Plugin.FriendlySupportChance.Value = 0f; Plugin.HandmadeWeight.Value = 0f; Plugin.SpawnDistanceKm.Value = 90f; Plugin.IntroMaxWait.Value = 5f;
        SettingsMenu.SkipThisMission = true;
        Encounters.AddThreat(bdf, player, 500f, "test");
        yield return Watch(25f, "switch OFF (expect 0 up)");
        SettingsMenu.SkipThisMission = false;
        yield return Watch(75f, "switch ON (expect 2 up, no more)");
        Encounters.EndAll(true);
        yield return Watch(32f, "after both were removed (expect the third and last)");
        Encounters.EndAll(true);
        yield return Watch(25f, "limit of 3 reached (expect 0 up)");

        IEnumerator Watch(float seconds, string what)
        {
            int most = 0;
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end) { most = Mathf.Max(most, Encounters.UpFor(pala)); yield return null; }
            Log(outDir, $"{what}: most up {most}, now {Encounters.UpFor(pala)}, {Encounters.SquadronsLeft(bdf)} left; {Encounters.StatusLine()}");
        }
    }

    private static IEnumerator SpawnModesTest(AircraftDefinition airframe, string outDir)
    {
        string clip = "spawn-modes";
        var bdf = Factions.HQFor(Side.BDF);
        var pala = Factions.HQFor(Side.PALA);
        if (!GameManager.GetLocalPlayer<Player>(out var player) || player == null || bdf == null || pala == null)
        {
            Log(outDir, $"{clip}: no local player or sides");
            yield break;
        }
        player.SetFaction(bdf, skipPreventJoin: true);
        yield return new WaitForSecondsRealtime(1f);
        var rot = Quaternion.LookRotation(Vector3.forward, Vector3.up);
        NetworkSceneSingleton<Spawner>.i.SpawnAircraft(player, airframe.unitPrefab, null, 1f,
            new LiveryKey(airframe.aircraftParameters.GetRandomLiveryForFaction(bdf.faction)),
            new GlobalPosition(-6000f, 4500f, -6000f), rot, rot * Vector3.forward * 220f, null, bdf, "Player", 1f, 1f);
        float waited = 0f;
        while (Session.LocalAircraft == null && waited < 10f) { waited += Time.unscaledDeltaTime; yield return null; }
        var me = Session.LocalAircraft;
        if (me == null) { Log(outDir, $"{clip}: the player aircraft never arrived"); yield break; }
        var enemyAi = AceSpawner.SpawnPlain(airframe, pala, new GlobalPosition(-6000f, 4500f, 12000f), Quaternion.LookRotation(Vector3.back), 220f, "PALA AI");
        var friendAi = AceSpawner.SpawnPlain(airframe, bdf, new GlobalPosition(4000f, 4500f, -6000f), rot, 220f, "BDF AI");
        yield return new WaitForSecondsRealtime(3f);
        Log(outDir, $"{clip}: player {me.definition.unitName} for BDF; AI aircraft: PALA {(enemyAi != null)}, BDF {(friendAi != null)}");

        var def = new SquadronDef
        {
            Squadron = "Spawn Test", Tier = 3, Color = "#C9B26B", EmblemShape = "shield", Naming = "classic",
            Aircraft = new List<string> { AirframeChecklist.Key(airframe) },
            Members = new List<MemberDef> { new() { Callsign = "Test 1", Lead = true }, new() { Callsign = "Test 2" } },
        };
        foreach (Encounters.SpawnMode mode in Enum.GetValues(typeof(Encounters.SpawnMode)))
        {
            // Anyone shot down in the last mode comes back for the next.
            if (Session.LocalAircraft == null)
            {
                yield return new WaitForSecondsRealtime(3f);
                NetworkSceneSingleton<Spawner>.i.SpawnAircraft(player, airframe.unitPrefab, null, 1f,
                    new LiveryKey(airframe.aircraftParameters.GetRandomLiveryForFaction(bdf.faction)),
                    new GlobalPosition(-6000f, 4500f, -6000f), rot, rot * Vector3.forward * 220f, null, bdf, "Player", 1f, 1f);
                waited = 0f;
                while (Session.LocalAircraft == null && waited < 10f) { waited += Time.unscaledDeltaTime; yield return null; }
                Log(outDir, $"{clip}: player respawned ({(Session.LocalAircraft != null)})");
            }
            me = Session.LocalAircraft;
            if (me == null) { Log(outDir, $"{clip}: no player aircraft; stopping"); break; }
            if (enemyAi == null || enemyAi.disabled)
                enemyAi = AceSpawner.SpawnPlain(airframe, pala, me.GlobalPosition() + new Vector3(0f, 0f, 18000f), Quaternion.LookRotation(Vector3.back), 220f, "PALA AI");
            if (friendAi == null || friendAi.disabled)
                friendAi = AceSpawner.SpawnPlain(airframe, bdf, me.GlobalPosition() + new Vector3(10000f, 0f, 0f), rot, 220f, "BDF AI");
            yield return new WaitForSecondsRealtime(1f);
            if (mode == Encounters.SpawnMode.HuntMyTargets && enemyAi != null && !enemyAi.disabled)
            {
                me.weaponManager.ClearTargetList();
                me.weaponManager.AddTargetList(enemyAi);
            }
            Encounters.DebugMode = mode;
            string msg = Encounters.DebugSpawnNow(def);
            Log(outDir, $"{clip} [{mode}] {msg}");
            yield return new WaitForSecondsRealtime(1f);
            Describe(mode, "1 s");
            yield return new WaitForSecondsRealtime(19f);
            Describe(mode, "20 s");
            Encounters.DespawnActiveForTest();
            yield return new WaitForSecondsRealtime(2f);
        }
        Encounters.DebugMode = Encounters.SpawnMode.AtMe;

        void Describe(Encounters.SpawnMode mode, string when)
        {
            var lead = Encounters.ActiveLead;
            if (me == null) { Log(outDir, $"{clip} [{mode}] {when}: the player is down"); return; }
            var target = Encounters.ActiveTarget;
            if (lead == null) { Log(outDir, $"{clip} [{mode}] {when}: no lead flying"); return; }
            Vector3 toMe = me.transform.position - lead.transform.position;
            float facing = Vector3.Angle(lead.transform.forward, toMe);
            float bearing = Vector3.Angle(me.transform.forward, lead.transform.position - me.transform.position);
            string side = Factions.Short(lead.NetworkHQ);
            string aiTarget = "?";
            try
            {
                var state = lead.pilots != null && lead.pilots.Length > 0 ? lead.pilots[0]?.currentState : null;
                aiTarget = state is AIPilotCombatModes cm ? (AiTarget(cm) is { } t ? t.unitName : "none") : state?.GetType().Name ?? "no pilot";
            }
            catch { /* unknown */ }
            Log(outDir, $"{clip} [{mode}] {when}: lead for {side}, {toMe.magnitude:0} m from the player ({bearing:0} deg off the player's nose), " +
                        $"lead's nose {facing:0} deg from the player, alt {lead.GlobalPosition().y:0} m (player {me.GlobalPosition().y:0}); " +
                        $"encounter target {(target != null ? target.unitName + $" ({Factions.Short(target.NetworkHQ)}, {Vector3.Distance(target.transform.position, lead.transform.position):0} m)" : "none")}; AI target {aiTarget}");
        }
    }

    private static IEnumerator HudDemo(AircraftDefinition airframe, FactionHQ side, string outDir)
    {
        string clip = "HUD-demo";
        if (!GameManager.GetLocalPlayer<Player>(out var player) || player == null)
        {
            Log(outDir, $"{clip}: no local player");
            yield break;
        }
        player.SetFaction(side, skipPreventJoin: true);
        yield return new WaitForSecondsRealtime(1f);
        var rot = Quaternion.LookRotation(Vector3.forward, Vector3.up);
        var me = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(player, airframe.unitPrefab, null, 1f,
            new LiveryKey(airframe.aircraftParameters.GetRandomLiveryForFaction(side.faction)),
            new GlobalPosition(-6000f, 4500f, -6000f), rot, rot * Vector3.forward * 220f, null, side, "Player", 1f, 1f);
        float waited = 0f;
        while (Session.LocalAircraft == null && waited < 10f)
        {
            waited += Time.unscaledDeltaTime;
            yield return null;
        }
        if (Session.LocalAircraft == null)
        {
            Log(outDir, $"{clip}: the player aircraft never arrived ({(me != null ? "spawned, not attached" : "spawn failed")})");
            yield break;
        }
        Log(outDir, $"{clip}: flying {Session.LocalAircraft.definition.unitName} for {Factions.Short(side)}");
        try
        {
            // What the game does after you pick an aircraft: drop the join menu and the full-screen map.
            SceneSingleton<GameplayUI>.i?.CloseJoinMenu();
            SceneSingleton<DynamicMap>.i?.Minimize();
        }
        catch (Exception ex) { Log(outDir, "could not close the menus: " + ex.Message); }

        // Test squadron, with test-tone music if a folder was given.
        string musicDir = Arg("-noahMusic", "");
        var def = new SquadronDef
        {
            Squadron = "Umbra Solis", Unit = "41st Unit", Designation = "PALA 3rd Liberation Air Wing", Title = "The Shade at Noon",
            Naming = "unit", IntroStyle = "unit", IntroShots = "headon", Formation = "diamond", Faction = "PALA", Tier = 3,
            Aircraft = new List<string> { AirframeChecklist.Key(airframe) }, Color = "#C9B26B", EmblemShape = "shield",
            Members = new List<MemberDef>
            {
                new() { Callsign = "Vesper 22", Name = "Arkady Ilyin", Lead = true }, new() { Callsign = "Vesper 99" },
                new() { Callsign = "Vesper 358" }, new() { Callsign = "Vesper 7" },
            },
        };
        if (musicDir.Length > 0 && Directory.Exists(musicDir))
        {
            def.Folder = musicDir;
            def.Music = new Dictionary<string, string>();
            foreach (var slot in Music.Slots)
                if (File.Exists(Path.Combine(musicDir, slot + ".wav"))) def.Music[slot] = slot + ".wav";
        }
        // -noahShots NAME: the intro shot list (entrances: bombburst, peeloff, vertical).
        string wantShots = Arg("-noahShots", "");
        if (wantShots.Length > 0) def.IntroShots = wantShots;
        // -noahAltitude low|medium|high: how they come in. -noahTwo: a second squadron at 24 s.
        if (Arg("-noahAltitude", "") is { Length: > 0 } wantAltitude) def.Altitude = wantAltitude;
        bool second = Environment.GetCommandLineArgs().Any(a => a.Equals("-noahTwo", StringComparison.OrdinalIgnoreCase));
        // -noahMembers N: fly only the first N of the test squadron (the mirror is a two-ship entrance).
        if (int.TryParse(Arg("-noahMembers", ""), out int wantMembers) && wantMembers > 0 && def.Members != null) def.Members = def.Members.Take(wantMembers).ToList();
        // -noahSquadron "Name": fly a handmade squadron (its own emblem, music, lines) instead of the test one.
        string wantSquadron = Arg("-noahSquadron", "");
        if (wantSquadron.Length > 0)
        {
            var handmade = Squadrons.Handmade.FirstOrDefault(s => (s.Squadron ?? s.Key).IndexOf(wantSquadron, StringComparison.OrdinalIgnoreCase) >= 0);
            if (handmade != null) def = handmade;
            else Log(outDir, $"{clip}: no handmade squadron matching '{wantSquadron}'; using the test one");
        }

        // -noahHitch: real frame timing (no fixed capture rate, no frames written) and a random squadron, to find spawn stutter.
        bool hitchTest = Environment.GetCommandLineArgs().Any(a => a.Equals("-noahHitch", StringComparison.OrdinalIgnoreCase));
        if (hitchTest && wantSquadron.Length == 0) def = new SquadronDef();
        string frames = Path.Combine(outDir, clip);
        Directory.CreateDirectory(frames);
        if (hitchTest) _noVideoForced = true; else Time.captureFramerate = Fps;
        var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        int total = Fps * 75, frame = 0;
        bool launched = false;
        float keepSpawn = Plugin.SpawnDistanceKm.Value;
        Plugin.SpawnDistanceKm.Value = 40f; // outside FormationBreakKm (25), so the flight still holds formation when its intro plays
        string lastMusic = "";
        // -noahLayoutTest: after the intro, open UIPlus's HUD layout editor, move our two items, apply, and film the
        // result; the config is put back afterwards.
        bool layoutTest = Environment.GetCommandLineArgs().Any(a => a.Equals("-noahLayoutTest", StringComparison.OrdinalIgnoreCase));
        // -noahSettingsShot: open the F1 settings window on this mod from 26 s to 32 s, to film the settings page.
        bool settingsShot = Environment.GetCommandLineArgs().Any(a => a.Equals("-noahSettingsShot", StringComparison.OrdinalIgnoreCase));
        // -noahDownTest: at 30 s the player is credited with destroying every ace, to see the Squadron Down card and medals.
        bool downTest = Environment.GetCommandLineArgs().Any(a => a.Equals("-noahDownTest", StringComparison.OrdinalIgnoreCase));
        bool chaseView = Arg("-noahView", "").Equals("chase", StringComparison.OrdinalIgnoreCase);
        int layoutStep = 0;
        var keepLayout = (Plugin.ThreatBarX.Value, Plugin.ThreatBarY.Value, Plugin.ThreatBarScale.Value, Plugin.ThreatBarRotation.Value,
            Plugin.HealthBarsX.Value, Plugin.HealthBarsY.Value, Plugin.HealthBarsScale.Value, Plugin.HealthBarsRotation.Value, Plugin.HealthBarsWidth.Value);
        AudioCapture.Begin(Path.Combine(frames, "audio.wav"));
        while (frame < total)
        {
            float t = frame / (float)Fps;
            if (second && t >= 24f)
            {
                second = false;
                var two = Encounters.LaunchTest(Session.LocalAircraft, Session.LocalHQ, TestFlight(airframe, "Second Flight", 3, "low"), 35000f, false, false);
                Log(outDir, $"{clip} t={t:0.0}s: second squadron {(two != null ? "launched" : "failed")}");
            }
            if (downTest && t >= 30f && t < 30.1f) DestroyAces(outDir, clip);
            if (settingsShot && t >= 12f && t < 12.1f) ShowSettings(true);
            if (settingsShot && t >= 12.5f && t < 12.6f) ShowSettings(true, "Aces");
            if (settingsShot && t >= 15f && t < 15.1f) { LoadoutsTest.Add(); ShowSettings(true, "Loadouts"); }
            if (settingsShot && t >= 18f && t < 18.1f) { ShowSettings(false); LoadoutsTest.Remove(); }
            // No map over the picture (the scripted spawn leaves the join screen's map drawn).
            if (frame % 10 == 0) { try { DynamicMap.EnableCanvas(false); } catch { } }
            if (layoutTest)
            {
                if (layoutStep == 0 && t >= 40f) { layoutStep++; Log(outDir, $"{clip} t={t:0.0}s: layout editor {HudLayoutBridge.TestOpen()}"); }
                if (layoutStep == 1 && t >= 42f) { layoutStep++; Log(outDir, $"{clip} t={t:0.0}s: editing {HudLayoutBridge.Editing}; health bars moved"); HudLayoutBridge.TestEdit(false, 0.3f, 0.2f, 1.5f, -10f, 0.45f); Log(outDir, HudLayoutBridge.TestProbe()); }
                if (layoutStep == 2 && t >= 45f) { layoutStep++; HudLayoutBridge.TestEdit(true, 0.7f, 0.6f, 1.4f, 20f, 0f); Log(outDir, $"{clip} t={t:0.0}s: gauge moved; " + HudLayoutBridge.TestProbe()); }
                if (layoutStep == 3 && t >= 48f) { layoutStep++; HudLayoutBridge.TestApplyAndClose(); Log(outDir, $"{clip} t={t:0.0}s: applied, editing {HudLayoutBridge.Editing}; gauge {Plugin.ThreatBarX.Value:0.00},{Plugin.ThreatBarY.Value:0.00} x{Plugin.ThreatBarScale.Value} {Plugin.ThreatBarRotation.Value} deg; bars {Plugin.HealthBarsX.Value:0.00},{Plugin.HealthBarsY.Value:0.00} x{Plugin.HealthBarsScale.Value} {Plugin.HealthBarsRotation.Value} deg width {Plugin.HealthBarsWidth.Value}"); }
            }
            // 0-8 s: the threat gauge fills; 9 s: the squadron is launched at us.
            if (t < 8f && frame % 6 == 0) Encounters.AddThreat(side, player, Plugin.UnlockThreat.Value / 40f, "demo");
            if (!launched && t >= 9f)
            {
                launched = true;
                Log(outDir, $"{clip}: {Encounters.DebugSpawnNow(def)}");
            }
            // -noahView chase: fly it in the chase view (with ArcadeCam and WT Mouse Aim: is mouse aim live there?).
            if (chaseView && frame == Fps) SceneSingleton<CameraStateManager>.i.SwitchState(SceneSingleton<CameraStateManager>.i.chaseState);
            if (chaseView && frame % (Fps * 5) == Fps * 2)
            {
                var owns = HarmonyLib.AccessTools.TypeByName("ArcadeCam.Helpers.WtMouseAimCompatibility");
                Log(outDir, $"{clip} t={t:0}s: view {SceneSingleton<CameraStateManager>.i.currentState?.GetType().Name}, mouse aim in ArcadeCam's chase: {(owns == null ? "no ArcadeCam" : HarmonyLib.AccessTools.Method(owns, "OwnsChase", Type.EmptyTypes).Invoke(null, null))}");
            }
            string m = Music.Describe();
            if (m != lastMusic)
            {
                Log(outDir, $"{clip} t={t:0.0}s: {m}");
                lastMusic = m;
            }
            if (frame % Fps == 0)
                Log(outDir, $"{clip} t={t:0}s: {Encounters.StatusLine()}; intro {(IntroDirector.Playing ? (IntroDirector.CameraCut ? "cinematic" : "card") : IntroDirector.Active ? "waiting" : "idle")}");

            float realBefore = _lastFrameReal; _lastFrameReal = Time.realtimeSinceStartup; if (realBefore <= 0f) realBefore = _lastFrameReal;
            yield return new WaitForEndOfFrame();
            AudioCapture.Frame();
            float hitch = _lastFrameReal - realBefore;
            if (hitch > 0.1f && t > 5f) Log(outDir, $"{clip} t={t:0.0}s: slow frame {hitch * 1000f:0} ms");
            if (!NoVideo)
            {
                if (tex.width != Screen.width || tex.height != Screen.height) tex.Reinitialize(Screen.width, Screen.height);
                tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
                tex.Apply(false);
                try { File.WriteAllBytes(Path.Combine(frames, $"{frame:0000}.jpg"), tex.EncodeToJPG(88)); }
                catch (IOException ex) { Log(outDir, $"{clip}: frame not saved ({ex.Message}); recording without video from here"); _noVideoForced = true; }
            }
            frame++;
            if (Session.LocalAircraft == null && t > 12f)
            {
                Log(outDir, $"{clip}: player aircraft lost at {t:0.0} s");
                total = Mathf.Min(total, frame + Fps * 2);
            }
        }
        AudioCapture.End();
        Time.captureFramerate = 0;
        UnityEngine.Object.Destroy(tex);
        Plugin.SpawnDistanceKm.Value = keepSpawn;
        if (layoutTest)
        {
            (Plugin.ThreatBarX.Value, Plugin.ThreatBarY.Value, Plugin.ThreatBarScale.Value, Plugin.ThreatBarRotation.Value,
                Plugin.HealthBarsX.Value, Plugin.HealthBarsY.Value, Plugin.HealthBarsScale.Value, Plugin.HealthBarsRotation.Value, Plugin.HealthBarsWidth.Value) = keepLayout;
        }
        File.WriteAllText(Path.Combine(frames, "done.txt"), frame.ToString());
    }

    /// <summary>Opens or closes the F1 window; a search, once it is open, narrows it to matching settings.</summary>
    private static void ShowSettings(bool show, string search = null)
    {
        try
        {
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("com.bepis.bepinex.configurationmanager", out var info) || info.Instance == null) return;
            var t = info.Instance.GetType();
            if (search == null) t.GetProperty("DisplayingWindow")?.SetValue(info.Instance, show);
            else t.GetProperty("SearchString")?.SetValue(info.Instance, search);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Settings shot: " + (ex.InnerException ?? ex).Message); }
    }

    /// <summary>Record mode: every ace of the current squadron takes a killing blow credited to the local player.</summary>
    private static void DestroyAces(string outDir, string clip)
    {
        var enc = Encounters.Current;
        var me = Session.LocalAircraft;
        if (enc == null || me == null) { Log(outDir, $"{clip}: down test: no squadron or no player"); return; }
        int n = 0;
        foreach (var m in enc.Members.Where(x => x.Alive && x.Aircraft != null && !x.Aircraft.disabled).ToList())
        {
            try
            {
                m.Aircraft.RecordDamage(me.persistentID, 10000f);
                m.Aircraft.DisableUnit();
                n++;
            }
            catch (Exception ex) { Log(outDir, $"{clip}: down test: {m.Callsign}: {ex.Message}"); }
        }
        Log(outDir, $"{clip}: down test: hit {n} ace(s) for the player");
    }
    /// <summary>Height of the ground (or sea) under a point, by a ray from high above.</summary>
    /// <summary>
    /// -noahTerrainScan: samples the ground every 2 km over +-80 km and logs the 15 most rugged spots (highest relief
    /// within 4 km), for placing low-level terrain scenarios.
    /// </summary>
    private static void TerrainScan(string outDir)
    {
        const int half = 40;
        const float step = 2000f;
        var h = new float[half * 2 + 1, half * 2 + 1];
        for (int i = -half; i <= half; i++)
            for (int j = -half; j <= half; j++)
                h[i + half, j + half] = GroundBelow(new GlobalPosition(i * step, 0f, j * step));
        var spots = new List<(float relief, float mean, int i, int j)>();
        for (int i = 2; i <= half * 2 - 2; i++)
            for (int j = 2; j <= half * 2 - 2; j++)
            {
                float mn = float.MaxValue, mx = float.MinValue, sum = 0f;
                for (int di = -2; di <= 2; di++)
                    for (int dj = -2; dj <= 2; dj++)
                    {
                        float v = h[i + di, j + dj];
                        mn = Mathf.Min(mn, v);
                        mx = Mathf.Max(mx, v);
                        sum += v;
                    }
                if (mn > 5f) spots.Add((mx - mn, sum / 25f, i - half, j - half));
            }
        foreach (var s in spots.OrderByDescending(s => s.relief).Take(15))
            Log(outDir, $"terrain: x {s.i * step:0}, z {s.j * step:0}: relief {s.relief:0} m within 4 km, mean ground {s.mean:0} m, here {h[s.i + half, s.j + half]:0} m");
    }

    /// <summary>Every aircraft: key, role ratings, speeds, and its standard loadouts with what each weapon is rated against.</summary>
    private static void DumpAirframes(Action<string> log)
    {
        static string R(RoleIdentity r) => $"air {r.antiAir:0.##} surf {r.antiSurface:0.##} radar {r.antiRadar:0.##} msl {r.antiMissile:0.##}";
        foreach (var a in Encyclopedia.i.aircraft)
        {
            if (a == null || a.unitPrefab == null) continue;
            bool helo = a.unitPrefab.GetComponentInChildren<HeloControlsFilter>(true) != null;
            var p = a.aircraftParameters;
            log($"AIRFRAME {AirframeChecklist.Key(a)} = {a.unitName}{(helo ? " (helicopter)" : "")}; role {R(a.roleIdentity)}; " +
                $"max {p.maxSpeed * 3.6f:0} km/h, corner {p.cornerSpeed * 3.6f:0} km/h, g {p.aircraftGLimit:0.#}, min radar alt {p.minimumRadarAlt:0} m; " +
                $"allowed for aces: {AirframeChecklist.IsAirframeAllowed(a)}, default: {AirframeChecklist.IsDefaultAirframe(a)}");
            var sets = Loadouts.Stations(a);
            for (int i = 0; i < sets.Length; i++)
                log($"  station '{Loadouts.StationName(sets, i)}' x{sets[i].hardpoints?.Count}: {string.Join(", ", sets[i].weaponOptions.Where(w => w != null).Select(w => $"{Loadouts.WeaponName(w)} [{w.name}] x{w.ammo}"))}");
            if (p.StandardLoadouts == null) continue;
            foreach (var sl in p.StandardLoadouts)
            {
                if (sl?.loadout?.mounts == null) continue;
                var parts = sl.loadout.Weapons().Where(w => w?.info != null).GroupBy(w => w.info)
                    .Select(g => $"{g.Key.weaponName} x{g.Sum(w => Mathf.Max(1, w.ammo))} [{R(g.Key.effectiveness)}" +
                                 $"{(g.Key.bomb ? ", bomb" : "")}{(g.Key.missile ? ", missile" : "")}{(g.Key.gun ? ", gun" : "")}" +
                                 $"{(g.Key.nuclear ? ", NUCLEAR" : "")}, range {g.Key.targetRequirements.maxRange / 1000f:0.#} km" +
                                 $"{(g.Key.targetRequirements.minRadar > 0f ? ", needs radar emission" : "")}{(g.Key.targetRequirements.lineOfSight ? ", LOS" : "")}]");
                log($"  loadout '{sl.Name}'{(sl.disabled ? " (disabled)" : "")}, fuel {sl.FuelRatio:P0}: {string.Join("; ", parts)}");
            }
        }
    }

    /// <summary>A point with sea (ground at or below the water) for 4 km all round it.</summary>
    private static bool TryFindSea(out GlobalPosition at)
    {
        at = default;
        for (float r = 0f; r <= 80000f; r += 4000f)
            for (float x = -r; x <= r; x += 4000f)
                for (float z = -r; z <= r; z += 4000f)
                {
                    if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) < r) continue; // only the ring at this distance
                    bool sea = true;
                    for (int i = -1; i <= 1 && sea; i++)
                        for (int j = -1; j <= 1 && sea; j++)
                            if (GroundBelow(new GlobalPosition(x + i * 4000f, 0f, z + j * 4000f)) > 1f) sea = false;
                    if (!sea) continue;
                    at = new GlobalPosition(x, 3000f, z);
                    return true;
                }
        return false;
    }

    private static float GroundBelow(GlobalPosition at)
    {
        var top = new GlobalPosition(at.x, 15000f, at.z).ToLocalPosition();
        return Physics.Raycast(top, Vector3.down, out var hit, 30000f, ~0, QueryTriggerInteraction.Ignore) ? hit.point.ToGlobalPosition().y : 0f;
    }

    private static AircraftDefinition FindAirframe(string name) =>
        Encyclopedia.i.aircraft.FirstOrDefault(a => a != null && a.unitPrefab != null &&
            (a.unitName ?? "").IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);

    private static IEnumerator RunScenario(Scenario sc, int index, AircraftDefinition aceFrame, AircraftDefinition banditFrame,
        FactionHQ banditHQ, string outDir, int tierOverride = -1)
    {
        bool baseline = tierOverride == 0;
        string clip = $"{index:00}-{sc.Name}" + (tierOverride == 0 ? "-baseline" : tierOverride > 0 ? $"-tier{tierOverride}" : "");
        HideUi();
        int defencesBefore = PostStall.DefencesFlown, attacksBefore = PostStall.AttacksFlown, huntsBefore = PostStall.HuntsFlown, ripostesBefore = PostStall.RipostesFired;
        int pullUpsBefore = PostStall.PullUps;
        int masksBefore = TerrainTactics.MaskRuns, hiddenBefore = TerrainTactics.MaskHidden, baitsBefore = PostStall.BaitsFlown, baitKillsBefore = PostStall.BaitKills;

        // The ace, somewhere different each time near the middle of the map, at about 4 km.
        var def = new SquadronDef
        {
            Squadron = "Test Aces",
            Aircraft = new List<string> { AirframeChecklist.Key(aceFrame) },
            Tier = tierOverride > 0 ? tierOverride : sc.Tier,
            Naming = "classic",
            Members = Enumerable.Range(1, Mathf.Max(1, sc.Aces)).Select(i => new MemberDef { Callsign = $"Ace {i}", Name = i == 1 ? "Test Pilot" : null, Lead = i == 1,
                Role = Variants.Entries(sc.MemberRoles ?? "").ElementAtOrDefault(i - 1) }).ToList(),
            Mission = sc.Mission,
            Formation = "echelonright",
        };
        var anchor = sc.At.HasValue ? new GlobalPosition(sc.At.Value.x, 3000f, sc.At.Value.y) : new GlobalPosition(index * 5000f - 12000f, 3000f, index * 3500f - 9000f);
        Vector3? aceHeading = sc.Heading;
        GlobalPosition? seaArea = null;
        if (sc.TestBed == "fleet")
        {
            // The fleet on open sea, the aces 25 km off it heading for it.
            if (TryFindSea(out var sea))
            {
                seaArea = new GlobalPosition(sea.x, 0f, sea.z);
                Vector3 dir = Quaternion.AngleAxis(index * 47f, Vector3.up) * Vector3.forward;
                anchor = new GlobalPosition(sea.x, 3000f, sea.z) - dir * 25000f;
                aceHeading = dir;
            }
            else Log(outDir, $"{clip}: no open sea found for the fleet");
        }
        if (sc.OverSea)
        {
            if (TryFindSea(out var sea)) anchor = sea;
            else Log(outDir, $"{clip}: no open sea found, starting over land");
        }
        if (sc.AltitudeAgl > 0f)
        {
            float ground = Mathf.Max(0f, GroundBelow(anchor)); // over the sea the ray finds the seabed
            anchor = new GlobalPosition(anchor.x, ground + sc.AltitudeAgl, anchor.z);
            Log(outDir, $"{clip}: ground {ground:0} m, starting {sc.AltitudeAgl:0} m above it");
        }
        AceSpawner.TestAltitude = sc.AltitudeAgl > 0f ? anchor.y : null;
        PostStall.StagingHold = sc.ForceKulbitWithin > 0f;
        PostStall.StagedSnapSeconds = sc.BanditNoFlares ? 2.2f : 0f;
        if (aceHeading.HasValue) AceSpawner.Placement = (-aceHeading.Value, false);
        var enc = Encounters.LaunchForTest(def, anchor, banditHQ, sc.AceSpeed);
        AceSpawner.Placement = null;
        AceSpawner.TestAltitude = null;
        if (enc == null || enc.Members.Count == 0)
        {
            Log(outDir, $"{clip}: ace spawn failed");
            yield break;
        }
        _ace = enc.Members[0].Aircraft;
        if (sc.Support)
        {
            var support = Encounters.LaunchSupportForTest(18000f);
            Log(outDir, support == null ? $"{clip}: support flight failed to launch" : $"{clip}: support {support.SquadronName} tier {support.Tier}, {support.Members.Count} aces " +
                $"({string.Join(", ", support.Members.Select(m => m.Aircraft.definition.unitName))})");
        }
        if (sc.Mission != null)
        {
            var area = seaArea ?? new GlobalPosition(sc.GroundAt.x, 0f, sc.GroundAt.y);
            if (sc.TestBed == "fleet") enc.MissionUnit = GroundTest.BuildFleet(area, banditHQ, line => Log(outDir, line));
            else if (sc.TestBed == "convoy") GroundTest.BuildConvoy(area, banditHQ, enc.EnemyHQ, line => Log(outDir, line));
            else GroundTest.Build(area, banditHQ, enc.EnemyHQ, line => Log(outDir, line));
            enc.MissionPoint = area;
            enc.MissionName = "the test area";
            Log(outDir, $"{clip}: mission {enc.Mission}, roles {string.Join(", ", enc.Members.Select(m => $"{m.Callsign} {Roles.Describe(m.Role)}"))}; " +
                        $"target area {(area - _ace.GlobalPosition()).magnitude / 1000f:0} km ahead; {GroundTest.Census()}");
        }
        if (baseline)
        {
            // Same place, heading and speed; a plain AI jet instead of the ace.
            var at = _ace.GlobalPosition();
            var heading = _ace.transform.rotation;
            float speed0 = _ace.rb != null ? _ace.rb.velocity.magnitude : sc.AceSpeed;
            var side = enc.EnemyHQ;
            Encounters.DespawnActiveForTest();
            enc = null;
            yield return null;
            _ace = AceSpawner.SpawnPlain(aceFrame, side, at, heading, speed0, "Baseline");
            if (_ace == null) { Log(outDir, $"{clip}: baseline spawn failed"); yield break; }
            yield return new WaitForSeconds(0.2f);
        }
        foreach (var m in enc?.Members ?? new List<AceMember>())
        {
            if (m.Aircraft == null) continue;
            if (sc.Fuel >= 0f)
                foreach (var tank in m.Aircraft.GetFuelTanks()) tank.Refuel(sc.Fuel);
            if (sc.EmptyWeapons && m.Aircraft.weaponStations != null)
                foreach (var st in m.Aircraft.weaponStations) if (st != null && !st.Cargo) st.Ammo = 0;
        }
        var profile = AirframeProfiles.For(_ace);
        if (profile != null) Log(outDir, $"{clip}: {profile.Name} flies as {profile.Style} ({(profile.Measured ? "measured" : "estimated")}). {profile.Notes}");

        // The bandit, placed in the ace's frame.
        Vector3 fwd = _ace.transform.forward;
        fwd.y = 0f;
        fwd.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        Transform anchorAce = sc.BanditNearWingman && enc != null && enc.Members.Count > 1 ? enc.Members[1].Aircraft.transform : _ace.transform;
        Vector3 pos = anchorAce.position + right * sc.BanditOffset.x + Vector3.up * sc.BanditOffset.y + fwd * sc.BanditOffset.z;
        Quaternion rot = Quaternion.LookRotation(Quaternion.AngleAxis(sc.BanditYaw, Vector3.up) * fwd, Vector3.up);
        // -noahDuel: the bandit is a tier-3 ace too (skill, flares, and every ace behaviour), for ace-against-ace tests.
        bool duel = Environment.GetCommandLineArgs().Any(a => a.Equals("-noahDuel", StringComparison.OrdinalIgnoreCase));
        _bandit = AceSpawner.SpawnPlain(banditFrame, banditHQ, pos.ToGlobalPosition(), rot, sc.BanditSpeed, "Bandit", duel ? 2.5f : 2f);
        if (_bandit == null)
        {
            Log(outDir, $"{clip}: bandit spawn failed");
            Encounters.DespawnActiveForTest();
            yield break;
        }
        if (duel && _bandit != null)
        {
            AceFlight.BoostFlares(_bandit, Plugin.FlareMultiplier.Value);
            Encounters.TestAces[_bandit] = 3;
            LossLog.Track(_bandit);
        }
        if (sc.BanditGunsOnly && _bandit != null && _bandit.weaponStations != null)
            foreach (var st in _bandit.weaponStations) if (st != null && !st.Cargo && !(st.WeaponInfo?.gun ?? false)) st.Ammo = 0;
        if (sc.BanditNoFlares)
            foreach (var ej in _bandit.GetComponentsInChildren<FlareEjector>(true)) ej.ammo = 0;
        Encounters.TestTarget = _bandit;
        var banditMates = new List<Aircraft>();
        for (int i = 0; i < sc.BanditWingmen; i++)
        {
            Vector3 off = right * (i % 2 == 0 ? 1500f : -1500f) - fwd * 0f + Vector3.up * 200f * i - (Quaternion.AngleAxis(sc.BanditYaw, Vector3.up) * fwd) * 600f * (i / 2 + 1);
            var mate = AceSpawner.SpawnPlain(banditFrame, banditHQ, (pos + off).ToGlobalPosition(), rot, sc.BanditSpeed, $"Bandit {i + 2}", 2f);
            if (mate == null) continue;
            banditMates.Add(mate);
            try { (enc?.EnemyHQ ?? _ace.NetworkHQ)?.RpcUpdateTrackingInfo(mate.persistentID); } catch { /* tracking only */ }
        }
        if (banditMates.Count > 0) Log(outDir, $"{clip}: bandit has {banditMates.Count} wingmen");
        // Both sides know where the other is from the start.
        try
        {
            banditHQ.RpcUpdateTrackingInfo(_ace.persistentID);
            (enc?.EnemyHQ ?? _ace.NetworkHQ)?.RpcUpdateTrackingInfo(_bandit.persistentID);
        }
        catch (Exception ex) { Log(outDir, "tracking update failed: " + ex.Message); }

        // Count missiles fired at the ace.
        var missiles = new List<Missile>();
        var mw = _ace.GetMissileWarningSystem();
        Action<MissileWarning.OnMissileWarning> onWarn = e =>
        {
            if (e.missile != null && !missiles.Contains(e.missile))
            {
                missiles.Add(e.missile);
                Log(outDir, $"{clip}: missile fired at the ace, {Vector3.Distance(e.missile.transform.position, _ace.transform.position):0} m out");
            }
        };
        if (mw != null) mw.onMissileWarning += onWarn;

        Log(outDir, $"{clip}: expect {sc.Expect}. Ace {_ace.speed * 3.6f:0} km/h at {_ace.radarAlt:0} m, bandit {Vector3.Distance(_ace.transform.position, _bandit.transform.position):0} m away.");
        EnsureCamera();

        string frames = Path.Combine(outDir, clip);
        Directory.CreateDirectory(frames);
        Time.captureFramerate = Fps;
        float seconds = duel ? Mathf.Max(sc.Seconds, 90f) : sc.Seconds;
        float banditDownAt = -1f;
        int total = Mathf.RoundToInt(seconds * Fps);
        int frame = 0;
        float onNose = 0f, onTail = 0f; // seconds the ace had the bandit near its nose / the bandit had the ace near its nose
        float onGun = 0f, behindTime = 0f, turnSum = 0f; // bandit within 5 deg and 2 km; bandit behind within 3 km, and the ace's heading change over that time
        int bulletHits = 0;
        Vector3 lastVel = Vector3.zero;
        var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        string lostAt = null;
        string lastNear = null;
        float minSeparation = float.MaxValue;
        string minSepAt = "";
        // Every hit the ace takes, so a loss can be told apart: missile blast, bullets, the ground, or its own g.
        var hits = new List<string>();
        float clipStart = 0f;
        var hooked = new List<(UnitPart part, Action<UnitPart.OnApplyDamage> handler)>();
        if (_ace.partLookup != null)
            foreach (var part in _ace.partLookup)
            {
                if (part == null) continue;
                var p = part;
                Action<UnitPart.OnApplyDamage> h = e =>
                {
                    if (e.pierceDamage + e.blastDamage + e.fireDamage + e.impactDamage < 0.01f && !e.detached) return;
                    if (e.pierceDamage >= 0.5f) bulletHits++;
                    hits.Add($"t={Time.time - clipStart:0.0}s {p.name}: pierce {e.pierceDamage:0.#} blast {e.blastDamage:0.#} fire {e.fireDamage:0.#} impact {e.impactDamage:0.#}, hp {e.hitPoints:0}{(e.detached ? ", DETACHED" : "")}" +
                             $" (g {(_ace != null ? _ace.gForce : 0f):0.0}, bandit {(_ace != null && _bandit != null ? Vector3.Distance(_ace.transform.position, _bandit.transform.position) : 0f):0} m)");
                    if (hits.Count > 12) hits.RemoveAt(0);
                };
                p.onApplyDamage += h;
                hooked.Add((p, h));
            }
        clipStart = Time.time;
        bool forcedKulbit = false, stagedShot = false;
        float closestPass = float.MaxValue, lowestAlt = float.MaxValue;
        bool banditRemoved = false;
        float lowestAny = float.MaxValue;
        AudioCapture.Begin(Path.Combine(frames, "audio.wav"));
        while (frame < total)
        {
            EnsureCamera();
            if (frame % 60 == 0) HideUi();
            if (sc.Mission != null && frame % (Fps * 10) == Fps)
            {
                GroundTest.Reveal(banditHQ, enc?.EnemyHQ);
                Log(outDir, $"{clip} t={frame / Fps}s ground: {GroundTest.Census()} (moving {GroundTest.MeanSpeed():0} km/h); " + string.Join("; ", (enc?.Members ?? new List<AceMember>()).Select(m =>
                    m.Aircraft == null || m.Aircraft.disabled ? $"{m.Callsign} down" :
                    $"{m.Callsign} {Roles.Describe(m.Role)} {m.Aircraft.radarAlt:0} m, {(m.Aircraft.GlobalPosition() - enc.MissionPoint).magnitude / 1000f:0.0} km out" +
                    $"{(Encounters.IsEgressing(m.Aircraft) ? ", leaving" : "")}, {AceTargetName(m.Aircraft)}")));
            }
            bool aceUp = _ace != null && !_ace.disabled;
            if (aceUp && _ace.radarAlt < lowestAlt) lowestAlt = _ace.radarAlt;
            foreach (var m in enc?.Members ?? new List<AceMember>())
                if (m.Aircraft != null && !m.Aircraft.disabled && m.Aircraft.radarAlt < lowestAny) lowestAny = m.Aircraft.radarAlt;
            if (sc.KillBanditAfter > 0f && !banditRemoved && frame >= sc.KillBanditAfter * Fps)
            {
                banditRemoved = true;
                Log(outDir, $"{clip}: bandit removed at t={frame / (float)Fps:0.0}s");
                Encounters.TestTarget = null;
                Despawn(_bandit);
                _bandit = null;
            }
            if (sc.ForceKulbitWithin > 0f && !forcedKulbit && aceUp && _bandit != null && !_bandit.disabled &&
                Vector3.Distance(_ace.transform.position, _bandit.transform.position) < sc.ForceKulbitWithin)
            {
                forcedKulbit = true;
                PostStall.StagingHold = false;
                Log(outDir, $"{clip}: staged {sc.Staged} at t={frame / (float)Fps:0.0}s, bandit {Vector3.Distance(_ace.transform.position, _bandit.transform.position):0} m behind, ace {_ace.radarAlt:0} m up: {PostStall.Force(sc.Staged, 700f)}");
            }
            if (aceUp && _bandit != null && !_bandit.disabled)
            {
                float sep = Vector3.Distance(_ace.transform.position, _bandit.transform.position);
                if (forcedKulbit && sep < closestPass) closestPass = sep;
                // Staged shot: as the flipping nose crosses the bandit, an IR missile into it.
                if (sc.BanditNoFlares && forcedKulbit && !stagedShot && sep > 350f && sep < 1500f &&
                    Vector3.Angle(_ace.transform.forward, _bandit.transform.position - _ace.transform.position) < 35f && PostStall.Describe(_ace).Contains("Kulbit"))
                {
                    var station = _ace.weaponStations.FirstOrDefault(st => st?.WeaponInfo != null && st.Ammo > 0 &&
                        AceSpawner.IsAirToAirMissile(st.WeaponInfo) && !AceSpawner.IsRadarMissile(st.WeaponInfo));
                    if (station != null)
                    {
                        stagedShot = true;
                        var wm = _ace.weaponManager;
                        wm.ClearTargetList();
                        wm.AddTargetList(_bandit);
                        wm.SetActiveStation(station.Number);
                        wm.Fire();
                        Log(outDir, $"{clip}: staged shot at t={frame / (float)Fps:0.0}s, {station.WeaponInfo.weaponName} at {sep:0} m, still in the {sc.Staged} ({PostStall.Describe(_ace)})");
                    }
                }
            }
            _missile = aceUp
                ? missiles.Where(m => m != null && !m.disabled)
                          .OrderBy(m => Vector3.Distance(m.transform.position, _ace.transform.position))
                          .FirstOrDefault(m => Vector3.Distance(m.transform.position, _ace.transform.position) < 2500f)
                : null;

            // Closest any two aces of the flight come (formation-break collisions).
            if (enc != null && enc.Members.Count > 1)
                for (int i = 0; i < enc.Members.Count; i++)
                    for (int j = i + 1; j < enc.Members.Count; j++)
                    {
                        var x = enc.Members[i].Aircraft; var y = enc.Members[j].Aircraft;
                        if (x == null || y == null || x.disabled || y.disabled) continue;
                        float sep = Vector3.Distance(x.transform.position, y.transform.position);
                        if (sep < minSeparation) { minSeparation = sep; minSepAt = $"{enc.Members[i].Callsign}/{enc.Members[j].Callsign} at t={frame / (float)Fps:0.0}s"; }
                    }

            if (aceUp && _bandit != null && !_bandit.disabled)
            {
                Vector3 toBandit = _bandit.transform.position - _ace.transform.position;
                float dist = toBandit.magnitude;
                float banditOffAceNose = Vector3.Angle(_ace.transform.forward, toBandit);
                float aceOffBanditNose = Vector3.Angle(_bandit.transform.forward, -toBandit);
                float dt = 1f / Fps;
                if (banditOffAceNose < 30f && dist < 4000f) onNose += dt;
                if (aceOffBanditNose < 30f && dist < 4000f) onTail += dt;
                if (aceOffBanditNose < 5f && dist < 2000f) onGun += dt;
                Vector3 aceVel = _ace.rb != null ? _ace.rb.velocity : Vector3.zero;
                if (banditOffAceNose > 110f && dist < 3000f && lastVel.sqrMagnitude > 1f) { behindTime += dt; turnSum += Vector3.Angle(lastVel, aceVel); }
                lastVel = aceVel;
                if (frame % Fps == 0)
                    Log(outDir, $"{clip} t={frame / Fps,2}s: {dist,5:0} m, bandit {banditOffAceNose,3:0} deg off the ace's nose, ace {aceOffBanditNose,3:0} deg off the bandit's nose, " +
                                $"ace {_ace.speed * 3.6f,4:0} km/h {_ace.radarAlt,5:0} m hp {SquadronHealth.Health(_ace) * 100f:0}%, {PostStall.Describe(_ace)}" +
                                (_missile != null ? $", missile {Vector3.Distance(_missile.transform.position, _ace.transform.position):0} m" : "") +
                                FormationNote(enc) + (AceTactics.Dark(enc) ? ", DARK" : "") + (Encounters.IsRetreating(_ace) ? ", RETREATING" : ""));
                if (frame % Fps == 0) Log(outDir, $"{clip}   probe: {Probe(missiles)}");
            }
            // The last thing near the ace before it went: which missile, how close, how fast it was closing.
            if (aceUp)
            {
                foreach (var m in missiles)
                {
                    if (m == null || m.disabled) continue;
                    float d = Vector3.Distance(m.transform.position, _ace.transform.position);
                    if (d < 1500f) lastNear = $"{m.GetSeekerType()} missile {d:0} m out, closing {-Vector3.Dot((m.rb != null ? m.rb.velocity : Vector3.zero) - _ace.rb.velocity, (m.transform.position - _ace.transform.position).normalized):0} m/s, at t={frame / (float)Fps:0.0}s";
                }
            }

            yield return new WaitForEndOfFrame();
            AudioCapture.Frame();
            if (!NoVideo)
            {
                if (tex.width != Screen.width || tex.height != Screen.height) tex.Reinitialize(Screen.width, Screen.height);
                tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
                tex.Apply(false);
                File.WriteAllBytes(Path.Combine(frames, $"{frame:0000}.jpg"), tex.EncodeToJPG(88));
            }
            frame++;
            if (lostAt == null && (_ace == null || _ace.disabled))
            {
                lostAt = $"ace lost at {frame / (float)Fps:0.0} s";
                Log(outDir, $"{clip}: ace lost; last missile close to it: {lastNear ?? "none within 1.5 km"}");
                string pilot = "?";
                try { var pl = _ace?.pilots != null && _ace.pilots.Length > 0 ? _ace.pilots[0] : null; pilot = pl == null ? "none" : pl.dead ? "dead" : pl.ejected ? "ejected" : "alive"; } catch { /* gone */ }
                Log(outDir, $"{clip}: pilot {pilot}; last hits: {(hits.Count > 0 ? string.Join(" | ", hits) : "none recorded")}");
                total = Mathf.Min(total, frame + Fps); // a second of the aftermath
            }
            if (duel && banditDownAt < 0f && (_bandit == null || _bandit.disabled))
            {
                banditDownAt = frame / (float)Fps;
                Log(outDir, $"{clip}: bandit down at {banditDownAt:0.0} s");
                total = Mathf.Min(total, frame + Fps);
            }
        }
        AudioCapture.End();
        Time.captureFramerate = 0;
        UnityEngine.Object.Destroy(tex);
        if (mw != null) mw.onMissileWarning -= onWarn;
        foreach (var (part, handler) in hooked) if (part != null) part.onApplyDamage -= handler;

        PostStall.StagingHold = false;
        {
            var states = new List<string>();
            foreach (var m in enc?.Members ?? new List<AceMember>())
            {
                var ac = m.Aircraft;
                string st;
                try
                {
                    var pl = ac != null && ac.pilots != null && ac.pilots.Length > 0 ? ac.pilots[0] : null;
                    st = ac == null ? "gone" : pl == null ? "no pilot" : pl.ejected ? "EJECTED" : pl.dead ? "dead" : ac.disabled ? "down" :
                         $"{pl.currentState?.GetType().Name ?? "no AI state"}{(Encounters.IsEgressing(ac) ? ", egressing" : "")}, {ac.radarAlt:0} m";
                }
                catch { st = "?"; }
                states.Add($"{m.Callsign}: {st}");
            }
            Log(outDir, $"{clip}: at the end {string.Join("; ", states)}. Lowest the lead got: {lowestAlt:0} m, any ace {lowestAny:0} m; ground-rush pull-ups {PostStall.PullUps - pullUpsBefore}.");
        }
        if (forcedKulbit) Log(outDir, $"{clip}: closest pass after the {sc.Staged} {closestPass:0} m; ace lowest {lowestAlt:0} m above the ground");
        Log(outDir, $"{clip} RESULT: {(lostAt ?? "lead survived")}, aces alive {(enc != null ? enc.AliveCount : _ace != null && !_ace.disabled ? 1 : 0)}/{(enc != null ? enc.Members.Count : 1)}; offensive manoeuvres {PostStall.AttacksFlown - attacksBefore}, " +
                    $"defensive {PostStall.DefencesFlown - defencesBefore}, hunts {PostStall.HuntsFlown - huntsBefore}, ripostes {PostStall.RipostesFired - ripostesBefore}; missiles fired at the ace {missiles.Count}; " +
                    $"ace had the bandit within 30 deg of its nose for {onNose:0.0} s, bandit had the ace for {onTail:0.0} s (gun solution, 5 deg inside 2 km: {onGun:0.0} s); " +
                    $"with the bandit behind inside 3 km for {behindTime:0.0} s the ace turned {(behindTime > 0f ? turnSum / behindTime : 0f):0.0} deg/s on average; bullet hits taken {bulletHits}; " +
                    $"terrain: masking {TerrainTactics.MaskRuns - masksBefore} (hidden at the end {TerrainTactics.MaskHidden - hiddenBefore}), baits {PostStall.BaitsFlown - baitsBefore} (pursuers into the ground {PostStall.BaitKills - baitKillsBefore}); " +
                    $"bandit {(_bandit == null || _bandit.disabled ? "down" : "alive")}." +
                    (minSeparation < float.MaxValue ? $" Closest two aces came: {minSeparation:0} m ({minSepAt})." : ""));
        File.WriteAllText(Path.Combine(frames, "done.txt"), frame.ToString());

        if (sc.Support) Log(outDir, $"{clip} FLIGHTS: {Encounters.FlightsSummary()}");
        if (sc.Mission != null)
        {
            Log(outDir, $"{clip} GROUND RESULT: {GroundTest.Census()}");
            GroundTest.Clear();
        }
        Encounters.TestTarget = null;
        Encounters.TestAces.Clear();
        Encounters.DespawnActiveForTest();
        if (baseline) Despawn(_ace);
        Despawn(_bandit);
        foreach (var mate in banditMates) if (mate != null) Despawn(mate);
        _ace = _bandit = null;
        _missile = null;
    }

    private static string AceTargetName(Aircraft a)
    {
        try
        {
            var state = a.pilots != null && a.pilots.Length > 0 ? a.pilots[0]?.currentState : null;
            return state is AIPilotCombatModes cm ? (AiTarget(cm) is { } t ? "on " + t.unitName : "no target") : state?.GetType().Name ?? "no pilot";
        }
        catch { return "?"; }
    }

    private static readonly HarmonyLib.AccessTools.FieldRef<AIPilotCombatModes, Unit> AiTarget =
        HarmonyLib.AccessTools.FieldRefAccess<AIPilotCombatModes, Unit>("currentTarget");

    /// <summary>Diagnostics: missiles in the air at the ace, the ace's own AI target and shots left, radar.</summary>
    private static string Probe(List<Missile> missiles)
    {
        var parts = new List<string>();
        foreach (var m in missiles)
        {
            if (m == null || m.disabled) continue;
            Vector3 rel = m.transform.position - _ace.transform.position;
            float closing = -Vector3.Dot((m.rb != null ? m.rb.velocity : Vector3.zero) - _ace.rb.velocity, rel.normalized);
            parts.Add($"{m.GetSeekerType()} {rel.magnitude:0} m closing {closing:0} ({Vector3.Angle(_ace.transform.forward, rel):0} deg off nose)");
        }
        string target = "?";
        try
        {
            var state = _ace.pilots != null && _ace.pilots.Length > 0 ? _ace.pilots[0]?.currentState : null;
            target = state is AIPilotCombatModes cm ? (AiTarget(cm) is { } t ? t.unitName : "none") : state?.GetType().Name ?? "no pilot";
        }
        catch { /* unknown */ }
        int aceMsl = 0, banditMsl = 0;
        foreach (var s in _ace.weaponStations ?? new List<WeaponStation>()) if (s?.WeaponInfo != null && s.WeaponInfo.missile && !s.WeaponInfo.bomb) aceMsl += s.Ammo;
        foreach (var s in _bandit?.weaponStations ?? new List<WeaponStation>()) if (s?.WeaponInfo != null && s.WeaponInfo.missile && !s.WeaponInfo.bomb) banditMsl += s.Ammo;
        return $"ace AI target {target}, radar {(_ace.radar != null && _ace.radar.activated ? "on" : "off")}, missiles ace {aceMsl} / bandit {banditMsl}" +
               (parts.Count > 0 ? "; inbound: " + string.Join("; ", parts) : "");
    }

    /// <summary>Slot errors of the wingmen while the flight holds formation.</summary>
    private static string FormationNote(ActiveEncounter enc)
    {
        if (enc == null || !enc.FormationHeld || enc.Members.Count < 2) return "";
        var parts = new List<string>();
        foreach (var m in enc.Members)
        {
            if (m.Lead || !m.Alive || m.Aircraft == null) continue;
            if (!Encounters.TryGetFormationSlot(m.Aircraft, out var leader, out var offset)) continue;
            var slot = Formations.SlotPosition(leader.GlobalPosition(), Formations.FlatForward(leader, leader.transform.forward), offset);
            parts.Add($"{(slot - m.Aircraft.GlobalPosition()).magnitude:0}(thr {m.Aircraft.GetInputs().throttle:0.00} brk {m.Aircraft.GetInputs().brake:0.0} aoa {Mathf.Atan2(-m.Aircraft.transform.InverseTransformDirection(m.Aircraft.rb.velocity).y, m.Aircraft.transform.InverseTransformDirection(m.Aircraft.rb.velocity).z) * Mathf.Rad2Deg:0}, {m.Aircraft.speed * 3.6f:0}, {m.Aircraft.radarAlt:0} m)");
        }
        var lead = enc.LeadMember?.Aircraft;
        string leadNote = lead != null ? $"; lead thr {lead.GetInputs().throttle:0.00} {lead.speed * 3.6f:0} km/h, state {lead.pilots?[0]?.currentState?.GetType().Name}" : "";
        return parts.Count > 0 ? $", formation slot errors {string.Join("/", parts)} m{leadNote}" : "";
    }

    private static void Despawn(Aircraft a)
    {
        if (a == null) return;
        try
        {
            var objects = NetworkManagerNuclearOption.i?.ServerObjectManager;
            if (objects != null && a.Identity != null) objects.Destroy(a.Identity, true);
            else UnityEngine.Object.Destroy(a.gameObject);
        }
        catch { /* gone already */ }
    }

    private static void Log(string dir, string line)
    {
        Plugin.Log.LogInfo("Record mode: " + line);
        try { File.AppendAllText(Path.Combine(dir, "record-log.txt"), $"[{DateTime.Now:HH:mm:ss}] {line}\n"); }
        catch { /* logging only */ }
    }

    /// <summary>The game's menus and HUD stay out of the footage.</summary>
    private static void HideUi()
    {
        foreach (var canvas in UnityEngine.Object.FindObjectsOfType<Canvas>())
            if (canvas != null && canvas.isRootCanvas) canvas.enabled = false;
    }

    private static void EnsureCamera()
    {
        var cam = SceneSingleton<CameraStateManager>.i;
        if (cam != null && cam.currentState != Camera) cam.SwitchState(Camera);
    }

    /// <summary>
    /// Two-shot: looks across the line between the ace and its opponent (the missile once it is close, else the
    /// bandit), far enough back to frame both, with the side and distance smoothed so it does not jump.
    /// </summary>
    private sealed class TwoShotCamera : CameraBaseState
    {
        private Vector3 _side = Vector3.right;
        private float _dist = 80f;
        private bool _primed;

        public override void EnterState(CameraStateManager cam)
        {
            CameraStateManager.cameraMode = CameraMode.free; // no 3D cockpit HUD in the picture
            cam.cameraPivot.SetParent(Datum.origin);
            cam.transform.SetParent(cam.cameraPivot);
            cam.transform.localPosition = Vector3.zero;
            cam.cameraVelocity = Vector3.zero;
            cam.mainCamera.nearClipPlane = 1f;
            _primed = false;
            try { FlightHud.EnableCanvas(enable: false); } catch { /* no HUD yet */ }
        }

        public override void LeaveState(CameraStateManager cam) { }

        public override void FixedUpdateState(CameraStateManager cam) { }
        public override void ChangeState(CameraStateManager cam) { } // the switch-view key: this camera ignores it

        /// <summary>-noahCam two (default) | ace (chase behind the ace's flight path) | victim (behind the bandit, on the ace).</summary>
        internal static readonly string Mode = Arg("-noahCam", "two").ToLowerInvariant();
        private Vector3 _vel = Vector3.forward;
        private Vector3 _lookSm = Vector3.forward;

        private void Chase(CameraStateManager cam, Unit subject, Unit target, float back, float up)
        {
            Vector3 p = subject.transform.position;
            float size = Mathf.Max(subject.definition.length, subject.definition.width, 10f);
            Vector3 v = subject.rb != null && subject.rb.velocity.sqrMagnitude > 25f ? subject.rb.velocity.normalized : subject.transform.forward;
            float k = _primed ? 1f - Mathf.Exp(-Time.deltaTime * 3f) : 1f;
            _vel = Vector3.Slerp(_vel, v, k).normalized; // along the flight path, smoothed: the jet can flip in front of us
            Vector3 camPos = p - _vel * size * back + Vector3.up * size * up;
            Vector3 want = (p + _vel * size * 6f) - camPos;
            if (target != null)
            {
                Vector3 toT = target.transform.position - camPos;
                if (Vector3.Dot(toT.normalized, _vel) > 0.2f && toT.magnitude < 3000f) want = Vector3.Lerp(want.normalized, toT.normalized, 0.45f);
            }
            _lookSm = _primed ? Vector3.Slerp(_lookSm, want.normalized, k).normalized : want.normalized;
            _primed = true;
            cam.cameraPivot.localPosition = camPos.ToGlobalPosition().AsVector3();
            cam.transform.localPosition = Vector3.zero;
            cam.transform.rotation = Quaternion.LookRotation(_lookSm, Vector3.up);
            cam.mainCamera.fieldOfView = 62f;
            cam.cameraVelocity = Vector3.zero;
        }

        public override void UpdateState(CameraStateManager cam)
        {
            if (Mode == "ace" && _ace != null && !_ace.disabled) { Chase(cam, _ace, null, 3.4f, 0.75f); return; }
            if (Mode == "victim" && _bandit != null) { Chase(cam, _bandit, _ace, 2.6f, 0.55f); return; }
            var a = _ace;
            if (a == null || a.disabled) return;
            Vector3 p = a.transform.position;
            float size = Mathf.Max(a.definition.length, a.definition.width, 10f);
            Unit other = _missile != null && !_missile.disabled ? _missile : _bandit != null && !_bandit.disabled ? _bandit : null;

            // Over the shoulder: behind the ace on the far side from its opponent, looking past it at the opponent,
            // so the ace stays big in the foreground with the bandit, missiles and flares beyond it.
            Vector3 toOther = other != null ? other.transform.position - p : Formations.FlatForward(a, a.transform.forward);
            Vector3 dir = toOther.sqrMagnitude > 1f ? toOther.normalized : a.transform.forward;
            float k = _primed ? 1f - Mathf.Exp(-Time.deltaTime * 2f) : 1f;
            _side = Vector3.Slerp(_side, dir, k).normalized; // _side holds the smoothed look direction here
            _primed = true;
            Vector3 look = _side;
            Vector3 across = Vector3.Cross(Vector3.up, look);
            if (across.sqrMagnitude < 1e-3f) across = a.transform.right;
            across.Normalize();

            Vector3 camPos = p - look * size * 4.5f + Vector3.up * size * 1.1f + across * size * 1.4f;
            cam.cameraPivot.localPosition = camPos.ToGlobalPosition().AsVector3();
            cam.transform.localPosition = Vector3.zero;
            Vector3 aim = p + look * size * 8f;
            cam.transform.rotation = Quaternion.LookRotation((aim - cam.transform.position).normalized, Vector3.up);
            cam.mainCamera.fieldOfView = 60f;
            cam.cameraVelocity = Vector3.zero;
        }
    }
}
