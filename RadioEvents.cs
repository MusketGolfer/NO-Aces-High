using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// The things worth a word that nothing else in the mod notices: who has been hit, whose missiles miss, who has been lost
/// sight of. Looked at once a second per flight; the rest comes from the game's own events (Patches, KillWatch,
/// Encounters). It only watches: nothing here steers, aims or decides.
/// </summary>
internal static class RadioEvents
{
    private const float Interval = 1f;
    private const float NuclearRange = 40000f;

    /// <summary>What the last look at one flight saw.</summary>
    internal sealed class Watch
    {
        public float Next;
        public readonly Dictionary<AceMember, Pilot> Pilots = new();
        public Aircraft Target;             // whoever they are after
        public float TargetHealth = 1f;
        public readonly Dictionary<Missile, AceMember> Shots = new(); // theirs, on the way to the target
        public float Unseen = -1f;          // since when the target has been off their scopes
        public bool Gone;                   // ... and somebody has said so
        public PersistentID LastKiller;
        public float LastKillAt = -999f;
        public bool Long, NoObjective;      // asked for already (once each, whether or not there was a line for it)

        internal sealed class Pilot
        {
            public float Health = 1f, Called = 1f; // now, and when a hit was last called
            public int Incoming;
            public float ChasedSince = -1f, FreeSince = -1f;
            public bool Helped;
        }
    }

    private static readonly AccessTools.FieldRef<Unit, Dictionary<PersistentID, float>> Credit =
        AccessTools.FieldRefAccess<Unit, Dictionary<PersistentID, float>>("damageCredit");
    private static readonly Dictionary<Unit, FactionHQ> Carriers = new();
    private static float _nextCarriers;

    internal static void Reset()
    {
        Carriers.Clear();
        _nextCarriers = 0f;
    }

    internal static void Apply(Harmony harmony) =>
        Patches.Patch(harmony, "nuclear detonations on the radio", AccessTools.Method(typeof(Missile), nameof(Missile.Detonate)), prefix: nameof(DetonatePrefix), owner: typeof(RadioEvents));

    private static bool Talkative => Plugin.ChatterEnabled.Value;

    private static void Ask(ActiveEncounter enc, string key, AceMember speaker, float delay, AceMember subject = null, Func<bool> stillTrue = null)
    {
        if (Talkative) RadioDirector.Main.Request(enc, key, speaker, delay, subject: subject, stillTrue: stillTrue);
    }

    internal static void Tick(ActiveEncounter enc, Aircraft target)
    {
        float now = Time.time;
        var state = RadioState.Of(enc, now);
        var w = state.Watch ??= new Watch();
        if (now < w.Next) return;
        w.Next = now + Interval;

        foreach (var m in enc.Members)
            if (RadioCast.InFight(enc, m)) Look(enc, state, w, m, now);
        LookAtTarget(enc, state, w, target, now);
        if (!w.Long && state.InFight(now) > 300f)
        {
            w.Long = true;
            Ask(enc, "extendedFight", null, 0f);
        }
        // (Nothing of the kind for a squadron built around one aircraft: its job stays its own business.)
        if (!w.NoObjective && enc.Mission != AceMission.Hunt && Convoy.VitalOf(enc) == null && ObjectiveGone(enc, state))
        {
            w.NoObjective = true;
            Ask(enc, "objectiveLost", null, 1.5f);
        }
        if (now >= _nextCarriers) { _nextCarriers = now + 5f; LookAtCarriers(); }
    }

    private static void Look(ActiveEncounter enc, RadioState state, Watch w, AceMember m, float now)
    {
        if (!w.Pilots.TryGetValue(m, out var p)) w.Pilots[m] = p = new Watch.Pilot();
        var a = m.Aircraft;
        float health = SquadronHealth.Health(a);
        bool hit = health < p.Health - 0.01f;
        p.Health = health;
        if (health < p.Called - 0.06f)
        {
            p.Called = health;
            RadioMoods.Did(enc, m, "memberDamaged", now);
            Ask(enc, "memberDamaged", m, 0.6f);
        }

        int incoming = a.GetMissileWarningSystem()?.knownMissiles.Count ?? 0;
        if (!hit)
            for (int i = incoming; i < p.Incoming; i++) RadioMoods.Did(enc, m, "evade", now);
        p.Incoming = incoming;

        // Chased for a while, then free of it because a squadmate stepped in.
        bool chased = false;
        foreach (var h in Encounters.HuntedAircraft(a))
        {
            if (h == null || h.disabled) continue;
            Vector3 to = a.transform.position - h.transform.position;
            if (to.sqrMagnitude < 2500f * 2500f && Vector3.Angle(a.transform.forward, to) < 60f && Vector3.Angle(h.transform.forward, to) < 40f) { chased = true; break; }
        }
        if (chased)
        {
            if (p.ChasedSince < 0f) p.ChasedSince = now;
            p.FreeSince = -1f;
            p.Helped |= PostStall.IsCovered(a);
        }
        else if (p.ChasedSince >= 0f)
        {
            if (p.FreeSince < 0f) p.FreeSince = now;
            else if (now - p.FreeSince >= 3f)
            {
                if (p.Helped && p.FreeSince - p.ChasedSince >= 4f)
                {
                    RadioMoods.Did(enc, m, "memberSaved", now);
                    Ask(enc, "memberSaved", m, 0f);
                }
                p.ChasedSince = p.FreeSince = -1f;
                p.Helped = false;
            }
        }
    }

    private static void LookAtTarget(ActiveEncounter enc, RadioState state, Watch w, Aircraft target, float now)
    {
        if (w.Target != null && w.Target.disabled)
        {
            var lost = w.Target;
            w.Target = null;
            w.Shots.Clear();
            bool human = lost.Player != null, out_ = false;
            try { out_ = lost.pilots is { Length: > 0 } && lost.pilots[0] != null && lost.pilots[0].ejected; } catch { /* gone */ }
            if (human && out_ && enc.Supporting == null) Ask(enc, "playerEjected", null, 2.5f);
        }
        if (target == null || target.disabled) return;
        float health = SquadronHealth.Health(target);
        if (target != w.Target)
        {
            w.Target = target;
            w.TargetHealth = health;
            w.Shots.Clear();
            w.Unseen = -1f;
            w.Gone = false;
            state.Missed = 0;
            state.TargetHit = false;
        }
        bool hit = health < w.TargetHealth - 0.03f;
        if (hit && Whose(enc, target) is { } shooter)
        {
            RadioMoods.Did(enc, shooter, "playerDamaged", now);
            if (enc.Supporting == null) Ask(enc, "playerDamaged", shooter, 0.5f, stillTrue: () => target != null && !target.disabled);
        }
        w.TargetHealth = health;

        // Their missiles: one that is no longer on its way and did nothing has missed.
        var warning = target.GetMissileWarningSystem();
        if (warning != null)
        {
            if (w.Shots.Count > 0)
                foreach (var shot in w.Shots.Keys.Where(s => s == null || s.disabled || !warning.knownMissiles.Contains(s)).ToList())
                {
                    var by = w.Shots[shot];
                    w.Shots.Remove(shot);
                    if (hit) continue;
                    RadioMoods.Did(enc, by, "missed", now);
                    if (state.Missed >= 4 && RadioCast.InFight(enc, by)) Ask(enc, "failedAttack", by, 0.8f);
                }
            foreach (var shot in warning.knownMissiles)
                if (shot != null && !w.Shots.ContainsKey(shot) && Member(enc, shot.ownerID) is { } by) w.Shots[shot] = by;
        }

        // Off their scopes for a while, and back.
        if (state.FightSince < 0f || enc.EnemyHQ == null || enc.Supporting != null) return;
        bool seen = true;
        try { seen = enc.EnemyHQ.IsTargetBeingTracked(target); } catch { /* no tracking */ }
        if (!seen)
        {
            if (w.Unseen < 0f) w.Unseen = now;
            else if (!w.Gone && now - w.Unseen >= 6f)
            {
                w.Gone = true;
                Ask(enc, "playerDisappeared", null, 0f, stillTrue: () => w.Gone);
            }
        }
        else
        {
            if (w.Gone) Ask(enc, "playerReacquired", null, 0f, stillTrue: () => !w.Gone);
            w.Unseen = -1f;
            w.Gone = false;
        }
    }

    private static AceMember Member(ActiveEncounter enc, PersistentID id)
    {
        foreach (var m in enc.Members)
            if (m.Aircraft != null && m.Aircraft.persistentID.Equals(id)) return m;
        return null;
    }

    /// <summary>The ace of this flight with the most damage done to it, if any.</summary>
    private static AceMember Whose(ActiveEncounter enc, Unit u)
    {
        try
        {
            var credit = Credit(u);
            AceMember best = null;
            float most = 0f;
            foreach (var m in enc.Members)
                if (RadioCast.InFight(enc, m) && credit != null && credit.TryGetValue(m.Aircraft.persistentID, out float c) && c > most) { most = c; best = m; }
            return best;
        }
        catch { return null; }
    }

    private static bool ObjectiveGone(ActiveEncounter enc, RadioState state)
    {
        bool any = false;
        foreach (var u in GroundWar.Targets(enc))
        {
            if (u == null) continue;
            any = true;
            if (!u.disabled) return false;
        }
        return any && state.InFight(Time.time) > 5f;
    }

    /// <summary>An ace is down: who did it, and how. (Called before the loss is reported, while the damage is still known.)</summary>
    internal static void AceDown(ActiveEncounter enc, AceMember member)
    {
        try
        {
            var a = member.Aircraft;
            if (a == null || member.Launched || enc.Supporting != null) return;
            var credit = Credit(a);
            if (credit == null || credit.Count == 0) return;
            var top = credit.OrderByDescending(c => c.Value).First().Key;
            if (!UnitRegistry.TryGetUnit(top, out Unit u) || u is not Aircraft { Player: not null } killer) return;
            float now = Time.time;
            var w = RadioState.Of(enc, now).Watch ??= new Watch();
            bool again = w.LastKiller.Equals(top) && now - w.LastKillAt < 30f;
            w.LastKiller = top;
            w.LastKillAt = now;
            if (again) Ask(enc, "playerMultiKill", null, 3f, member);
            else if (LossLog.WasGuns(a) && Vector3.Distance(killer.transform.position, a.transform.position) < 2500f) Ask(enc, "playerGunsKill", null, 3f, member);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Radio: could not read who shot an ace down: " + ex.Message); }
    }

    /// <summary>A squadron has left or been beaten: the one that fought it has a word.</summary>
    internal static void SquadronGone(ActiveEncounter enc, bool beaten)
    {
        foreach (var e in Encounters.Live.ToList())
            if (e != enc && (e.Supporting == enc || enc.Supporting == e)) Ask(e, beaten ? "rivalDefeated" : "rivalWithdraw", null, 3f);
    }

    internal static void BaseLost(FactionHQ side)
    {
        foreach (var e in Encounters.Live.ToList())
            if (e.EnemyHQ == side) Ask(e, "baseLost", null, 2f);
    }

    private static void LookAtCarriers()
    {
        foreach (var pair in Carriers.ToList())
        {
            if (pair.Key != null && !pair.Key.disabled) continue;
            Carriers.Remove(pair.Key);
            foreach (var e in Encounters.Live.ToList())
                if (e.EnemyHQ == pair.Value) Ask(e, "carrierLost", null, 2f);
        }
        foreach (var hq in FactionRegistry.GetAllHQs())
        {
            if (hq == null) continue;
            foreach (var b in hq.GetAirbases())
                if (b != null && b.TryGetAttachedUnit(out var ship) && ship is Ship && !ship.disabled) Carriers[ship] = hq;
        }
    }

    private static void DetonatePrefix(Missile __instance)
    {
        try
        {
            if (__instance == null || __instance.disabled || !Session.Authoritative || __instance.GetWeaponInfo() is not { nuclear: true } || !__instance.IsArmed()) return;
            foreach (var e in Encounters.Live.ToList())
            {
                AceMember near = null;
                foreach (var m in e.Members)
                    if (RadioCast.InFight(e, m) && Vector3.Distance(m.Aircraft.transform.position, __instance.transform.position) < NuclearRange) { near = m; break; }
                if (near != null) Ask(e, "nuclearDetonation", near, 1.2f);
            }
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Radio: nuclear detonation: " + ex.Message); }
    }
}
