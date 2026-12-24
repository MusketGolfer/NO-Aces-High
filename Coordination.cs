using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Squadrons with "coordinated": true fight as one system (Cathedral). Host only, once the formation has broken:
/// - shared targeting: the flight's aces are dealt out in pairs over the nearest hostiles (all on one if there is only one);
/// - timed salvos: the shots at one target come from several jets and are released so that they arrive together, the
///   farthest first. They fly on the side's shared track, so the shooters may be dark;
/// - no waste: nobody adds a missile to a target that already has enough on the way.
/// </summary>
internal static class Coordination
{
    private const float AssignEvery = 1f, SalvoGap = 4f, SolutionWait = 8f;
    private const float RangeShare = 0.7f;      // of the maximum range: other aces open fire from about here too
    private const float MissileSpeed = 850f;    // m/s, average over the flight: only differences between shooters matter
    private const float CloseRange = 6000f;     // inside this an ace may take its own shot
    private const int EnoughInAir = 2;

    private sealed class Shot { public Aircraft By; public float At; }
    private sealed class Group
    {
        public Aircraft Target;
        public readonly List<Shot> Pending = new();
        public float SolutionSince = -1f, NextSalvo, NextFix;
        public int Salvo;
    }
    private sealed class State
    {
        public float NextAssign;
        public readonly Dictionary<Aircraft, Aircraft> Assigned = new();
        public readonly Dictionary<Aircraft, Group> Groups = new();
    }

    private static readonly Dictionary<ActiveEncounter, State> States = new();
    // Shots in the air, followed for the log (did they arrive together?).
    private sealed class Track { public Missile M; public Aircraft Target; public string Salvo; public float Best = float.MaxValue, BestAt; }
    private static readonly List<Track> Tracks = new();
    private static readonly Dictionary<Aircraft, (int n, float at)> InAirCache = new();
    private static int _salvos;

    internal static void Reset() { States.Clear(); Tracks.Clear(); InAirCache.Clear(); Newest.Clear(); _salvos = 0; }

    internal static bool Uses(ActiveEncounter enc) => enc?.Def?.Coordinated == true && enc.Mission == AceMission.Hunt;

    internal static bool TryGetAssigned(ActiveEncounter enc, Aircraft a, out Aircraft target)
    {
        target = null;
        return a != null && enc != null && States.TryGetValue(enc, out var s) && s.Assigned.TryGetValue(a, out target) && target != null && !target.disabled;
    }

    /// <summary>False when some target of the flight is off its side's scope: time to switch the radars on.</summary>
    internal static bool AllTracked(ActiveEncounter enc)
    {
        if (!States.TryGetValue(enc, out var s) || enc.EnemyHQ == null) return true;
        foreach (var t in s.Assigned.Values.Distinct())
            if (t != null && !t.disabled && !enc.EnemyHQ.IsTargetBeingTracked(t)) return false;
        return true;
    }

    /// <summary>An ace's own shot (not part of a salvo) should wait: too far, a salvo is due, or enough is on the way.</summary>
    internal static bool Holds(Aircraft a, Unit target)
    {
        var enc = Encounters.EncounterOf(a);
        if (enc is not { Ended: false } || !Uses(enc) || target is not Aircraft t) return false;
        if ((t.transform.position - a.transform.position).sqrMagnitude > CloseRange * CloseRange) return true;
        if (States.TryGetValue(enc, out var s) && s.Groups.TryGetValue(t, out var g) && g.Pending.Count > 0) return true;
        return InAir(enc, t) >= EnoughInAir;
    }

    /// <summary>Pilot.Fire: the game's own AI pulling the trigger.</summary>
    internal static bool FirePrefix(Pilot __instance)
    {
        try
        {
            var a = __instance != null ? __instance.aircraft : null;
            if (a == null || !Encounters.IsAce(a)) return true;
            var info = a.weaponManager?.currentWeaponStation?.WeaponInfo;
            if (info == null || !info.missile || info.gun || info.effectiveness.antiAir < 0.5f) return true;
            var list = a.weaponManager.GetTargetList();
            return list == null || list.Count == 0 || !Holds(a, list[0]);
        }
        catch { return true; }
    }

    private static int InAir(ActiveEncounter enc, Aircraft target)
    {
        float now = Time.time;
        if (InAirCache.TryGetValue(target, out var c) && now - c.at < 0.2f) return c.n;
        int n = 0;
        foreach (var u in UnitRegistry.allUnits)
            if (u is Missile m && !m.disabled && m.targetID == target.persistentID && m.NetworkHQ == enc.EnemyHQ) n++;
        InAirCache[target] = (n, now);
        return n;
    }

    internal static void Tick()
    {
        foreach (var enc in Encounters.Live.ToList())
        {
            if (enc.Ended || enc.FormationHeld || !Uses(enc) || IntroGate.HoldingFor(enc)) continue;
            try { Run(enc); }
            catch (Exception ex) { Plugin.Log.LogWarning("Coordination failed: " + ex.Message); }
        }
        Follow();
    }

    private static void Run(ActiveEncounter enc)
    {
        if (!States.TryGetValue(enc, out var s))
        {
            foreach (var old in States.Keys.Where(e => e.Ended).ToList()) States.Remove(old);
            States[enc] = s = new State();
        }
        float now = Time.time;
        var flight = Encounters.SquadOf(enc).Where(a => a != null && !a.disabled && !Encounters.IsEgressing(a)).ToList();
        if (flight.Count == 0) return;
        if (now >= s.NextAssign) { s.NextAssign = now + AssignEvery; Assign(enc, s, flight); }

        foreach (var g in s.Groups.Values)
        {
            if (g.Target == null || g.Target.disabled) { g.Pending.Clear(); continue; }
            // Ground control keeps the shared picture up: a target nobody sees gets a new fix every 3 s.
            if (now >= g.NextFix && enc.EnemyHQ != null && !enc.EnemyHQ.IsTargetBeingTracked(g.Target))
            {
                g.NextFix = now + 3f;
                enc.EnemyHQ.RpcUpdateTrackingInfo(g.Target.persistentID);
            }
            foreach (var shot in g.Pending.ToList())
            {
                if (now < shot.At) continue;
                if (shot.By == null || shot.By.disabled || now > shot.At + 3f) { g.Pending.Remove(shot); continue; }
                var st = Weapon(shot.By, g.Target);
                if (st == null) continue;
                Launch(shot.By, st, g.Target, g.Salvo);
                g.Pending.Remove(shot);
            }
            if (g.Pending.Count == 0) Plan(enc, s, g, flight, now);
        }
    }

    private static void Assign(ActiveEncounter enc, State s, List<Aircraft> flight)
    {
        Vector3 mid = flight.Aggregate(Vector3.zero, (v, a) => v + a.transform.position) / flight.Count;
        var main = Encounters.TargetAircraft(enc);
        var hostiles = Encounters.HuntedAircraft(flight[0]).Append(main).Where(h => h != null && !h.disabled).Distinct()
            .Select(h => (h, d: (h.transform.position - mid).magnitude * (h == main ? 0.7f : 1f) * (s.Groups.ContainsKey(h) ? 0.85f : 1f)))
            .Where(x => x.d < 45000f || x.h == main).OrderBy(x => x.d).Select(x => x.h)
            .Take(Mathf.Max(1, (flight.Count + 1) / 2)).ToList();
        s.Assigned.Clear();
        if (hostiles.Count == 0) { s.Groups.Clear(); return; }
        foreach (var gone in s.Groups.Keys.Where(k => !hostiles.Contains(k)).ToList()) s.Groups.Remove(gone);
        var free = new List<Aircraft>(flight);
        // Round by round: each target gets its nearest free jet, then its second, and so on.
        while (free.Count > 0)
            foreach (var h in hostiles)
            {
                if (free.Count == 0) break;
                var a = free.OrderBy(x => (x.transform.position - h.transform.position).sqrMagnitude).First();
                free.Remove(a);
                s.Assigned[a] = h;
            }
        foreach (var h in hostiles)
            if (!s.Groups.ContainsKey(h)) s.Groups[h] = new Group { Target = h };
    }

    private static void Plan(ActiveEncounter enc, State s, Group g, List<Aircraft> flight, float now)
    {
        if (now < g.NextSalvo || InAir(enc, g.Target) > 0) return; // see what the last one does first
        if (enc.EnemyHQ == null || !enc.EnemyHQ.IsTargetPositionAccurate(g.Target, 200f)) { g.SolutionSince = -1f; return; }
        // Anyone with a shot may join in, the jets dealt this target first.
        var able = flight.Where(a => Weapon(a, g.Target) != null)
            .OrderBy(a => s.Assigned.TryGetValue(a, out var t) && t == g.Target ? 0 : 1).ToList();
        if (able.Count == 0) { g.SolutionSince = -1f; return; }
        if (g.SolutionSince < 0f) g.SolutionSince = now;
        int want = s.Groups.Count == 1 ? 3 : 2;
        if (able.Count < Mathf.Min(want, flight.Count) && now - g.SolutionSince < SolutionWait) return;

        var by = able.Take(want).Select(a => (a, t: (a.transform.position - g.Target.transform.position).magnitude / MissileSpeed)).ToList();
        float longest = by.Max(x => x.t);
        foreach (var (a, t) in by) g.Pending.Add(new Shot { By = a, At = now + (longest - t) });
        g.SolutionSince = -1f;
        g.NextSalvo = now + (longest - by.Min(x => x.t)) + SalvoGap;
        g.Salvo = ++_salvos;
        Plugin.Log.LogInfo($"{enc.SquadronName}: salvo {_salvos} at {g.Target.unitName}, {by.Count} jet(s) at " +
                           $"{string.Join("/", by.Select(x => $"{x.t * MissileSpeed / 1000f:0.0}"))} km, released over {longest - by.Min(x => x.t):0.0} s.");
        Encounters.Taunt(by[0].a, "salvo");
    }

    /// <summary>The missile this ace can use on the target right now: radar-guided at range, any close in.</summary>
    private static WeaponStation Weapon(Aircraft a, Aircraft target)
    {
        if (a.weaponStations == null || a.weaponManager == null) return null;
        Vector3 rel = target.transform.position - a.transform.position;
        float dist = rel.magnitude, off = Vector3.Angle(a.transform.forward, rel);
        WeaponStation best = null;
        foreach (var st in a.weaponStations)
        {
            var info = st?.WeaponInfo;
            if (info == null || st.Cargo || st.Ammo <= 0 || !AceSpawner.IsAirToAirMissile(info) || !st.Ready() || st.SalvoInProgress) continue;
            var req = info.targetRequirements;
            if (dist > req.maxRange * RangeShare || dist < Mathf.Max(req.minRange, 600f) || off > Mathf.Min(req.minAlignment, 30f)) continue;
            // Heat seekers first when both reach: the long-range shots are the scarce ones.
            if (best == null || !AceSpawner.IsRadarMissile(info)) best = st;
        }
        return best;
    }

    private static void Launch(Aircraft a, WeaponStation station, Aircraft target, int salvo)
    {
        var wm = a.weaponManager;
        wm.ClearTargetList();
        wm.AddTargetList(target);
        wm.SetActiveStation(station.Number);
        wm.Fire();
        InAirCache.Remove(target);
        Newest.Add((a, target, "salvo " + salvo, Time.time));
    }

    private static readonly List<(Aircraft by, Aircraft target, string salvo, float at)> Newest = new();

    /// <summary>Log how close each salvo missile came and when, so timing can be checked.</summary>
    private static void Follow()
    {
        float now = Time.time;
        foreach (var n in Newest.ToList())
        {
            if (now - n.at < 0.5f) continue;
            Newest.Remove(n);
            foreach (var u in UnitRegistry.allUnits)
                if (u is Missile m && !m.disabled && n.by != null && n.target != null && m.owner == n.by && m.targetID == n.target.persistentID && Tracks.All(t => t.M != m))
                { Tracks.Add(new Track { M = m, Target = n.target, Salvo = n.salvo }); break; }
        }
        for (int i = Tracks.Count - 1; i >= 0; i--)
        {
            var t = Tracks[i];
            bool over = t.M == null || t.M.disabled || t.Target == null;
            if (!over)
            {
                float d = (t.M.transform.position - t.Target.transform.position).magnitude;
                if (d < t.Best) { t.Best = d; t.BestAt = now; }
                over = t.Target.disabled || now - t.BestAt > 4f;
            }
            if (!over) continue;
            Tracks.RemoveAt(i);
            Plugin.Log.LogInfo($"Coordination: {t.Salvo} missile closest {t.Best:0} m at {t.BestAt:0.0} s.");
        }
    }
}
