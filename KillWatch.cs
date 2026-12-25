using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Kill calls. Twice a second it notes what each flight is after (the pilots of the side it hunts, the rival ace
/// flight, its ground mission's targets); when one of those goes down with an ace holding the most damage credit,
/// that ace says so:
/// - "splash": an aircraft (the hunted pilot or anyone flying with them),
/// - "aceKill": an ace of the rival flight,
/// - "radarKill": a radar or SAM site, "shipKill": a ship, "groundKill": anything else on the ground.
/// Ground calls are rationed (a strike can wipe out a column in seconds); air kills always get a line.
/// </summary>
internal static class KillWatch
{
    private static readonly AccessTools.FieldRef<Unit, Dictionary<PersistentID, float>> Credit =
        AccessTools.FieldRefAccess<Unit, Dictionary<PersistentID, float>>("damageCredit");

    private const float Interval = 0.5f;
    private const float GroundGap = 12f;   // s between ground kill calls per flight
    private const float GroundChance = 0.7f;

    private static readonly Dictionary<Unit, (ActiveEncounter enc, string key)> Watched = new();
    private static readonly Dictionary<ActiveEncounter, float> NextGroundCall = new();
    private static float _next;

    internal static void Reset()
    {
        Watched.Clear();
        NextGroundCall.Clear();
    }

    internal static void Tick()
    {
        if (!Plugin.ChatterEnabled.Value) return;
        float now = Time.time;
        if (now < _next) return;
        _next = now + Interval;

        // Anything watched that went down since the last look.
        foreach (var kv in Watched.ToList())
        {
            var unit = kv.Key;
            if (unit != null && !unit.disabled) continue;
            Watched.Remove(unit);
            if (unit == null) continue; // destroyed outright: no credit to read
            Called(unit, kv.Value.enc, kv.Value.key, now);
        }

        var live = Encounters.Live.ToList();
        foreach (var enc in live)
        {
            foreach (var p in Session.FlyingPlayers(enc.TargetHQ))
                if (p.Aircraft != null && !p.Aircraft.disabled) Watch(p.Aircraft, enc, "splash");
            var target = Encounters.TargetAircraft(enc);
            if (target != null && !target.disabled) Watch(target, enc, Encounters.IsAce(target) ? "aceKill" : "splash");
            foreach (var m in enc.Members)
                if (m.Alive && Wingmen.TryGetSplit(m.Aircraft, out var own)) Watch(own, enc, "splash");
            var rival = Encounters.RivalOf(enc);
            if (rival != null)
                foreach (var m in rival.Members)
                    if (m.Alive && m.Aircraft != null && !m.Aircraft.disabled) Watch(m.Aircraft, enc, "aceKill");
            if (enc.Mission != AceMission.Hunt)
                foreach (var u in GroundWar.Targets(enc))
                    if (u != null && !u.disabled) Watch(u, enc, u is Ship ? "shipKill" : u.HasRadarEmission() || GroundWar.IsAirDefence(u) ? "radarKill" : "groundKill");
        }
    }

    private static void Watch(Unit u, ActiveEncounter enc, string key)
    {
        if (!Watched.ContainsKey(u)) Watched[u] = (enc, key);
    }

    private static void Called(Unit unit, ActiveEncounter enc, string key, float now)
    {
        if (enc == null || enc.Ended) return;
        Dictionary<PersistentID, float> credit;
        try { credit = Credit(unit); }
        catch { return; }
        if (credit == null || credit.Count == 0) return;
        var top = credit.OrderByDescending(c => c.Value).First().Key;
        // Whichever live flight's ace did it speaks (a rival's kill is that flight's line, not the watcher's).
        foreach (var e in Encounters.Live)
        {
            var killer = e.Members.FirstOrDefault(m => m.Alive && m.Aircraft != null && m.Aircraft.persistentID.Equals(top));
            if (killer == null) continue;
            bool ground = key is "groundKill" or "radarKill" or "shipKill";
            if (ground)
            {
                if (NextGroundCall.TryGetValue(e, out float at) && now < at) return;
                if (key == "groundKill" && Random.value > GroundChance) return;
                NextGroundCall[e] = now + GroundGap;
            }
            Plugin.Log.LogInfo($"{killer.Callsign} of {e.SquadronName}: {key} ({unit.unitName}).");
            if (!ground) RadioMoods.Did(e, killer, key, now);
            Chatter.Say(e, key, killer, 0.8f);
            return;
        }
    }
}
