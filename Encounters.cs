using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using NuclearOption.Networking;
using UnityEngine;

namespace NOAcesHigh;

internal sealed class AceMember
{
    public Aircraft Aircraft;
    /// <summary>The pilot as the squadron's file (or the mod) made them: their own lines and personality.</summary>
    public MemberDef Def;
    /// <summary>On a client's copy of an encounter: the aircraft's PersistentID, resolved as it arrives.</summary>
    public uint NetId;
    public string Callsign;
    public string PilotName;
    public bool Lead;
    public AceRole Role;
    /// <summary>The squadron is there for this aircraft: lose it and the squadron is beaten (Convoy).</summary>
    public bool Vital;
    public ConvoyPost Post;
    /// <summary>The load it came with, out of several (Packages).</summary>
    public PackageDef Package;
    /// <summary>A drone its carrier dropped (Carrier): it fights on its own, not as an escort.</summary>
    public bool Launched;
    public bool Alive = true;
}

internal sealed class ActiveEncounter
{
    public SquadronDef Def;
    /// <summary>Identifies the encounter to clients (NetSync).</summary>
    public int NetId;
    public EmblemShape Shape;
    /// <summary>On a client: the look the host sent, when it is not the one the name gives (LiveryLooks).</summary>
    public LiverySpec Look;
    public bool FromHost;
    /// <summary>On a client: numbers the host sent, by callsign.</summary>
    public Dictionary<string, int> Numbers;
    /// <summary>The aces' side (EnemyHQ) as BDF / PALA.</summary>
    public Side Side;
    /// <summary>The side being hunted, and the pilot the aces are after (re-picked if that pilot stops flying).</summary>
    public FactionHQ TargetHQ;
    public AceMission Mission;
    public GlobalPosition MissionPoint;
    public string MissionName = "";
    /// <summary>Rivalry: how many times this squadron had fought before this launch, and a pilot it lost then (Rivals).</summary>
    public int PriorMeetings;
    public string PriorFallen, PriorOutcome;
    /// <summary>What the radio remembers about this encounter (RadioDirector).</summary>
    public RadioState Radio;
    /// <summary>Not a real one: the radio's test bench. No aircraft, and nothing in the game is asked about it.</summary>
    public bool Sandbox;
    public Unit MissionUnit; // a fleet strike's ship: the mission point follows it
    /// <summary>Debug spawns: particular aircraft to hunt (the player's selected targets), nearest first.</summary>
    public readonly List<Aircraft> TargetUnits = new();
    /// <summary>Debug spawns: AI aircraft of the hunted side count as targets too, not only players.</summary>
    public bool HuntAny;
    public Aircraft AITarget;
    /// <summary>Debug spawns: no intro (and so no holding fire), for close-range tests.</summary>
    public bool SkipIntro;
    public readonly List<System.Func<AceMember>> PendingSpawns = new(); // wingmen still to spawn, one a frame
    public ActiveEncounter Supporting; // a friendly flight come to fight this hostile one (its aces are its targets)
    public Player TargetPlayer;
    public float NextRetarget;
    public NamingScheme Scheme;
    public string SquadronName;
    public string Title;
    public string Unit = "";
    public string Designation = "";
    public CardStyle Card;
    public IntroShots Shots;
    public FormationKind Formation;
    /// <summary>Wingmen hold their slots on the lead until the flight breaks to engage.</summary>
    public bool FormationHeld;
    /// <summary>When the flight broke formation, and the lead's flat heading then (the wingmen split off it).</summary>
    public float BrokeAt = -1f;
    public Vector3 BreakHeading;
    public int Tier;
    public Color Colour;
    public Emblem Emblem;
    public FactionHQ EnemyHQ;
    public readonly List<AceMember> Members = new();
    public float StartTime;
    public float NextVector, LastTracked;
    public bool Ended;
    /// <summary>How they come in: over the terrain, at a middling height, or high (AceSpawner).</summary>
    public EntryAltitude Altitude = EntryAltitude.Medium;
    /// <summary>The whole flight is up and its radio, music and intro have been started.</summary>
    public bool Announced;
    /// <summary>Music has been given to this flight, or tried (Music.Tick hands it on when another squadron's ends).</summary>
    public bool MusicTried;

    public AceMember LeadMember => Members.FirstOrDefault(m => m.Lead) ?? Members.FirstOrDefault();
    public int AliveCount => Members.Count(m => m.Alive);
}

/// <summary>Per-mission threat meter, encounter rolls and the live ace flight.</summary>
internal static class Encounters
{
    private const float VectorInterval = 3f;
    private const float LostPatience = 10f; // s without a track before ground control gives a hunting flight a new fix
    private const float MultiplayerIntroLineDelay = 9f;
    private const float EncounterTimeout = 15f * 60f;

    private static int _count;
    // Rolls, cooldowns and limits are kept per side: the side being hunted for the first two, the aces' own for the last.
    private static readonly Dictionary<FactionHQ, float> NextRoll = new();
    private static readonly Dictionary<FactionHQ, float> CooldownUntil = new();
    private static readonly Dictionary<FactionHQ, int> LaunchedBy = new();
    /// <summary>The most squadrons a side can ever have up at once (the SquadronsAtOnce setting's ceiling).</summary>
    internal const int MostAtOnce = 6;
    private static float At(Dictionary<FactionHQ, float> times, FactionHQ hq) => hq != null && times.TryGetValue(hq, out var t) ? t : 0f;
    // The main squadron: the oldest hostile one still up (testing buttons and record mode work on it).
    private static ActiveEncounter _active;
    // Every other squadron up: more hostile ones, on either side, and friendly support. Every ace knows its own flight.
    private static readonly List<ActiveEncounter> _others = new();
    private static readonly Dictionary<Aircraft, ActiveEncounter> EncByAce = new();

    /// <summary>The flight this ace belongs to (the main encounter when it is not one of ours).</summary>
    internal static ActiveEncounter EncounterOf(Aircraft a) => a != null && EncByAce.TryGetValue(a, out var e) ? e : _active;

    /// <summary>The ace flight this one is fighting: a support flight's hostile squadron, or the friendly aces sent against this one.</summary>
    internal static ActiveEncounter RivalOf(ActiveEncounter enc) =>
        enc == null ? null : enc.Supporting ?? Live.FirstOrDefault(e => e.Supporting == enc);

    /// <summary>Every squadron up and not yet ended, the main one first.</summary>
    internal static IEnumerable<ActiveEncounter> Live
    {
        get
        {
            if (_active is { Ended: false }) yield return _active;
            foreach (var e in _others) if (!e.Ended) yield return e;
        }
    }

    /// <summary>What this ace's flight is after (its target pilot, or for a support flight the nearest enemy ace).</summary>
    internal static Aircraft TargetOf(Aircraft a) =>
        EncounterOf(a) is { Ended: false } e ? (Coordination.TryGetAssigned(e, a, out var dealt) ? dealt : Wingmen.TryGetSplit(a, out var own) ? own : TargetAircraft(e)) : null;
    private static readonly HashSet<Aircraft> AceAircraft = new();

    // Egress: run for the nearest map edge that does not lead back past the player, defending only against
    // missiles, and get removed on reaching it.
    private const float EdgeMargin = 1500f;                 // metres inside the boundary counts as "reached the edge"
    private const float EgressBackstopSeconds = 20f * 60f;  // only if the edge can never be reached
    private static readonly FieldInfo MapDimensions = typeof(DynamicMap).GetField("mapDimensions", BindingFlags.Instance | BindingFlags.NonPublic);
    // Egressing survivors re-form on a leader (the squadron lead, else the next surviving member) in the squadron's
    // formation, closing up the gaps, and leave on one shared bearing.
    private const float FormedWithin = 600f;    // everyone this close to their slot = formed up
    private const float MaxHoldSeconds = 6f * 60f; // formation breaks after this long even if nothing happened
    private sealed class EgressGroup
    {
        public FormationKind Kind;
        public Vector3 Direction;
        public readonly List<Aircraft> Order = new(); // lead first
        public bool Formed;
        public float NextFormedCheck;
    }
    private sealed class EgressInfo
    {
        public EgressGroup Group;
        public float Start;
        public string Callsign;
    }
    private static readonly Dictionary<Aircraft, EgressInfo> Egressing = new();

    /// <summary>Record mode only (-noahDuel): extra aircraft flown with ace behaviour at the given tier, outside any squadron.</summary>
    internal static readonly Dictionary<Aircraft, int> TestAces = new();

    internal static bool IsAce(Unit unit) => unit is Aircraft a && (AceAircraft.Contains(a) || TestAces.ContainsKey(a));
    internal static IEnumerable<Aircraft> AllAces => AceAircraft.Concat(TestAces.Keys);

    /// <summary>Tier and wingman number (0 = lead, 1.. = wingmen in squadron order) of a fighting ace.</summary>
    internal static bool TryGetAce(Aircraft aircraft, out int tier, out int wingman)
    {
        tier = 0;
        wingman = 0;
        if (aircraft != null && TestAces.TryGetValue(aircraft, out int testTier)) { tier = testTier; return true; }
        var own = EncounterOf(aircraft);
        if (aircraft == null || !AceAircraft.Contains(aircraft) || own == null) return false;
        tier = own.Tier;
        int n = 1;
        foreach (var m in own.Members)
        {
            if (m.Aircraft == aircraft)
            {
                wingman = m.Lead ? 0 : n;
                return true;
            }
            if (!m.Lead) n++;
        }
        return false;
    }
    internal static bool IsEgressing(Aircraft aircraft) => aircraft != null && Egressing.ContainsKey(aircraft);

    // ---- Formation on the way in ---------------------------------------------------------------------

    /// <summary>The lead of a flight that is still holding formation (its throttle gets capped so wingmen keep up).</summary>
    internal static bool IsFormationLead(Aircraft aircraft) =>
        EncounterOf(aircraft) is { Ended: false, FormationHeld: true } e && aircraft != null && e.LeadMember is { Alive: true } lead && lead.Aircraft == aircraft;

    /// <summary>A wingman currently flying its formation slot (not fighting yet).</summary>
    internal static bool InFormationSlot(Aircraft aircraft) =>
        EncounterOf(aircraft) is { Ended: false, FormationHeld: true } && TryGetAce(aircraft, out _, out int wingman) && wingman > 0;

    /// <summary>
    /// For the first 3 s after the flight breaks formation, the direction a wingman splits off in: 30 deg off the
    /// lead's heading to its slot's side (alternating for slots straight behind), climbing or descending a little by
    /// its slot's height, so the flight fans out instead of every jet manoeuvring into its neighbour at once. The lead
    /// goes straight on for the first 1.5 s.
    /// </summary>
    internal static bool TryGetBreakSplit(Aircraft aircraft, out Vector3 direction)
    {
        direction = Vector3.zero;
        var enc = EncounterOf(aircraft);
        if (enc is not { Ended: false } || enc.BrokeAt < 0f || Time.time - enc.BrokeAt > 3f) return false;
        if (!TryGetAce(aircraft, out _, out int wingman)) return false;
        if (wingman == 0)
        {
            // The lead holds its heading for a moment, or it rolls straight into a wingman still 45 m off its wing.
            if (Time.time - enc.BrokeAt > 1.5f || !enc.Members.Any(m => !m.Lead && m.Alive)) return false;
            direction = (enc.BreakHeading + Vector3.up * 0.06f).normalized;
            return true;
        }
        Vector3 slot = Formations.Offset(enc.Formation, wingman);
        float side = Mathf.Abs(slot.x) > 1f ? Mathf.Sign(slot.x) : (wingman % 2 == 0 ? 1f : -1f);
        float vertical = slot.y < -1f && aircraft.radarAlt > 800f ? -0.12f : 0.06f * (wingman % 2 == 0 ? 1f : -1f);
        direction = (Quaternion.AngleAxis(30f * side, Vector3.up) * enc.BreakHeading + Vector3.up * vertical).normalized;
        return true;
    }

    /// <summary>Where a flight holding formation heads: its target pilot on a hunt, the target area on a ground mission.</summary>
    internal static bool TryGetFormationGoal(Aircraft lead, out Vector3 goal)
    {
        goal = default;
        if (EncounterOf(lead) is not { Ended: false, FormationHeld: true } enc) return false;
        if (enc.Mission != AceMission.Hunt) { goal = enc.MissionPoint.ToLocalPosition(); return true; }
        var target = TargetAircraft(enc);
        if (target == null) return false;
        goal = target.transform.position;
        return true;
    }

    /// <summary>The leader and slot offset of a wingman holding formation (on the way in); false otherwise.</summary>
    internal static bool TryGetFormationSlot(Aircraft aircraft, out Aircraft leader, out Vector3 offset)
    {
        leader = null;
        offset = Vector3.zero;
        var enc = EncounterOf(aircraft);
        if (enc is not { Ended: false, FormationHeld: true } || aircraft == null) return false;
        if (!TryGetAce(aircraft, out _, out int wingman) || wingman == 0) return false;
        var lead = enc.LeadMember;
        if (lead is not { Alive: true } || lead.Aircraft == null || lead.Aircraft.disabled) return false;
        leader = lead.Aircraft;
        offset = Entrances.SlotOverride(enc, wingman) ?? Formations.Offset(enc.Formation, wingman);
        return true;
    }

    /// <summary>Where a wingman holding formation should fly; false if it is not holding one (the stock AI flies it).</summary>
    internal static bool TryGetFormationDestination(Aircraft aircraft, out GlobalPosition destination, out float throttle)
    {
        destination = default;
        throttle = 1f;
        var enc = EncounterOf(aircraft);
        if (enc is not { Ended: false, FormationHeld: true } || aircraft == null) return false;
        if (!TryGetAce(aircraft, out _, out int wingman) || wingman == 0) return false;
        var lead = enc.LeadMember;
        if (lead is not { Alive: true } || lead.Aircraft == null || lead.Aircraft.disabled) return false;

        float leaderThrottle = lead.Aircraft.GetInputs()?.throttle ?? 0.8f;
        Formations.Steer(aircraft, lead.Aircraft, Entrances.SlotOverride(enc, wingman) ?? Formations.Offset(enc.Formation, wingman), lead.Aircraft.transform.forward,
            leaderThrottle, out destination, out throttle, out _);
        return true;
    }

    /// <summary>
    /// Breaks formation once the fight is on: a pilot of the hunted side close (the target or anyone with them),
    /// a missile in the air, or held too long.
    /// </summary>
    private static void CheckFormationBreak(ActiveEncounter enc, Aircraft target)
    {
        if (!enc.FormationHeld) return;
        string reason = null;
        var lead = enc.LeadMember;
        if (lead is not { Alive: true } || lead.Aircraft == null) reason = "lead lost";
        else if (Time.time - enc.StartTime > MaxHoldSeconds) reason = "held too long";
        else
        {
            float breakRange = Plugin.FormationBreakKm.Value * 1000f;
            var hunters = Session.FlyingPlayers(enc.TargetHQ).Select(p => p.Aircraft).ToList();
            if (target != null && !hunters.Contains(target)) hunters.Add(target);
            // Aces of the other side sent against them count too: they used to fly straight on until one of those fired.
            hunters.AddRange(AceAircraft.Where(a => a != null && !a.disabled && a.NetworkHQ == enc.TargetHQ && !hunters.Contains(a)));
            foreach (var m in enc.Members)
            {
                if (!m.Alive || m.Aircraft == null || m.Aircraft.disabled) continue;
                // Range alone does not break them up while their intro is still running (they parade for the camera);
                // a missile in the air still does.
                if (!IntroGate.HoldingFor(enc) && hunters.Any(h => (m.Aircraft.GlobalPosition() - h.GlobalPosition()).magnitude < breakRange)) { reason = "in range"; break; }
                var mw = m.Aircraft.GetMissileWarningSystem();
                if (mw != null && mw.IsWarning()) { reason = "missile inbound"; break; }
                // A ground mission splits up near the target area (radar hunters and stand-off weapons reach far).
                if (enc.Mission != AceMission.Hunt && !IntroGate.HoldingFor(enc) &&
                    (m.Aircraft.GlobalPosition() - enc.MissionPoint).magnitude < Mathf.Max(breakRange, 30000f)) { reason = "target area"; break; }
            }
        }
        if (reason == null) return;
        enc.FormationHeld = false;
        enc.BrokeAt = Time.time;
        enc.BreakHeading = lead?.Aircraft != null ? Formations.FlatForward(lead.Aircraft, lead.Aircraft.transform.forward) : Vector3.forward;
        Plugin.Log.LogInfo($"{enc.SquadronName} broke {Formations.Label(enc.Formation)} formation ({reason}).");
        RadioDirector.Main.CombatStarted(enc);
        if (reason != "lead lost" && enc.Members.Count > 1) Chatter.Say(enc, "break", enc.LeadMember, 0.3f);
    }

    /// <summary>Half the map's size on X and Z; the map is centred on the global origin.</summary>
    internal static bool TryGetMapHalfExtents(out Vector2 half)
    {
        half = default;
        try
        {
            var map = SceneSingleton<DynamicMap>.i;
            if (map != null && MapDimensions?.GetValue(map) is Vector2 dims && dims.x > 0f && dims.y > 0f)
            {
                half = dims * 0.5f;
                return true;
            }
        }
        catch { /* fall through */ }
        var level = NetworkSceneSingleton<LevelInfo>.i;
        if (level != null && level.mapSize > 0f)
        {
            half = Vector2.one * (level.mapSize * 0.5f);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Bearing to the closest map edge, with edges that point toward the player made to look further away,
    /// so a retreating ace does not run back through the person chasing it.
    /// </summary>
    internal static Vector3 ExitDirection(Aircraft ace, Aircraft player)
    {
        GlobalPosition p = ace.GlobalPosition();
        Vector3 away = Vector3.zero;
        if (player != null)
        {
            away = p - player.GlobalPosition();
            away.y = 0f;
            away = away.sqrMagnitude > 1f ? away.normalized : Vector3.zero;
        }

        if (!TryGetMapHalfExtents(out var half))
            return away != Vector3.zero ? away : Flat(ace.transform.forward);

        var edges = new (Vector3 dir, float dist)[]
        {
            (Vector3.right, half.x - p.x),
            (Vector3.left, half.x + p.x),
            (Vector3.forward, half.y - p.z),
            (Vector3.back, half.y + p.z),
        };
        Vector3 best = Vector3.right;
        float bestCost = float.MaxValue;
        foreach (var (dir, dist) in edges)
        {
            float towardPlayer = Mathf.Max(0f, -Vector3.Dot(dir, away)); // 1 = straight at the player
            float cost = Mathf.Max(dist, 0f) * (1f + 3f * towardPlayer);
            if (cost < bestCost)
            {
                bestCost = cost;
                best = dir;
            }
        }
        return best;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-4f ? v.normalized : Vector3.forward;
    }

    private static bool AtMapEdge(Aircraft aircraft) => NearMapEdge(aircraft, EdgeMargin);

    internal static bool NearMapEdge(Aircraft aircraft, float margin)
    {
        if (!TryGetMapHalfExtents(out var half)) return false;
        GlobalPosition p = aircraft.GlobalPosition();
        return Mathf.Abs(p.x) > half.x - margin || Mathf.Abs(p.z) > half.y - margin;
    }

    /// <summary>
    /// Where an egressing ace should fly this frame and at what throttle; false if it is not egressing.
    /// The leader flies the exit bearing (easing off until the flight has formed up); wingmen fly to their slot.
    /// </summary>
    internal static bool TryGetEgressDestination(Aircraft aircraft, out GlobalPosition destination, out float throttle)
    {
        destination = default;
        throttle = 1f;
        if (aircraft == null || !Egressing.TryGetValue(aircraft, out var info)) return false;
        var group = info.Group;
        GlobalPosition here = aircraft.GlobalPosition();
        float cruise = aircraft.GetAircraftParameters()?.cruiseThrottle ?? 0.9f;

        Aircraft leader = null;
        int slot = 0, rank = 0;
        foreach (var a in group.Order)
        {
            if (a == null || a.disabled || !Egressing.ContainsKey(a)) continue;
            if (leader == null) leader = a;
            if (a == aircraft) slot = rank;
            rank++;
        }

        if (leader == null || leader == aircraft)
        {
            UpdateFormed(group, leader);
            destination = here + group.Direction * 10000f;
            if (aircraft.radarAlt < 500f) destination += Vector3.up * 1500f; // clear of the hills ahead
            throttle = group.Formed ? 1f : cruise * 0.85f;
            return true;
        }

        // Wingman: fly to its slot off the leader, along the leader's track.
        float leaderThrottle = group.Formed ? 1f : cruise * 0.85f;
        Formations.Steer(aircraft, leader, Formations.Offset(group.Kind, slot), group.Direction, leaderThrottle,
            out destination, out throttle, out _);
        return true;
    }

    /// <summary>Re-checks twice a second whether every wingman is near its slot.</summary>
    private static void UpdateFormed(EgressGroup group, Aircraft leader)
    {
        if (leader == null || Time.time < group.NextFormedCheck) return;
        group.NextFormedCheck = Time.time + 0.5f;
        Vector3 fwd = Formations.FlatForward(leader, group.Direction);
        GlobalPosition leaderPos = leader.GlobalPosition();
        int slot = 0;
        bool formed = true;
        foreach (var a in group.Order)
        {
            if (a == null || a.disabled || !Egressing.ContainsKey(a)) continue;
            if (slot > 0)
            {
                GlobalPosition s = Formations.SlotPosition(leaderPos, fwd, Formations.Offset(group.Kind, slot));
                if ((s - a.GlobalPosition()).magnitude > FormedWithin) { formed = false; break; }
            }
            slot++;
        }
        if (formed && !group.Formed) Plugin.Log.LogInfo("Egressing aces formed up; leaving at full throttle.");
        group.Formed = formed;
    }

    /// <summary>Human players fly on more than one side (player versus player).</summary>
    private static float _pvpCheckedAt = -10f;
    private static bool _pvp;
    private static bool IsPvp()
    {
        if (!Session.InMultiplayer) return false;
        if (Time.time - _pvpCheckedAt < 5f) return _pvp;
        _pvpCheckedAt = Time.time;
        try { _pvp = FactionRegistry.GetAllHQs().Count(h => h != null && h.GetPlayers(sortByScore: false).Any(p => p != null)) >= 2; }
        catch { _pvp = false; }
        return _pvp;
    }

    /// <summary>
    /// The one place a mission's leftovers are cleared (mission load, back to the menu, or no longer the host): every
    /// system's per-mission state, the music and radio, the intro (which gives back the camera and game speed), the
    /// debug queue (the this-mission switch clears itself: SettingsMenu.TickMissionSwitch).
    /// </summary>
    internal static void ResetForMission()
    {
        Threats.Clear();
        PlayerThreat.Clear();
        _count = 0;
        NextRoll.Clear();
        CooldownUntil.Clear();
        LaunchedBy.Clear();
        _active = null;
        _others.Clear();
        EncByAce.Clear();
        AceFlight.Reset();
        AceTactics.Reset();
        SquadronHealth.Reset();
        LiveryForge.Reset();
        PostStall.Reset();
        Roles.Reset();
        GroundWar.Reset();
        Convoy.Reset();
        Strips.Reset();
        IntroDirector.Reset();
        Music.Reset();
        AceAircraft.Clear();
        Egressing.Clear();
        Retreated.Clear();
        Chatter.Clear();
        VoiceLines.Reset();
        SquadronDown.Reset();
        AmbientChatter.Reset();
        RadioEvents.Reset();
        KillWatch.Reset();
        Wingmen.Reset();
        Coordination.Reset();
        Entrances.Reset();
        DebugQueue.Cancel();
        Plugin.Log.LogInfo("Mission loaded; threat meters reset.");
    }

    // ---- Threat ------------------------------------------------------------------------------------
    // One meter per side. Kills by a side's human players (and bases that side takes) raise it; when it passes the
    // unlock threshold the opposing side may launch aces at that side's most dangerous pilot.

    private static readonly Dictionary<FactionHQ, float> Threats = new();
    private static readonly Dictionary<Player, float> PlayerThreat = new();

    internal static float ThreatOf(FactionHQ hq) => hq != null && Threats.TryGetValue(hq, out var t) ? t : 0f;

    internal static void AddThreat(FactionHQ side, Player player, float amount, string reason)
    {
        if (amount <= 0f || side == null || !Session.InMission) return;
        float before = ThreatOf(side);
        Threats[side] = before + amount;
        if (player != null) PlayerThreat[player] = (PlayerThreat.TryGetValue(player, out var p) ? p : 0f) + amount;
        Plugin.Log.LogDebug($"Threat {Factions.Short(side)} +{amount:0.#} ({reason}) -> {before + amount:0.#}");
        if (before < Plugin.UnlockThreat.Value && before + amount >= Plugin.UnlockThreat.Value)
        {
            NextRoll[side] = Mathf.Max(At(NextRoll, side), Time.time + Plugin.RollInterval.Value * 0.5f);
            Plugin.Log.LogInfo($"{Factions.Short(side)} threat {before + amount:0} passed {Plugin.UnlockThreat.Value:0}; ace rolls unlocked against them.");
        }
    }

    /// <summary>The pilot of a side the aces should hunt: the one who has done the most damage (or the nearest), among those flying.</summary>
    private static Player PickTarget(FactionHQ hq, Vector3? near = null)
    {
        Player best = null;
        float bestScore = float.MinValue;
        foreach (var p in Session.FlyingPlayers(hq))
        {
            float score = near.HasValue
                ? -(p.Aircraft.transform.position - near.Value).sqrMagnitude
                : (PlayerThreat.TryGetValue(p, out var t) ? t : 0f) + Random.value * 0.01f
                  // Several squadrons up: the next one takes a pilot nobody is after yet, when there is one.
                  - Live.Count(e => e.TargetHQ == hq && e.TargetPlayer == p) * 100000f;
            if (score > bestScore)
            {
                bestScore = score;
                best = p;
            }
        }
        return best;
    }

    /// <summary>
    /// The aircraft the active aces are after. If their pilot is dead, respawning or gone, they switch to the
    /// nearest flying pilot of the same side; null if nobody on that side is flying.
    /// </summary>
    internal static Aircraft TargetAircraft(ActiveEncounter enc)
    {
        if (enc == null) return null;
        if (TestTarget != null && !TestTarget.disabled && enc == _active) return TestTarget;
        var leadAc = enc.Members.FirstOrDefault(m => m.Alive && m.Aircraft != null)?.Aircraft;
        Vector3 from = leadAc != null ? leadAc.transform.position : Vector3.zero;
        // Debug spawns: chosen aircraft first (nearest to the lead), then, if allowed, any aircraft of the hunted side.
        if (enc.TargetUnits.Count > 0)
        {
            enc.TargetUnits.RemoveAll(u => u == null || u.disabled);
            if (enc.TargetUnits.Count > 0)
                return enc.TargetUnits.OrderBy(u => (u.transform.position - from).sqrMagnitude).First();
        }
        if (enc.HuntAny && enc.TargetHQ != null)
        {
            if (enc.AITarget != null && !enc.AITarget.disabled && Time.time < enc.NextRetarget) return enc.AITarget;
            enc.NextRetarget = Time.time + 5f;
            var nearest = SideAircraft(enc.TargetHQ).OrderBy(x => (x.transform.position - from).sqrMagnitude).FirstOrDefault();
            if (nearest != enc.AITarget && nearest != null) Plugin.Log.LogInfo($"{enc.SquadronName} now hunting {nearest.unitName}.");
            enc.AITarget = nearest;
            return nearest;
        }
        var p = enc.TargetPlayer;
        if (p != null && p.Aircraft != null && !p.Aircraft.disabled) return p.Aircraft;
        if (Time.time < enc.NextRetarget) return null;
        enc.NextRetarget = Time.time + 5f;
        var lead = enc.Members.FirstOrDefault(m => m.Alive && m.Aircraft != null)?.Aircraft;
        var next = PickTarget(enc.TargetHQ, lead != null ? lead.transform.position : (Vector3?)null);
        if (next == null) return null;
        if (next != p) Plugin.Log.LogInfo($"{enc.SquadronName} now hunting {Session.PlayerName(next)}.");
        enc.TargetPlayer = next;
        return next.Aircraft;
    }

    /// <summary>Aircraft of the hunted side's pilots now flying (plus the target), for manoeuvre triggers.</summary>
    internal static IEnumerable<Aircraft> HuntedAircraft(Aircraft ace = null)
    {
        var enc = EncounterOf(ace);
        if (enc is not { Ended: false }) yield break;
        var target = TargetAircraft(enc);
        bool targetListed = false;
        foreach (var p in Session.FlyingPlayers(enc.TargetHQ))
        {
            if (p.Aircraft == target) targetListed = true;
            yield return p.Aircraft;
        }
        // Debug spawns hunting AI aircraft: every flying aircraft of that side is a threat and a target too.
        // Aces of a rival flight are threats and targets too (a duel between squadrons).
        foreach (var e in Live)
            if (e != enc && e.EnemyHQ == enc.TargetHQ)
                foreach (var m in e.Members)
                    if (m.Alive && m.Aircraft != null && !m.Aircraft.disabled && m.Aircraft != target) yield return m.Aircraft;
        if (enc.HuntAny || enc.TargetUnits.Count > 0)
            foreach (var x in SideAircraft(enc.TargetHQ))
            {
                if (x.Player != null) continue; // players are listed above
                if (x == target) targetListed = true;
                yield return x;
            }
        if (target != null && !targetListed) yield return target;
    }

    /// <summary>Flying aircraft of a side, players and AI.</summary>
    internal static IEnumerable<Aircraft> SideAircraft(FactionHQ hq)
    {
        if (hq == null) yield break;
        IEnumerable<Aircraft> all;
        try { all = hq.GetActiveAircraft(false).ToList(); }
        catch { yield break; }
        foreach (var x in all)
            if (x != null && !x.disabled && x.radarAlt > 20f) yield return x;
    }

    /// <summary>The active squadron's lead aircraft if it is still flying (debug manoeuvres).</summary>
    internal static Aircraft ActiveLead =>
        _active is { Ended: false } && _active.LeadMember is { Alive: true } lead && lead.Aircraft != null && !lead.Aircraft.disabled
            ? lead.Aircraft
            : _active?.Members.FirstOrDefault(m => m.Alive && m.Aircraft != null && !m.Aircraft.disabled)?.Aircraft;

    /// <summary>The active encounter's target, for the targeting patch.</summary>
    internal static Aircraft ActiveTarget => _active is { Ended: false } ? TargetAircraft(_active) : null;

    internal static string StatusLine()
    {
        string active = _active is { Ended: false }
            ? $"active: {_active.SquadronName} ({Factions.Short(_active.EnemyHQ)}, {_active.AliveCount}/{_active.Members.Count} alive) hunting {Session.PlayerName(_active.TargetPlayer)}"
            : "no active squadron";
        string threats;
        try
        {
            threats = string.Join(" · ", FactionRegistry.GetAllHQs().Where(h => h != null)
                .Select(h => $"{Factions.Short(h)} threat {ThreatOf(h):0}/{Plugin.UnlockThreat.Value:0}"));
        }
        catch { threats = "no mission"; }
        string others = _others.Count(x => !x.Ended) is var n and > 0 ? $" +{n} more up" : "";
        string launched = string.Join(", ", LaunchedBy.Where(p => p.Key != null).Select(p => $"{Factions.Short(p.Key)} {p.Value}"));
        return $"{Session.Label} · {threats} · squadrons sent {(launched.Length > 0 ? launched : "0")} (limit {Plugin.MaxEncounters.Value} a side) · {active}{others} · {Music.Describe()}";
    }

    internal static void Tick()
    {
        // Not deciding encounters here (menu, editor, multiplayer client): drop anything left from the last mission.
        if (!Session.Authoritative)
        {
            if (_active != null || _others.Count > 0 || _count > 0 || Threats.Count > 0) ResetForMission();
            return;
        }

        Chatter.Tick();
        TickEgress();
        AceTactics.TickRetreating();
        if (!Plugin.Enabled.Value || !Session.InMission) return;

        // Runs even while nobody is flying, so a finished fight still ends.
        TickFlights();

        if (SettingsMenu.SkipThisMission) return;
        if (IsPvp() && !SettingsMenu.AcesInPvp.Value) return;
        // One introduction at a time, and never while a flight is still appearing.
        if (IntroDirector.Active || Live.Any(e => e.PendingSpawns.Count > 0)) return;
        float now = Time.time;

        // The side with the highest unlocked threat, someone flying and room for another squadron gets the roll.
        FactionHQ side = null;
        float best = 0f;
        foreach (var pair in Threats)
        {
            if (pair.Key == null || pair.Value < Plugin.UnlockThreat.Value || pair.Value <= best) continue;
            if (now < At(CooldownUntil, pair.Key) || now < At(NextRoll, pair.Key)) continue;
            if (SquadronsLeft(pair.Key) <= 0 || !RoomFor(Factions.Opponent(pair.Key))) continue;
            if (Session.FlyingPlayers(pair.Key).Length == 0) continue;
            side = pair.Key;
            best = pair.Value;
        }
        if (side == null) return;

        NextRoll[side] = now + Plugin.RollInterval.Value;
        float roll = Random.value;
        bool hit = roll < Plugin.RollChance.Value;
        Plugin.Log.LogInfo($"Ace roll against {Factions.Short(side)} {roll:0.00} vs {Plugin.RollChance.Value:0.00}: {(hit ? "launch" : "miss")}");
        if (!hit) return;
        var target = PickTarget(side);
        if (target != null) Launch(target.Aircraft, side);
    }

    /// <summary>Squadrons (hostile and support) flying for this side now.</summary>
    internal static int UpFor(FactionHQ aces) => aces == null ? 0 : Live.Count(e => e.EnemyHQ == aces);

    /// <summary>This side may put another squadron up now (SquadronsAtOnce).</summary>
    internal static bool RoomFor(FactionHQ aces) => aces != null && UpFor(aces) < Mathf.Clamp(Plugin.MaxAtOnce.Value, 1, MostAtOnce);

    /// <summary>Squadrons that may still be sent against this side this mission.</summary>
    internal static int SquadronsLeft(FactionHQ hunted)
    {
        var aces = Factions.Opponent(hunted);
        return Plugin.MaxEncounters.Value - (aces != null && LaunchedBy.TryGetValue(aces, out int n) ? n : 0);
    }

    /// <summary>Every flight up: kept up to date, ended when shot down or gone, sent home when nothing is left to fight.</summary>
    private static void TickFlights()
    {
        bool any = false;
        foreach (var e in Live.ToList())
        {
            if (e.Ended) continue;
            any = true;
            PruneLost(e);
            if (e.AliveCount == 0) { End(e, Carrier.Escaped(e) ? "withdraw" : "defeated"); continue; }
            // A convoy is decided by its vital aircraft: shot down, or done and on its way home. The rest leave with it.
            if (Convoy.Over(e, out bool beaten))
            {
                End(e, beaten ? "defeated" : "withdraw");
                StartEgress(e);
                continue;
            }
            Convoy.Serve(e);
            if (Convoy.NothingLeft(e)) { RetreatMember(Convoy.VitalAircraft(e), null, "the job is done"); continue; }
            if (Retreated.Count > 0 && e.PendingSpawns.Count == 0 && e.Members.All(m => !m.Alive || m.Aircraft == null || !AceAircraft.Contains(m.Aircraft)))
            {
                End(e, "withdraw");
                continue;
            }
            if (e.Supporting != null && !e.TargetUnits.Any(u => u != null && !u.disabled && AceAircraft.Contains(u)) && !SupportAgainstNext(e))
            {
                End(e, "withdraw", announce: false);
                StartEgress(e);
                continue;
            }
            var target = TargetAircraft(e);
            AceTactics.Tick(e, target);
            RadioEvents.Tick(e, target);
            AmbientChatter.Tick(e, target);
            TickActive(e, target);
        }
        _others.RemoveAll(e => e.Ended);
        if (_active is not { Ended: false } && _others.FirstOrDefault(e => e.Supporting == null) is { } next)
        {
            _others.Remove(next);
            _active = next;
        }
        if (!any) return;
        GroundWar.Tick();
        KillWatch.Tick();
        Wingmen.Tick();
        Coordination.Tick();
    }

    /// <summary>A support flight whose squadron is beaten takes on the next one hunting the same side; false when there is none.</summary>
    private static bool SupportAgainstNext(ActiveEncounter support)
    {
        var next = Live.FirstOrDefault(e => e.Supporting == null && e.EnemyHQ == support.TargetHQ);
        if (next == null) return false;
        support.Supporting = next;
        support.TargetUnits.Clear();
        support.TargetUnits.AddRange(next.Members.Where(m => m.Alive && m.Aircraft != null && AceAircraft.Contains(m.Aircraft)).Select(m => m.Aircraft));
        if (support.TargetUnits.Count == 0) return false;
        Plugin.Log.LogInfo($"{support.SquadronName} (friendly support) turns on {next.SquadronName}.");
        return true;
    }

    /// <summary>The live encounter on the host, if any (null on a client: see NetSync.Mirror).</summary>
    internal static ActiveEncounter Current => _active;

    internal static bool HasActive => Live.Any(e => e.AliveCount > 0);

    /// <summary>
    /// Debug/menu: launch a squadron now (a given one, or a random pick) at you, or with nobody local flying
    /// (dedicated server) at the most dangerous pilot of any side. Returns what happened.
    /// </summary>
    /// <summary>Where the testing Spawn buttons send a squadron (4. Squadrons). Testing only; resets each launch of the game.</summary>
    internal enum SpawnMode { AtMe, HuntBDF, HuntPALA, HuntMyTargets, Friendly, AheadFacing, AheadAway, BehindFacing, BehindAway }

    internal static readonly string[] SpawnModeLabels =
    {
        "At me (normal)", "Hunt BDF", "Hunt PALA", "Hunt my targets", "Friendly (my side)",
        "3 km ahead, facing me", "3 km ahead, flying away", "3 km behind, facing me", "3 km behind, flying away",
    };

    internal static SpawnMode DebugMode = SpawnMode.AtMe;

    internal static string DebugSpawnNow(SquadronDef def = null)
    {
        var swTotal = System.Diagnostics.Stopwatch.StartNew();
        try { return DebugMode == SpawnMode.AtMe ? DebugSpawnNowInner(def) : DebugSpawnMode(def, DebugMode); }
        finally { Plugin.Log.LogInfo($"Spawn timing: whole launch {swTotal.Elapsed.TotalMilliseconds:0} ms."); }
    }

    /// <summary>
    /// Testing spawns other than "at me":
    /// - Hunt BDF / PALA: a squadron against that side, after its nearest flying aircraft, players or AI (no player
    ///   needed in the air); the usual distance.
    /// - Hunt my targets: after the aircraft in your target list (lock or select them first); the usual distance.
    /// - Friendly: a squadron on your side, after the enemy's aircraft, players or AI.
    /// - 3 km ahead / behind, facing you or flying away: against you, at your height and speed, no intro, weapons free.
    /// </summary>
    private static string DebugSpawnMode(SquadronDef def, SpawnMode mode)
    {
        if (!Session.InMission) return "Needs a mission in progress.";
        if (Session.InMultiplayer && !Session.IsServer) return "Only the host can launch aces in multiplayer.";
        var me = Session.LocalAircraft;
        FactionHQ targetHQ;
        Aircraft anchor;
        List<Aircraft> units = null;
        bool huntAny = false, skipIntro = false;
        float? distance = null, speed = null;
        string what;
        switch (mode)
        {
            case SpawnMode.HuntBDF:
            case SpawnMode.HuntPALA:
            {
                targetHQ = Factions.HQFor(mode == SpawnMode.HuntBDF ? Side.BDF : Side.PALA);
                anchor = SideAircraft(targetHQ).OrderBy(x => me != null ? (x.transform.position - me.transform.position).sqrMagnitude : 0f).FirstOrDefault();
                if (anchor == null) return $"Nobody of {Factions.Short(targetHQ)} is flying.";
                huntAny = true;
                what = $"hunting {Factions.Short(targetHQ)} (first {anchor.unitName})";
                break;
            }
            case SpawnMode.HuntMyTargets:
            {
                if (me == null) return "Fly a jet and select targets first.";
                units = me.weaponManager?.GetTargetList()?.OfType<Aircraft>().Where(x => x != null && !x.disabled).ToList() ?? new List<Aircraft>();
                if (units.Count == 0) return "No aircraft in your target list: lock or select some first.";
                anchor = units[0];
                targetHQ = anchor.NetworkHQ;
                huntAny = true; // the rest of their side once those are down
                what = $"hunting your {units.Count} target(s) (first {anchor.unitName}), then the rest of {Factions.Short(targetHQ)}";
                break;
            }
            case SpawnMode.Friendly:
            {
                if (Session.LocalHQ == null) return "Join a side first.";
                targetHQ = Factions.Opponent(Session.LocalHQ);
                anchor = SideAircraft(targetHQ).OrderBy(x => me != null ? (x.transform.position - me.transform.position).sqrMagnitude : 0f).FirstOrDefault();
                if (anchor == null) return "No enemy aircraft are flying for them to hunt.";
                huntAny = true;
                what = $"on your side, hunting {Factions.Short(targetHQ)} (first {anchor.unitName})";
                break;
            }
            default:
            {
                if (me == null) return "Fly a jet first.";
                anchor = me;
                targetHQ = Session.LocalHQ;
                Vector3 flat = me.transform.forward;
                flat.y = 0f;
                if (flat.sqrMagnitude < 0.01f) flat = Vector3.forward;
                flat.Normalize();
                bool ahead = mode is SpawnMode.AheadFacing or SpawnMode.AheadAway;
                bool away = mode is SpawnMode.AheadAway or SpawnMode.BehindAway;
                AceSpawner.Placement = (ahead ? flat : -flat, away);
                // Your height, but never lower than 150 m above the ground beneath you.
                float groundHere = TerrainTactics.GroundY(me.transform.position);
                float floorY = (float.IsNaN(groundHere) ? Datum.LocalSeaY : groundHere) - Datum.LocalSeaY + 150f;
                AceSpawner.TestAltitude = Mathf.Max(me.GlobalPosition().y, floorY);
                distance = 3000f;
                speed = Mathf.Max(me.speed, 150f);
                skipIntro = true;
                what = $"3 km {(ahead ? "ahead" : "behind")}, {(away ? "flying away" : "facing you")}, no intro";
                break;
            }
        }
        if (targetHQ == null) return "That side is not in this mission.";
        if (Full(targetHQ) is { } full) return full;
        try
        {
            var enc = Launch(anchor, targetHQ, def, distance, speed, skipIntro, units, huntAny);
            return enc == null
                ? "Spawn failed; see the BepInEx log."
                : $"Launched {enc.SquadronName} ({Factions.Short(enc.EnemyHQ)}), tier {enc.Tier}, {what}.";
        }
        finally
        {
            AceSpawner.Placement = null;
            AceSpawner.TestAltitude = null;
        }
    }

    /// <summary>The Spawn buttons go up to the hard limit, whatever SquadronsAtOnce is set to; null when there is room.</summary>
    private static string Full(FactionHQ hunted)
    {
        var aces = Factions.Opponent(hunted);
        return UpFor(aces) < MostAtOnce ? null : $"{Factions.Short(aces)} already has {MostAtOnce} squadrons up, the most one side can have. End some first.";
    }

    private static string DebugSpawnNowInner(SquadronDef def)
    {
        string fail = null;
        Aircraft target = null;
        FactionHQ side = null;
        if (!Session.InMission)
            fail = Session.InMultiplayer && !Session.IsServer
                ? "Only the host can launch aces in multiplayer."
                : "Needs a mission in progress" + (Session.InMultiplayer && !Plugin.Multiplayer.Value ? " (multiplayer encounters are off)." : ".");
        else
        {
            target = Session.LocalAircraft;
            side = target != null ? Session.LocalHQ : null;
            if (target == null)
            {
                foreach (var hq in FactionRegistry.GetAllHQs().Where(h => h != null).OrderByDescending(ThreatOf))
                {
                    var p = PickTarget(hq);
                    if (p == null) continue;
                    target = p.Aircraft;
                    side = hq;
                    break;
                }
            }
            if (target == null || side == null) fail = "Nobody is flying to launch aces at.";
        }
        fail ??= Full(side);
        if (fail != null)
        {
            Plugin.Log.LogWarning("Spawn now: " + fail);
            return fail;
        }

        string note = "";
        Side own = def != null ? Factions.Parse(def.Faction) : Side.Unknown;
        if (own != Side.Unknown && own == Factions.Of(side))
            note = $" ({def.Squadron} normally flies for {own}, your side; launched for {Factions.Short(Factions.Opponent(side))} so it has someone to fight.)";
        var enc = Launch(target, side, def);
        return enc == null
            ? "Spawn failed; see the BepInEx log."
            : $"Launched {enc.SquadronName} ({Factions.Short(enc.EnemyHQ)}): {string.Join(", ", enc.Members.GroupBy(m => m.Aircraft.definition.unitName).Select(g => $"{g.Count()} x {g.Key}"))}{(enc.PendingSpawns.Count > 0 ? $" (+{enc.PendingSpawns.Count} wingmen on the way)" : "")}, tier {enc.Tier}, " +
              $"{Formations.Label(enc.Formation)}, hunting {Session.PlayerName(enc.TargetPlayer)}.{note}";
    }

    private static ActiveEncounter Launch(Aircraft target, FactionHQ targetHQ, SquadronDef chosen = null, float? distance = null, float? speed = null,
        bool skipIntro = false, List<Aircraft> units = null, bool huntAny = false)
    {
        SquadronDef def = chosen ?? PickSquadron(Factions.Opponent(targetHQ));
        HitchWatch.Begin("squadron launch starting");
        var launchClock = System.Diagnostics.Stopwatch.StartNew();
        var encounter = target == null ? null : AceSpawner.SpawnAt(def, target.GlobalPosition(), target.Player, targetHQ, _count, distance, speed, stagger: true);
        HitchWatch.Note($"aces spawned ({launchClock.ElapsedMilliseconds} ms)");
        if (encounter == null) return null;

        encounter.SkipIntro = skipIntro;
        encounter.HuntAny = huntAny;
        if (units != null) encounter.TargetUnits.AddRange(units);
        if (_active is { Ended: false }) _others.Add(encounter);
        else _active = encounter;
        _count++;
        if (encounter.EnemyHQ != null) LaunchedBy[encounter.EnemyHQ] = (LaunchedBy.TryGetValue(encounter.EnemyHQ, out int sent) ? sent : 0) + 1;
        foreach (var m in encounter.Members.ToList()) Register(encounter, m);
        // The radio, music, intro (and the copy sent to multiplayer clients) wait for the whole flight to be up.
        if (encounter.PendingSpawns.Count > 0) Plugin.Instance.StartCoroutine(SpawnRest(encounter, () => AnnounceLaunch(encounter, launchClock)));
        else AnnounceLaunch(encounter, launchClock);
        return encounter;
    }

    /// <summary>Record mode: a launch like any other, at a set distance.</summary>
    internal static ActiveEncounter LaunchTest(Aircraft target, FactionHQ hunted, SquadronDef def, float distance, bool skipIntro, bool huntAny) =>
        Launch(target, hunted, def, distance, null, skipIntro, null, huntAny);

    /// <summary>Makes an ace one of ours: tracked, its loss reported, its flight known.</summary>
    private static void Register(ActiveEncounter enc, AceMember m)
    {
        if (m?.Aircraft == null) return;
        AceAircraft.Add(m.Aircraft);
        EncByAce[m.Aircraft] = enc;
        LossLog.Track(m.Aircraft);
        m.Aircraft.onDisableUnit += _ => OnAceDown(enc, m);
    }

    /// <summary>One more ace for a flight already up (a drone its carrier has dropped).</summary>
    internal static void Join(ActiveEncounter enc, AceMember m)
    {
        if (enc == null || enc.Ended || m?.Aircraft == null) return;
        Roles.Set(m.Aircraft, m.Role);
        AceFlight.BoostFlares(m.Aircraft, Plugin.FlareMultiplier.Value);
        enc.Members.Add(m);
        Register(enc, m);
        Plugin.Log.LogInfo($"{m.Callsign} joins {enc.SquadronName}: {m.Aircraft.definition.unitName}, {Roles.Describe(m.Role)}, fuel {m.Aircraft.GetFuelLevel():P0}, " +
                           string.Join(" + ", m.Aircraft.weaponStations.Where(s => s?.WeaponInfo != null).Select(s => $"{s.Ammo}x {s.WeaponInfo.shortName}")) + ".");
    }

    /// <summary>Spawns a flight's remaining wingmen, one a frame, then carries on with the launch.</summary>
    private static IEnumerator SpawnRest(ActiveEncounter enc, System.Action then)
    {
        while (enc.PendingSpawns.Count > 0)
        {
            yield return null;
            if (enc.Ended) { enc.PendingSpawns.Clear(); yield break; }
            var next = enc.PendingSpawns[0];
            enc.PendingSpawns.RemoveAt(0);
            AceMember m = null;
            try { m = next(); }
            catch (System.Exception ex) { Plugin.Log.LogWarning("Wingman spawn failed: " + ex.Message); }
            if (m != null) { Register(enc, m); HitchWatch.Note($"{m.Callsign} spawned"); }
        }
        yield return null; // the radio, music and intro set-up get a frame of their own
        if (!enc.Ended) then();
    }

    private static void AnnounceLaunch(ActiveEncounter encounter, System.Diagnostics.Stopwatch launchClock)
    {
        encounter.Announced = true;
        Rivals.OnLaunch(encounter);
        // The first AWACS line carries the encounter to modded clients on the hunted side, who play the intro themselves.
        bool more = Live.Any(e => e != encounter && e.Supporting == null && e.TargetHQ == encounter.TargetHQ) && encounter.Def?.Lines?.ContainsKey("awacs") != true && encounter.Mission == AceMission.Hunt;
        Chatter.Say(encounter, more ? "reinforcementArrival" : "awacs", null, 0f, announce: true);
        Chatter.Say(encounter, "allied", null, 1f, announce: true); // the aces' own side learns of them too (their looks)
        bool localHunted = Session.LocalHQ != null && Session.LocalHQ == encounter.TargetHQ && Session.LocalAircraft != null;
        if (localHunted) { if (!Music.Busy) Music.Begin(encounter); VoiceLines.Prepare(encounter); }
        Stats.OnLaunch(encounter);
        if (Session.MultiplayerRules)
        {
            // Everyone's intro runs on its own clock, so the ace's opening line comes once most of them are done.
            if (localHunted && !encounter.SkipIntro) IntroDirector.Begin(encounter);
            Chatter.Say(encounter, "intro", encounter.LeadMember, MultiplayerIntroLineDelay);
        }
        else if (!localHunted || encounter.SkipIntro || !IntroDirector.Begin(encounter))
        {
            // Single player: the intro speaks the opening line as the camera returns; without one it follows AWACS.
            Chatter.Say(encounter, "intro", encounter.LeadMember, 4f);
        }
        Plugin.Log.LogInfo($"Launched '{encounter.SquadronName}' for {Factions.Short(encounter.EnemyHQ)} ({encounter.Scheme} naming) tier {encounter.Tier}, " +
                           $"{Formations.Label(encounter.Formation)}, hunting {Session.PlayerName(encounter.TargetPlayer)} ({Session.Label}): " +
                           string.Join(", ", encounter.Members.Select(x => $"{x.Callsign} [{x.Aircraft.definition.unitName}]")));
        HitchWatch.Note($"launch done: radio, music, intro set up ({launchClock.ElapsedMilliseconds} ms in all)");
        if (SettingsMenu.SkipThisMission || !RoomFor(encounter.TargetHQ)) return;
        float supportRoll = Random.value;
        if (Plugin.FriendlySupportChance.Value > 0f)
            Plugin.Log.LogInfo($"Friendly support roll {supportRoll:0.000} vs {Plugin.FriendlySupportChance.Value:0.000}: {(supportRoll < Plugin.FriendlySupportChance.Value ? "launch" : "none")}");
        if (supportRoll < Plugin.FriendlySupportChance.Value) LaunchSupport(encounter);
    }

    // ---- friendly support ----------------------------------------------------------------------------

    /// <summary>
    /// A rare friendly flight for the hunted side, come to fight the hostile aces: one of that side's handmade
    /// squadrons if it has any in rotation (as it is), else a random one matched to the hostile flight's size and
    /// tier. It comes from its own side's nearest base toward the hunted pilot, skips the intro, says so on the
    /// radio, hunts the hostile aces, and leaves once none is left. Returns the flight, or null.
    /// </summary>
    internal static ActiveEncounter LaunchSupport(ActiveEncounter hostile, float? distance = null, SquadronDef chosen = null)
    {
        if (hostile is not { Ended: false } || hostile.TargetHQ == null || hostile.EnemyHQ == null) return null;
        var ownSide = hostile.TargetHQ;
        Side side = Factions.Of(ownSide);
        var handmade = Squadrons.InRotation()
            .Where(d => Live.All(e => e.Def != d) && Factions.Parse(d.Faction) == side && !string.Equals(d.Squadron, hostile.Def?.Squadron, System.StringComparison.OrdinalIgnoreCase))
            // Roughly even: a handmade squadron within one pilot of the hostile flight (any size when it lists no pilots).
            .Where(d => d.Members is not { Count: > 0 } || Mathf.Abs(d.Members.Count - hostile.Members.Count) <= 1)
            .ToList();
        SquadronDef def;
        if (chosen != null) def = chosen;
        else if (handmade.Count > 0 && Random.value < Plugin.HandmadeWeight.Value)
            def = handmade[Random.Range(0, handmade.Count)];
        else
        {
            int n = hostile.Members.Count;
            def = new SquadronDef
            {
                Tier = Mathf.Min(hostile.Tier, 3),
                Mission = "hunt",
                Members = Enumerable.Range(0, n).Select(i => new MemberDef { Lead = i == 0 }).ToList(),
            };
        }
        string savedMission = def.Mission;
        def.Mission = "hunt"; // only for this launch: a support flight hunts the hostile aces
        var anchorAc = TargetAircraft(hostile) ?? Session.LocalAircraft;
        GlobalPosition anchor = anchorAc != null ? anchorAc.GlobalPosition() : hostile.Members.First().Aircraft.GlobalPosition();
        // The hostile side is "hunted" for this flight, so it flies for the player's side.
        var support = AceSpawner.SpawnAt(def, anchor, null, hostile.EnemyHQ, _count, distance ?? Plugin.SpawnDistanceKm.Value * 1000f * 0.6f, null, stagger: true);
        def.Mission = savedMission;
        if (support == null) { Plugin.Log.LogWarning("Friendly support spawn failed."); return null; }
        HitchWatch.Begin($"friendly support {support.SquadronName} spawned");
        support.SkipIntro = true;
        support.Supporting = hostile;
        support.TargetUnits.AddRange(hostile.Members.Where(m => m.Alive && m.Aircraft != null).Select(m => m.Aircraft));
        _others.Add(support);
        foreach (var m in support.Members.ToList()) Register(support, m);
        if (support.PendingSpawns.Count > 0) Plugin.Instance.StartCoroutine(SpawnRest(support, () => AnnounceSupport(support, hostile)));
        else AnnounceSupport(support, hostile);
        return support;
    }

    private static void AnnounceSupport(ActiveEncounter support, ActiveEncounter hostile)
    {
        if (Session.LocalHQ != null && Session.LocalHQ == support.EnemyHQ) VoiceLines.Prepare(support); // heard by their own side
        Chatter.Say(support, "allied", null, 6f, announce: true);
        // Each lead has a word about the other flight: the friendly one to its own side, the hostile one to the side it hunts.
        Chatter.Say(support, "duel", support.LeadMember, 10f);
        if (hostile is { Ended: false }) Chatter.Say(hostile, "duel", hostile.LeadMember, 15f);
        Plugin.Log.LogInfo($"Friendly support: '{support.SquadronName}' for {Factions.Short(support.EnemyHQ)} tier {support.Tier} against '{hostile.SquadronName}' " +
                           $"(tier {hostile.Tier}): {string.Join(", ", support.Members.Select(x => $"{x.Callsign} [{x.Aircraft.definition.unitName}]"))} " +
                           $"vs {string.Join(", ", hostile.Members.Select(x => $"{x.Callsign} [{x.Aircraft.definition.unitName}]"))}.");
    }

    /// <summary>The nearest ace of a rival flight (another flight on the other side) within range of this ace, if any.</summary>
    internal static Aircraft NearestRivalAce(Aircraft a, float range)
    {
        var own = EncounterOf(a);
        if (own == null || a == null) return null;
        Aircraft best = null;
        float bestD = range;
        foreach (var e in Live)
        {
            if (e == own || e.EnemyHQ == own.EnemyHQ) continue;
            foreach (var m in e.Members)
            {
                if (!m.Alive || m.Aircraft == null || m.Aircraft.disabled) continue;
                float d = (m.Aircraft.GlobalPosition() - a.GlobalPosition()).magnitude;
                if (d < bestD) { bestD = d; best = m.Aircraft; }
            }
        }
        return best;
    }

    /// <summary>Record mode: a friendly support flight against the active encounter now.</summary>
    internal static ActiveEncounter LaunchSupportForTest(float distance) => LaunchSupport(_active, distance);

    /// <summary>
    /// An ace mouthing off after a manoeuvre (evade / snap / overshoot lines), spoken by that ace to the side it
    /// hunts (Chatter.Taunt decides whether).
    /// </summary>
    internal static void Taunt(Aircraft aircraft, string key)
    {
        var enc = EncounterOf(aircraft);
        if (enc is not { Ended: false } || aircraft == null) return;
        var member = enc.Members.FirstOrDefault(m => m.Aircraft == aircraft && m.Alive);
        if (member == null) return;
        Chatter.Taunt(enc, member, key);
    }

    /// <summary>The active squadron's aircraft still flying and fighting (teamwork).</summary>
    internal static IEnumerable<Aircraft> SquadAircraft(Aircraft ace = null) => SquadOf(EncounterOf(ace));

    internal static IEnumerable<Aircraft> SquadOf(ActiveEncounter enc)
    {
        if (enc is not { Ended: false }) yield break;
        foreach (var m in enc.Members)
            if (m.Alive && m.Aircraft != null && !m.Aircraft.disabled && AceAircraft.Contains(m.Aircraft))
                yield return m.Aircraft;
    }

    /// <summary>Every squadron hunting this side: the host's own, or a client's copies (NetSync).</summary>
    internal static List<ActiveEncounter> AllAgainst(FactionHQ hq)
    {
        if (hq == null) return new List<ActiveEncounter>();
        var mine = Live.Where(e => e.TargetHQ == hq && e.Supporting == null).ToList();
        return mine.Count > 0 ? mine : NetSync.HostileMirrors.ToList();
    }

    private static ActiveEncounter _focus;
    private static float _focusUntil;

    /// <summary>
    /// The squadron the HUD shows (health bars, threat bar): the only one hunting this side, or with several up the
    /// one with an ace nearest the local pilot, held for at least 4 s so it does not flicker between two.
    /// </summary>
    internal static ActiveEncounter FocusAgainst(FactionHQ hq, out int others)
    {
        var all = AllAgainst(hq);
        others = Mathf.Max(0, all.Count - 1);
        if (all.Count <= 1) return _focus = all.FirstOrDefault();
        var me = Session.LocalAircraft;
        if (_focus != null && all.Contains(_focus) && (Time.time < _focusUntil || me == null)) return _focus;
        _focusUntil = Time.time + 4f;
        if (me == null) return _focus = all[0];
        // One waiting for its introduction only takes the HUD when nobody else is there to show.
        return _focus = all.OrderBy(e => IntroDirector.Pending(e) ? 1 : 0).ThenBy(e => e.Members.Where(m => m.Alive && m.Aircraft != null)
            .Select(m => (m.Aircraft.transform.position - me.transform.position).sqrMagnitude).DefaultIfEmpty(float.MaxValue).Min()).First();
    }

    /// <summary>Aces of this one's side, its own squadron or another, still flying (collision avoidance).</summary>
    internal static IEnumerable<Aircraft> SideAces(Aircraft a)
    {
        foreach (var o in AceAircraft)
            if (o != null && !o.disabled && o.NetworkHQ == a.NetworkHQ) yield return o;
    }

    internal static bool CoolingDown(FactionHQ hunted) => Time.time < At(CooldownUntil, hunted);

    /// <summary>Record mode: an AI aircraft the aces treat as their target pilot.</summary>
    internal static Aircraft TestTarget;

    /// <summary>Record mode: a silent encounter at a chosen point and speed, with no radio or intro.</summary>
    internal static ActiveEncounter LaunchForTest(SquadronDef def, GlobalPosition anchor, FactionHQ targetHQ, float speed, bool keepOthers = false)
    {
        if (_active is { Ended: false }) { if (keepOthers) _others.Add(_active); else DespawnActiveForTest(); }
        var encounter = AceSpawner.SpawnAt(def, anchor, null, targetHQ, _count, 0f, speed);
        if (encounter == null) return null;
        _active = encounter;
        foreach (var m in encounter.Members) Register(encounter, m);
        return encounter;
    }

    /// <summary>Record mode: remove the active encounter's aircraft at once, silently.</summary>
    internal static void DespawnActiveForTest()
    {
        foreach (var enc in _others.Append(_active).Where(e => e != null).ToList())
        {
            enc.Ended = true;
            foreach (var m in enc.Members)
            {
                if (m.Alive && m.Aircraft != null) Despawn(m.Aircraft, m.Callsign);
                m.Alive = false;
                AceAircraft.Remove(m.Aircraft);
                EncByAce.Remove(m.Aircraft);
            }
        }
        _others.Clear();
        _active = null;
    }

    /// <summary>Record mode: alive / total of every flight up, for the log.</summary>
    internal static string FlightsSummary() =>
        string.Join("; ", Live.Concat(_others).Distinct().Select(e => $"{e.SquadronName} ({Factions.Short(e.EnemyHQ)}{(e.Supporting != null ? ", support" : "")}) {e.AliveCount}/{e.Members.Count}"));

    /// <summary>A handmade squadron in rotation that flies for this side (or either side), else a random one.</summary>
    private static SquadronDef PickSquadron(FactionHQ aceSide)
    {
        Side side = Factions.Of(aceSide);
        var handmade = Squadrons.InRotation()
            .Where(d => Live.All(e => e.Def != d) && Factions.Parse(d.Faction) is var s && (s == Side.Unknown || s == side))
            .ToList();
        if (handmade.Count > 0 && Random.value < Plugin.HandmadeWeight.Value)
            return handmade[Random.Range(0, handmade.Count)];
        return Rivals.TryReturn(side) ?? new SquadronDef();
    }

    private static void TickActive(ActiveEncounter enc, Aircraft target)
    {
        float now = Time.time;
        if (now - enc.StartTime > EncounterTimeout)
        {
            End(enc, "withdraw");
            StartEgress(enc);
            return;
        }

        CheckFormationBreak(enc, target);
        if (target == null) return;

        // Their side's ground control keeps the flight pointed at the target until it is close enough to find them itself.
        float vectorRange = Plugin.VectorUntilKm.Value * 1000f;
        if (vectorRange > 0f && now >= enc.NextVector && enc.EnemyHQ != null)
        {
            enc.NextVector = now + VectorInterval;
            float nearest = float.MaxValue;
            foreach (var m in enc.Members)
            {
                if (!m.Alive || m.Aircraft == null) continue;
                nearest = Mathf.Min(nearest, (m.Aircraft.GlobalPosition() - target.GlobalPosition()).magnitude);
            }
            // Told again when their side loses the target closer in: with nothing on the scope for 15 s the game's AI turns for
            // home, before the fight for a jet with a weak radar. Losing a hunting flight still buys a pilot some seconds.
            bool tracked = true;
            try { tracked = enc.EnemyHQ.IsTargetBeingTracked(target); } catch { /* no tracking info */ }
            if (tracked) enc.LastTracked = now;
            float patience = enc.Supporting != null || Coordination.Uses(enc) ? 0f : LostPatience;
            bool lost = !tracked && now - enc.LastTracked >= patience;
            if (nearest > vectorRange || lost)
                enc.EnemyHQ.RpcUpdateTrackingInfo(target.persistentID);
        }
    }

    /// <summary>Aircraft destroyed without raising onDisableUnit (despawned, scene torn down) count as down.</summary>
    private static void PruneLost(ActiveEncounter enc)
    {
        foreach (var m in enc.Members)
        {
            if (m.Alive && (m.Aircraft == null || m.Aircraft.disabled))
                OnAceDown(enc, m);
        }
    }

    private static void OnAceDown(ActiveEncounter enc, AceMember member)
    {
        if (!member.Alive || enc.Ended) return;
        member.Alive = false;
        AceAircraft.Remove(member.Aircraft);
        EncByAce.Remove(member.Aircraft);
        Plugin.Log.LogInfo($"Ace down: {member.Callsign} of {enc.SquadronName}");
        RadioEvents.AceDown(enc, member);
        LossLog.Report(member);
        Stats.OnAceDown(enc, member.Aircraft, enc.Tier);

        RadioDirector.Main.Casualty(enc, member); // (with nobody left it says nothing: the 'defeated' line covers it on the next tick)
    }

    /// <summary>Menu: end every encounter; the survivors egress or despawn per the EndEncounterAction setting.</summary>
    internal static void DebugEndEncounter() => EndAll(Plugin.EndAction.Value == EndEncounterAction.Despawn);

    /// <summary>Ends every squadron now up, friendly ones included: they leave for the map edge, or vanish at once.</summary>
    internal static void EndAll(bool despawn)
    {
        var all = Live.ToList();
        if (all.Count == 0) Plugin.Log.LogWarning("End encounter: no squadron is active.");
        foreach (var enc in all)
        {
            PruneLost(enc);
            End(enc, "ended from the menu", announce: false);
            if (!despawn) { StartEgress(enc); continue; }
            int removed = 0;
            foreach (var m in enc.Members)
            {
                if (m.Alive && Despawn(m.Aircraft, m.Callsign)) removed++;
                m.Alive = false;
            }
            Plugin.Log.LogInfo($"Despawned {removed} ace aircraft of {enc.SquadronName}.");
        }
    }

    /// <summary>
    /// One ace leaves the fight on its own (winchester, bingo fuel): it stops hunting, says so, and runs for the map
    /// edge away from its target. When the last fighting ace has gone the encounter ends as a withdrawal.
    /// </summary>
    internal static void RetreatMember(Aircraft aircraft, string lineKey, string why)
    {
        var enc = EncounterOf(aircraft);
        if (enc is not { Ended: false } || aircraft == null || Egressing.ContainsKey(aircraft)) return;
        var member = enc.Members.FirstOrDefault(m => m.Alive && m.Aircraft == aircraft);
        if (member == null) return;
        Aircraft target = TargetAircraft(enc) ?? Session.LocalAircraft;
        var group = new EgressGroup { Kind = enc.Formation, Direction = ExitDirection(aircraft, target), Formed = true };
        group.Order.Add(aircraft);
        AceAircraft.Remove(aircraft);
        Egressing[aircraft] = new EgressInfo { Group = group, Start = Time.time, Callsign = member.Callsign };
        Retreated.Add(aircraft);
        _lastTargetHQ = enc.TargetHQ;
        Plugin.Log.LogInfo($"{member.Callsign} of {enc.SquadronName} retreating: {why}.");
        if (lineKey != null) Chatter.Say(enc, lineKey, member, 0.3f);
        if (enc.Members.All(m => !m.Alive || m.Aircraft == null || !AceAircraft.Contains(m.Aircraft)))
            End(enc, "withdraw");
    }

    /// <summary>
    /// The game's AI wants to land an airborne ace: after 15 s with no target, or short of fuel. It then looks for a
    /// friendly runway that takes the jet, and with none (no base near, runways too short for a big modded jet) it
    /// ejects the pilot and drops the aircraft: aces bailed out of healthy jets just after shooting the player down.
    /// Instead an ace leaves the way Aces High aces do: a fighting one retreats (bingo if short of fuel, quietly
    /// otherwise), one already leaving keeps going, and one left over after its encounter ended starts for the edge.
    /// Returns true when the landing should be refused.
    /// </summary>
    internal static bool RefuseLanding(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.disabled || aircraft.radarAlt < 20f) return false;
        bool ours = AceAircraft.Contains(aircraft) || Egressing.ContainsKey(aircraft) || Retreated.Contains(aircraft) || TestAces.ContainsKey(aircraft);
        if (!ours) return false;
        if (Egressing.ContainsKey(aircraft) || Airlift.Is(aircraft) || Convoy.IsVital(aircraft)) return true;
        bool lowFuel = false;
        try { lowFuel = aircraft.GetFuelLevel() < 0.25f; } catch { /* unknown */ }
        // On a ground mission, nothing to shoot at yet is no reason to go home: an attacker with weapons left that
        // is not yet over the target area flies on to it, and an escort stays with attackers still working.
        var enc = EncounterOf(aircraft);
        // Nobody in a convoy goes home before the aircraft they are there for.
        if (!lowFuel && enc is { Ended: false } && AceAircraft.Contains(aircraft) && Convoy.VitalAircraft(enc) != null) return true;
        if (!lowFuel && enc is { Ended: false } && enc.Mission != AceMission.Hunt && AceAircraft.Contains(aircraft))
        {
            var role = Roles.Of(aircraft);
            if (Roles.IsAttacker(role) && GroundWar.AttackWeaponsLeft(aircraft, role) &&
                (aircraft.GlobalPosition() - enc.MissionPoint).magnitude > 6000f) return true;
            if (role == AceRole.Escort && GroundWar.Attackers(enc).Any()) return true;
        }
        // Nor does a support flight leave while the squadron it was sent against is still up (out of weapons is handled elsewhere).
        if (!lowFuel && enc is { Ended: false, Supporting: { Ended: false } foe } && foe.AliveCount > 0 && AceAircraft.Contains(aircraft)) return true;
        // Nor does a hunting one while its target is still flying: it has only lost sight of it.
        if (!lowFuel && enc is { Ended: false, Mission: AceMission.Hunt } && AceAircraft.Contains(aircraft) &&
            TargetAircraft(enc) is { disabled: false, radarAlt: > 30f }) return true;
        string why = lowFuel ? "low on fuel" : "nothing left to fight";
        RetreatMember(aircraft, lowFuel ? "bingo" : null, why + " (instead of landing)");
        if (!Egressing.ContainsKey(aircraft))
        {
            // Not a member of a live encounter (it ended): send it off on its own.
            Aircraft from = Session.LocalAircraft;
            var group = new EgressGroup { Kind = FormationKind.EchelonRight, Direction = ExitDirection(aircraft, from), Formed = true };
            group.Order.Add(aircraft);
            Egressing[aircraft] = new EgressInfo { Group = group, Start = Time.time, Callsign = aircraft.unitName };
            Retreated.Add(aircraft);
            Plugin.Log.LogInfo($"{aircraft.unitName}: leaving for the map edge, {why}, instead of landing.");
        }
        return true;
    }

    private static FactionHQ _lastTargetHQ;

    /// <summary>Who may be chasing a retreating ace: the hunted side's pilots (also after the encounter ended) and the test target.</summary>
    internal static IEnumerable<Aircraft> PursuerCandidates(Aircraft ace = null)
    {
        if (TestTarget != null && !TestTarget.disabled) yield return TestTarget;
        var hq = EncounterOf(ace)?.TargetHQ ?? _lastTargetHQ;
        if (hq == null) yield break;
        foreach (var p in Session.FlyingPlayers(hq))
            if (p.Aircraft != null && p.Aircraft != TestTarget) yield return p.Aircraft;
    }

    /// <summary>Aces that left the fight on their own (they still defend themselves and fire back).</summary>
    internal static readonly HashSet<Aircraft> Retreated = new();
    internal static bool IsRetreating(Aircraft a) => a != null && Retreated.Contains(a) && Egressing.ContainsKey(a);

    /// <summary>Survivors stop fighting, re-form and run for a map edge away from their target.</summary>
    /// <summary>Part of a flight leaves for good, together, while the encounter goes on (a carrier and its escort).</summary>
    internal static void Depart(ActiveEncounter enc, List<AceMember> leaving, Vector3 direction)
    {
        var group = new EgressGroup { Kind = enc.Formation, Direction = direction, Formed = true };
        foreach (var m in leaving.OrderByDescending(m => m.Vital))
        {
            if (!m.Alive || m.Aircraft == null || m.Aircraft.disabled || Egressing.ContainsKey(m.Aircraft)) continue;
            AceAircraft.Remove(m.Aircraft);
            group.Order.Add(m.Aircraft);
            Egressing[m.Aircraft] = new EgressInfo { Group = group, Start = Time.time, Callsign = m.Callsign };
            Retreated.Add(m.Aircraft);
            m.Alive = false; // out of this fight: taken off the map at the edge, it is no loss
        }
        Plugin.Log.LogInfo($"{group.Order.Count} of {enc.SquadronName} got away; {enc.Members.Count(m => m.Launched && m.Alive)} drone(s) fight on.");
    }

    private static void StartEgress(ActiveEncounter enc)
    {
        Aircraft player = TargetAircraft(enc) ?? Session.LocalAircraft;
        bool havePlayer = player != null;
        // Lead first, then the rest in squadron order: that is the order of the slots.
        var survivors = enc.Members.Where(m => m.Alive && m.Aircraft != null && !m.Aircraft.disabled)
                                   .OrderByDescending(m => m.Lead).ToList();
        if (survivors.Count == 0) return;

        enc.FormationHeld = false;
        var group = new EgressGroup { Kind = enc.Formation, Direction = ExitDirection(survivors[0].Aircraft, havePlayer ? player : null) };
        foreach (var m in survivors)
        {
            AceAircraft.Remove(m.Aircraft); // no longer hunts the player
            group.Order.Add(m.Aircraft);
            Egressing[m.Aircraft] = new EgressInfo { Group = group, Start = Time.time, Callsign = m.Callsign };
            if (Convoy.VitalOf(enc) != null) Retreated.Add(m.Aircraft); // still jamming, powered and shooting back on the way out
        }
        Plugin.Log.LogInfo($"{survivors.Count} ace(s) of {enc.SquadronName} egressing; forming on {survivors[0].Callsign}.");
    }

    /// <summary>Removes egressing aces when they reach the map edge.</summary>
    private static void TickEgress()
    {
        if (Egressing.Count == 0) return;
        foreach (var pair in Egressing.ToList())
        {
            Aircraft a = pair.Key;
            if (a == null || a.disabled)
            {
                Egressing.Remove(a);
                continue;
            }
            bool edge = AtMapEdge(a);
            if (edge || Time.time - pair.Value.Start > EgressBackstopSeconds)
            {
                Despawn(a, pair.Value.Callsign);
                Plugin.Log.LogInfo($"{pair.Value.Callsign} egressed and was removed ({(edge ? "reached the map edge" : "time limit")}).");
            }
        }
    }

    private static bool Despawn(Aircraft aircraft, string callsign)
    {
        if (aircraft == null) return false;
        Egressing.Remove(aircraft);
        AceAircraft.Remove(aircraft);
        EncByAce.Remove(aircraft);
        try
        {
            var objects = NetworkManagerNuclearOption.i?.ServerObjectManager;
            if (objects != null && aircraft.Identity != null)
                objects.Destroy(aircraft.Identity, true);
            else
                Object.Destroy(aircraft.gameObject);
            return true;
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"Could not despawn {callsign}: {ex.Message}");
            return false;
        }
    }

    internal static void DebugReplayIntro()
    {
        if (_active is not { Ended: false })
        {
            Plugin.Log.LogWarning("Replay intro: no squadron is active.");
            return;
        }
        if (!IntroDirector.Begin(_active))
            Plugin.Log.LogWarning("Replay intro: intros are turned off (4. Intro > PlayIntro).");
    }

    private static void End(ActiveEncounter enc, string reason, bool announce = true)
    {
        IntroDirector.Drop(enc);
        Music.End(enc, reason);
        Stats.OnEnd(enc, reason);
        Rivals.OnEnd(enc, reason);
        enc.Ended = true;
        RadioDirector.Main.Ended(enc);
        if (reason is "defeated" or "withdraw") RadioEvents.SquadronGone(enc, reason == "defeated");
        if (enc.Supporting == null && enc.TargetHQ != null) CooldownUntil[enc.TargetHQ] = Time.time + Plugin.Cooldown.Value;
        if (announce)
            Chatter.Say(enc, reason == "withdraw" && Carrier.Escaped(enc) ? "dronesDone" : reason, reason == "withdraw" ? enc.Members.FirstOrDefault(m => m.Alive && !m.Launched) : null, 1f, closes: true, beaten: reason == "defeated");
        // (An ace on its way out still knows whose flight it was: another squadron may be up by then.)
        foreach (var m in enc.Members) AceAircraft.Remove(m.Aircraft);
        Plugin.Log.LogInfo($"Encounter with {enc.SquadronName} ended: {reason}.");
    }
}
