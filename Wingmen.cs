using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Wingmen deciding for themselves, once the flight has broken formation, whether to stay on the squadron's target
/// or peel off after someone else on the hunted side:
/// - a pilot pointing at one of the aces from close behind (the most urgent),
/// - the target's own wingmen, so the lead gets the target alone,
/// - a support aircraft (no real air-to-air teeth: radar planes, transports, helicopters) nobody is guarding.
///
/// At most half the wingmen go (rounded down: a two-ship stays together), a lead in trouble calls them back, and a
/// wingman comes back once its own target is down, far off, or after a while. Tier sets how readily they go:
/// tier 1 sticks to the plan, tier 3 reads the fight. A squadron can set "wingmen": "pack" (never split) or "free"
/// (split readily). The radio calls it ("split" / "rejoin").
/// </summary>
internal static class Wingmen
{
    private const float Interval = 3f;
    private const float MaxRange = 20000f;     // m from the wingman to a split target
    private const float LeashRange = 30000f;   // m: a split target this far off is given up
    private const float MaxSplitSeconds = 75f;
    private const float RethinkAfter = 12f;    // s after a rejoin before the same wingman splits again

    private sealed class Split
    {
        public Aircraft Target;
        public float Since;
        public string Why;
    }

    private static readonly Dictionary<Aircraft, Split> Splits = new();
    private static readonly Dictionary<Aircraft, float> RejoinedAt = new();
    private static readonly Dictionary<ActiveEncounter, float> NextLook = new();

    internal static void Reset()
    {
        Splits.Clear();
        RejoinedAt.Clear();
        NextLook.Clear();
    }

    /// <summary>The wingman's own target while it is split off.</summary>
    internal static bool TryGetSplit(Aircraft a, out Aircraft target)
    {
        target = null;
        if (a == null || !Splits.TryGetValue(a, out var s)) return false;
        if (s.Target == null || s.Target.disabled) return false;
        target = s.Target;
        return true;
    }

    internal static bool IsSplit(Aircraft a) => a != null && Splits.ContainsKey(a);

    /// <summary>Each live hunting flight, every few seconds.</summary>
    internal static void Tick()
    {
        float now = Time.time;
        foreach (var enc in Encounters.Live.ToList())
        {
            if (NextLook.TryGetValue(enc, out float at) && now < at) continue;
            NextLook[enc] = now + Interval;
            try { Look(enc, now); }
            catch (System.Exception ex) { Plugin.Log.LogWarning("Wingman split check failed: " + ex.Message); }
        }
    }

    private static float Eagerness(ActiveEncounter enc)
    {
        string mode = enc.Def?.Wingmen?.Trim().ToLowerInvariant();
        if (mode == "pack") return 0f;
        if (mode == "free") return 1f;
        return enc.Tier switch { <= 1 => 0.35f, 2 => 0.6f, _ => 0.85f };
    }

    private static void Look(ActiveEncounter enc, float now)
    {
        if (Coordination.Uses(enc)) return; // their targets are dealt out for the whole flight
        var alive = enc.Members.Where(m => m.Alive && m.Aircraft != null && !m.Aircraft.disabled && !Encounters.IsEgressing(m.Aircraft)).ToList();
        var mainTarget = Encounters.TargetAircraft(enc);
        var lead = alive.FirstOrDefault(m => m.Lead) ?? alive.FirstOrDefault();

        // Come back: target gone or far, too long away, or the lead needs help.
        bool leadInTrouble = lead?.Aircraft != null && LeadInTrouble(lead.Aircraft, alive);
        foreach (var m in alive)
        {
            if (!Splits.TryGetValue(m.Aircraft, out var s)) continue;
            string back = s.Target == null || s.Target.disabled ? "target down"
                : (s.Target.transform.position - m.Aircraft.transform.position).magnitude > LeashRange ? "target too far"
                : now - s.Since > MaxSplitSeconds ? "been away long enough"
                : leadInTrouble && m != lead ? "lead needs help"
                : null;
            if (back != null) Rejoin(enc, m, back, now);
        }

        // Only a fighting flight hunting a pilot (ground packages have their own escorts), after the break.
        float eager = Eagerness(enc);
        if (enc.FormationHeld || enc.Mission != AceMission.Hunt || mainTarget == null || eager <= 0f || leadInTrouble) return;
        var wingmen = alive.Where(m => m != lead && m.Role is AceRole.Fighter or AceRole.Escort).ToList();
        int allowed = (alive.Count - 1) / 2;
        int split = wingmen.Count(m => Splits.ContainsKey(m.Aircraft));
        if (split >= allowed) return;

        var aces = alive.Select(m => m.Aircraft).ToList();
        var taken = new HashSet<Aircraft>(Splits.Values.Select(s => s.Target));
        var candidates = Hostiles(enc).Where(h => h != mainTarget && !taken.Contains(h)).ToList();
        if (candidates.Count == 0) return;

        foreach (var m in wingmen.OrderBy(m => (m.Aircraft.transform.position - mainTarget.transform.position).sqrMagnitude).Reverse())
        {
            if (split >= allowed) break;
            if (Splits.ContainsKey(m.Aircraft)) continue;
            if (RejoinedAt.TryGetValue(m.Aircraft, out float back) && now - back < RethinkAfter) continue;
            Aircraft best = null;
            float bestScore = 0f;
            string bestWhy = null;
            foreach (var h in candidates)
            {
                float d = (h.transform.position - m.Aircraft.transform.position).magnitude;
                if (d > MaxRange) continue;
                var (score, why) = Score(h, mainTarget, aces);
                score *= Mathf.Lerp(1f, 0.5f, d / MaxRange); // nearer is better
                if (score > bestScore) { bestScore = score; best = h; bestWhy = why; }
            }
            // Eager pilots take smaller openings; a threat on an ace's tail is worth it to anyone.
            if (best == null || bestScore < Mathf.Lerp(1.4f, 0.45f, eager)) continue;
            if (bestWhy != "threat" && Random.value > eager) continue;
            Splits[m.Aircraft] = new Split { Target = best, Since = now, Why = bestWhy };
            candidates.Remove(best);
            split++;
            Plugin.Log.LogInfo($"{m.Callsign} of {enc.SquadronName} splits off after {best.unitName} ({bestWhy}, score {bestScore:0.00}); " +
                               $"{split}/{allowed} wingmen split.");
            Chatter.Say(enc, bestWhy == "threat" ? "splitThreat" : "split", m, 0.3f);
        }
    }

    /// <summary>How much a hostile aircraft is worth peeling off for, and why.</summary>
    private static (float score, string why) Score(Aircraft h, Aircraft mainTarget, List<Aircraft> aces)
    {
        // Pointing at an ace from close behind it.
        foreach (var ace in aces)
        {
            Vector3 toAce = ace.transform.position - h.transform.position;
            float d = toAce.magnitude;
            if (d < 4000f && Vector3.Dot(h.transform.forward, toAce / Mathf.Max(d, 1f)) > 0.85f &&
                Vector3.Dot(ace.transform.forward, toAce / Mathf.Max(d, 1f)) > 0.2f)
                return (2f, "threat");
        }
        float toMain = (h.transform.position - mainTarget.transform.position).magnitude;
        var role = h.definition != null ? h.definition.roleIdentity : default;
        // Support aircraft: radar planes, transports, helicopters; worth more with nobody nearby to guard them.
        if (role.antiAir < 0.2f) return (toMain > 8000f ? 1.1f : 0.8f, "support");
        // The target's wingman.
        if (toMain < 6000f) return (1f, "wingman");
        return (0.4f, "other");
    }

    /// <summary>The lead has a missile coming or someone close behind, and no wingman is with it.</summary>
    private static bool LeadInTrouble(Aircraft lead, List<AceMember> alive)
    {
        var mw = lead.GetMissileWarningSystem();
        bool missile = mw != null && mw.IsWarning();
        bool alone = !alive.Any(m => m.Aircraft != lead && !Splits.ContainsKey(m.Aircraft) &&
                                     (m.Aircraft.transform.position - lead.transform.position).sqrMagnitude < 5000f * 5000f);
        return missile && alone;
    }

    private static void Rejoin(ActiveEncounter enc, AceMember m, string why, float now)
    {
        Splits.Remove(m.Aircraft);
        RejoinedAt[m.Aircraft] = now;
        Plugin.Log.LogInfo($"{m.Callsign} of {enc.SquadronName} rejoins ({why}).");
        if (why != "target down") Chatter.Say(enc, "rejoin", m, 0.3f); // a kill already got its own call
    }

    /// <summary>Flying aircraft of the hunted side.</summary>
    private static IEnumerable<Aircraft> Hostiles(ActiveEncounter enc)
    {
        if (enc.TargetHQ == null) yield break;
        foreach (var u in UnitRegistry.allUnits)
            if (u is Aircraft a && !a.disabled && a.NetworkHQ == enc.TargetHQ && !Encounters.IsAce(a) && a.radarAlt > 30f)
                yield return a;
    }
}
