using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// A vital aircraft (Convoy) carrying drones in its bays (the game's airdrop Hammerheads, weapons of type MountedUnit).
///
/// - It drops them one at a time in reach of its objective; the air-to-air ones earlier if somebody comes close.
/// - Each falls clear with its controls locked for 4 s (the game's own doing), then joins the squadron as an ace: the
///   air-to-air ones hunt the pilot the squadron is after, the air-to-ground ones go for the objective.
/// - Nothing takes a drone back aboard, so with the last one out the carrier makes for the edge of the map, its escort
///   round it as before. Shot down on the way, the squadron is beaten like any convoy. Once it is away the drones are on
///   their own, and the encounter ends when they are finished.
/// </summary>
internal static class Carrier
{
    private const float ReleaseRange = 30000f;   // m from the objective
    private const float DefendRange = 30000f;    // m: a hostile aircraft this close brings out the air-to-air drones
    private const float Interval = 2.5f;         // s between drops
    private const float FallClear = 5f;          // s after its drop a drone is made an ace (locked controls, and clear of the carrier)
    private const float MinHeight = 500f;        // m above the ground for a drone on its way
    private const float LeaveAt = 5000f;         // m from the edge: the carrier and its escort are away
    private const float WorkSeconds = 360f;      // the drones' time to do their work once the last is out
    private const float Fuel = 0.6f;             // the game drops them nearly dry

    private sealed class State
    {
        public readonly List<(WeaponStation station, MountedUnit drone, bool strike)> Load = new();
        public readonly List<(Aircraft a, float at, bool strike, string name)> Falling = new();
        public (bool strike, string name, float until) Expect;
        public float NextDrop, LastDrop = -1f;
        public int Dropped, Joined;
        public Vector3 Exit; // the way home, once empty
        public bool Leaving, Escaped, Told;
    }

    private static readonly Dictionary<ActiveEncounter, State> States = new();

    internal static void Reset() => States.Clear();

    /// <summary>The state of a flight whose vital aircraft came with drones, else null.</summary>
    private static State Of(ActiveEncounter enc)
    {
        if (enc == null) return null;
        if (States.TryGetValue(enc, out var s)) return s;
        var a = Convoy.VitalAircraft(enc);
        if (a?.weaponStations == null || a.weaponStations.Count == 0) return null;
        s = new State();
        foreach (var st in a.weaponStations)
            if (st?.WeaponInfo != null && st.WeaponInfo.mountedUnit && st.Weapons != null)
                foreach (var d in st.Weapons.OfType<MountedUnit>())
                    if (d.definition is AircraftDefinition) s.Load.Add((st, d, (st.WeaponInfo.weaponName ?? "").Contains("A2G")));
        s.Load.Sort((x, y) => x.strike.CompareTo(y.strike)); // fighters out first
        States[enc] = s = s.Load.Count > 0 ? s : null;
        if (s != null) Plugin.Log.LogInfo($"{enc.SquadronName}: {a.unitName} carries {s.Load.Count} drones ({s.Load.Count(d => d.strike)} for the ground).");
        return s;
    }

    /// <summary>This aircraft is a drone carrier, loaded or empty.</summary>
    internal static bool Is(Aircraft a) => a != null && Encounters.EncounterOf(a) is { Ended: false } enc && Convoy.VitalAircraft(enc) == a && Of(enc) != null;

    /// <summary>Drops what is due and takes in the drones that have fallen clear. Called a few times a second (Convoy.Serve).</summary>
    internal static void Tick(ActiveEncounter enc, Aircraft a)
    {
        var s = Of(enc);
        if (s == null) return;
        float now = Time.time;

        for (int i = s.Falling.Count - 1; i >= 0; i--)
        {
            var f = s.Falling[i];
            if (f.a != null && !f.a.disabled && now - f.at < FallClear) continue;
            s.Falling.RemoveAt(i);
            if (f.a == null || f.a.disabled) continue;
            Encounters.Join(enc, new AceMember
            {
                Aircraft = f.a, Callsign = f.name, PilotName = "", Launched = true,
                Role = f.strike ? AceRole.Strike : AceRole.Fighter,
            });
            s.Joined++;
        }
        if (s.Leaving && !s.Told && s.Falling.Count == 0)
        {
            // (announce: carries the grown flight to multiplayer clients.)
            s.Told = true;
            Chatter.Say(enc, "vitalLeaving", Convoy.VitalOf(enc), 1f, announce: true);
        }
        if (s.Leaving && !s.Escaped && Encounters.NearMapEdge(a, LeaveAt))
        {
            s.Escaped = true;
            Encounters.Depart(enc, enc.Members.Where(m => !m.Launched).ToList(), s.Exit);
            Chatter.Say(enc, "vitalAway", null, 1f, Convoy.VitalOf(enc)?.Callsign);
            return;
        }

        if (s.Load.Count == 0 || now < s.NextDrop || now < s.Expect.until || a.radarAlt < 1000f || IntroGate.HoldingFor(a)) return;
        Vector3 to = enc.MissionPoint - a.GlobalPosition();
        to.y = 0f;
        bool there = to.magnitude < ReleaseRange;
        var next = s.Load[0];
        if (!there && (next.strike || !HostileNear(enc, a))) return;
        s.Load.RemoveAt(0);
        s.NextDrop = now + Interval;
        if (next.drone == null || next.drone.GetAmmoLoaded() == 0 || !next.drone.IsAttached()) { if (s.Load.Count == 0) TurnForHome(enc, a, s); return; } // shot off
        s.Dropped++;
        s.Expect = (next.strike, NameOf(enc, s.Dropped), now + 2f);
        try
        {
            next.drone.Fire(a, null, a.rb != null ? a.rb.velocity : Vector3.zero, next.station, default);
            next.station.AccountAmmo();
            next.station.Updated();
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Drone release failed: " + ex.Message); }
        if (s.LastDrop < 0f) Chatter.Say(enc, "vitalLaunch", Convoy.VitalOf(enc), 0.5f);
        s.LastDrop = now;
        if (s.Load.Count == 0) TurnForHome(enc, a, s);
    }

    private static void TurnForHome(ActiveEncounter enc, Aircraft a, State s)
    {
        s.Leaving = true;
        if (s.LastDrop < 0f) s.LastDrop = Time.time;
        s.Exit = Encounters.ExitDirection(a, Encounters.TargetOf(a));
        Plugin.Log.LogInfo($"{enc.SquadronName}: {a.unitName} is empty and turns for home.");
    }

    private static bool HostileNear(ActiveEncounter enc, Aircraft a)
    {
        foreach (var h in Encounters.SideAircraft(enc.TargetHQ))
            if (h != null && !h.disabled && h.radarAlt > 5f && (h.GlobalPosition() - a.GlobalPosition()).magnitude < DefendRange &&
                enc.EnemyHQ != null && enc.EnemyHQ.IsTargetPositionAccurate(h, 1000f)) return true;
        return false;
    }

    private static string NameOf(ActiveEncounter enc, int n)
    {
        var names = enc.Def?.Members?.FirstOrDefault(m => m is { Vital: true })?.Drones;
        if (names != null && n <= names.Count && !string.IsNullOrWhiteSpace(names[n - 1])) return names[n - 1];
        return $"{Convoy.VitalOf(enc)?.Callsign ?? enc.SquadronName} drone {n}";
    }

    /// <summary>
    /// Two corrections to the stock AI for a dropped drone. In its missile mode it flies on to where the target was when it
    /// took aim (nudged further off by every threat), and passes a crossing target without a shot. And each radar that
    /// touches it lowers its height, down to the treetops, where it hits a hill sooner or later.
    /// </summary>
    internal static void Steer(Aircraft a, Unit target, string mode, ref GlobalPosition destination, ref float targetHeight)
    {
        if (a == null || States.Count == 0 || Encounters.EncounterOf(a) is not { Ended: false } enc || !States.ContainsKey(enc)) return;
        if (!enc.Members.Any(m => m.Launched && m.Aircraft == a)) return;
        targetHeight = Mathf.Max(targetHeight, MinHeight);
        if (mode == "UsingMissiles" && target != null && !target.disabled && a.NetworkHQ != null && a.NetworkHQ.TryGetKnownPosition(target, out var at))
            destination = at + (target.rb != null ? target.rb.velocity * Mathf.Min((at - a.GlobalPosition()).magnitude / 900f, 20f) : Vector3.zero);
    }

    /// <summary>Empty: the way out.</summary>
    internal static bool TryGetExit(ActiveEncounter enc, out Vector3 to)
    {
        to = default;
        if (Of(enc) is not { Leaving: true } s || Time.time - s.LastDrop < 3f) return false; // straight on while the last one falls clear
        to = s.Exit * 10000f;
        return true;
    }

    /// <summary>The carrier got away: losing it is no longer possible, and only its drones are left to fight.</summary>
    internal static bool Escaped(ActiveEncounter enc) => enc != null && States.TryGetValue(enc, out var s) && s is { Escaped: true };

    /// <summary>The drones have done what they can: gone, on their way out, or out of time.</summary>
    internal static bool DronesDone(ActiveEncounter enc)
    {
        if (!States.TryGetValue(enc, out var s) || s == null) return true;
        if (Time.time - s.LastDrop > WorkSeconds) return true;
        return !enc.Members.Any(m => m.Launched && m.Alive && m.Aircraft != null && !m.Aircraft.disabled && !Encounters.IsEgressing(m.Aircraft));
    }

    // ---- the game's spawn of a dropped drone ------------------------------------------------------------

    internal static void Apply(Harmony harmony)
    {
        Patches.Patch(harmony, "drones dropped by a carrier",
            AccessTools.Method(typeof(Spawner), nameof(Spawner.SpawnAircraft)),
            prefix: nameof(SpawnPrefix), postfix: nameof(SpawnPostfix), owner: typeof(Carrier));
        Patches.Patch(harmony, "a drone carrier flies its own mission",
            AccessTools.Method(typeof(AIPilotCombatModes), "AssessHQTargets"),
            prefix: nameof(AssessPrefix), owner: typeof(Carrier));
    }

    /// <summary>The game would take a jet with drones or cargo aboard for a transport, and fly it to its own nearest base.</summary>
    private static bool AssessPrefix(AIPilotCombatModes __instance)
    {
        try { var a = Patches.StateAircraft(__instance); return !Is(a) && !Airlift.Is(a); }
        catch { return true; }
    }

    private static void SpawnPrefix(ref float fuelLevel, ref LiveryKey livery, GameObject prefab, GlobalPosition globalPosition, FactionHQ HQ,
        ref string uniqueName, ref float skill, ref float bravery, out ActiveEncounter __state)
    {
        __state = null;
        try
        {
            if (uniqueName != null || HQ == null || States.Count == 0) return;
            foreach (var pair in States)
            {
                var (enc, s) = (pair.Key, pair.Value);
                if (s == null || enc.Ended || enc.EnemyHQ != HQ || Time.time > s.Expect.until || s.Expect.name == null) continue;
                var a = Convoy.VitalAircraft(enc);
                if (a == null || (a.GlobalPosition() - globalPosition).magnitude > 80f) continue;
                uniqueName = s.Expect.name;
                fuelLevel = Mathf.Max(fuelLevel, Fuel);
                AceSpawner.DroneSkill(enc, prefab, ref livery, ref skill, ref bravery);
                __state = enc;
                return;
            }
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Drone spawn: " + ex.Message); }
    }

    private static void SpawnPostfix(Aircraft __result, ActiveEncounter __state)
    {
        if (__state == null || __result == null || !States.TryGetValue(__state, out var s) || s == null) return;
        s.Falling.Add((__result, Time.time, s.Expect.strike, s.Expect.name));
        Plugin.Log.LogInfo($"{__state.SquadronName}: dropped {s.Expect.name} ({(s.Expect.strike ? "ground attack" : "air to air")}), {s.Load.Count} left aboard.");
        s.Expect = default;
    }
}
