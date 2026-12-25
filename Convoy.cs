using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>Where a member of a convoy flies around its vital aircraft.</summary>
internal enum ConvoyPost
{
    None,
    Close,  // on its wings
    Ahead,  // a screen in front of it
    Behind, // back and above, jamming
}

/// <summary>
/// Squadrons built around one aircraft ("vital": true on a member): the others are there to get it to its objective.
///
/// - Lose it and the squadron is beaten, whoever else is still flying; once it has done its job everyone goes home.
/// - It cruises high and straight to the target area (its laser reaches further in thin air), and only leaves that
///   height to bomb.
/// - The others keep a post around it. Each engages only aircraft that come close to it, and goes back to its post
///   when they leave: nobody is drawn off by a chase.
/// </summary>
internal static class Convoy
{
    private const float LeashSlack = 1.25f;    // a threat being engaged is dropped this much further out than it was taken on
    private const float MinClearance = 2500f;  // m above the ground on the way
    private const float NothingLeftSeconds = 60f;

    private sealed class State
    {
        public float Cruise = -1f;      // m above sea level
        public float NoTargetSince = -1f;
        public bool Arrived;
        public float NextLaser, NextBrief;
        public Turret[] Lasers;
        public readonly Dictionary<Aircraft, int> Slots = new(); // place in line of those sharing a post
    }

    private static readonly Dictionary<ActiveEncounter, State> States = new();
    private static readonly Dictionary<Aircraft, (float at, Aircraft threat)> Threats = new();

    internal static void Reset()
    {
        States.Clear();
        Threats.Clear();
        Carrier.Reset();
        Airlift.Reset();
    }

    private static State StateOf(ActiveEncounter enc) => States.TryGetValue(enc, out var s) ? s : States[enc] = new State();

    internal static AceMember VitalOf(ActiveEncounter enc)
    {
        if (enc == null) return null;
        foreach (var m in enc.Members) if (m.Vital) return m;
        return null;
    }

    /// <summary>The flight's vital aircraft while it is flying, else null.</summary>
    internal static Aircraft VitalAircraft(ActiveEncounter enc) =>
        VitalOf(enc) is { Alive: true } v && v.Aircraft != null && !v.Aircraft.disabled ? v.Aircraft : null;

    /// <summary>One of a convoy still under way: the vital aircraft or an escort, not a drone it has sent off.</summary>
    internal static bool Escorts(ActiveEncounter enc, Aircraft a)
    {
        if (VitalAircraft(enc) == null) return false;
        foreach (var m in enc.Members) if (m.Launched && m.Aircraft == a) return false;
        return true;
    }

    internal static bool IsVital(Aircraft a) => a != null && VitalAircraft(Encounters.EncounterOf(a)) == a;

    /// <summary>
    /// A convoy in progress is not turned by a radar lock alone (the game's evasion would have the whole flight wander off
    /// for the deck as soon as a ship's radar touches it). A missile in the air is another matter.
    /// </summary>
    internal static bool KeepsCourse(Aircraft a) => a != null && Encounters.EncounterOf(a) is { Ended: false } enc && Escorts(enc, a);

    private static readonly System.Reflection.MethodInfo TurretSearch =
        typeof(Turret).GetMethod("DatalinkTargetSearch", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// <summary>
    /// The vital aircraft's laser looks for work five times a second while it has none (or is only warming an aircraft with a
    /// missile on the way in): left to itself a turret chooses every 4 s, and a salvo is through by then.
    /// </summary>
    internal static void Serve(ActiveEncounter enc)
    {
        var a = VitalAircraft(enc);
        if (a == null || TurretSearch == null || enc.FormationHeld) return;
        var s = StateOf(enc);
        if (Time.time < s.NextLaser) return;
        s.NextLaser = Time.time + 0.2f;
        if (Time.time >= s.NextBrief)
        {
            s.NextBrief = Time.time + 10f;
            GroundWar.BriefTargets(enc);
        }
        Carrier.Tick(enc, a);
        Airlift.Tick(enc, a);
        s.Lasers ??= a.GetComponentsInChildren<Turret>(true).Where(t => t.GetComponentInChildren<Laser>(true) != null).ToArray();
        bool inbound = a.GetMissileWarningSystem()?.IsWarning() == true;
        foreach (var t in s.Lasers)
        {
            if (t == null) continue;
            var on = t.GetTarget();
            if (on != null && !on.disabled && (on is Missile || !inbound)) continue;
            try { TurretSearch.Invoke(t, null); } catch { /* its own search still runs */ }
        }
    }

    /// <summary>
    /// What a weapon is worth against a kind of target, for the vital aircraft. The game multiplies that by the
    /// aircraft's own role, and a transport's is nothing against anything: its AI would never pick a target for its
    /// bombs, and its laser turret never a missile. Here the weapon alone counts.
    /// </summary>
    internal static void OpportunityPostfix(WeaponStation __instance, UnitDefinition definition, Unit attachedUnit, ref OpportunityThreat __result)
    {
        if (attachedUnit is not Aircraft a || definition == null || __result.opportunity > 0f || !Encounters.IsAce(a) || !IsVital(a)) return;
        float worth = definition.GetOpportunity(__instance.WeaponInfo.effectiveness);
        if (worth > 0f) __result = new OpportunityThreat(worth, __result.threat);
    }

    /// <summary>Whether the encounter is decided by its vital aircraft: shot down (beaten), or on its way home (done).</summary>
    internal static bool Over(ActiveEncounter enc, out bool beaten)
    {
        beaten = false;
        var vital = VitalOf(enc);
        if (vital == null) return false;
        if (Carrier.Escaped(enc)) return Carrier.DronesDone(enc);
        if (VitalAircraft(enc) == null) { beaten = true; return true; }
        return Encounters.IsEgressing(vital.Aircraft);
    }

    /// <summary>
    /// Over its target area with nothing left there to bomb for a minute: the job is done, bombs left or not.
    /// </summary>
    internal static bool NothingLeft(ActiveEncounter enc)
    {
        var a = VitalAircraft(enc);
        if (a == null || enc.FormationHeld) return false;
        if (Carrier.Is(a)) return false; // goes home by itself once empty
        if (Airlift.Is(a)) return Airlift.Done(enc);
        var s = StateOf(enc);
        Vector3 to = enc.MissionPoint - a.GlobalPosition();
        to.y = 0f;
        if (!s.Arrived)
        {
            if (to.magnitude > 15000f) return false;
            s.Arrived = true;
            Chatter.Say(enc, "vitalArrived", VitalOf(enc), 0.3f);
        }
        if (GroundWar.HasTarget(a)) { s.NoTargetSince = -1f; return false; }
        if (s.NoTargetSince < 0f) s.NoTargetSince = Time.time;
        return Time.time - s.NoTargetSince > NothingLeftSeconds;
    }

    /// <summary>The vital aircraft's course: level, high, straight at its target or the target area. Bombing runs are the game's own.</summary>
    internal static bool TryGetVitalCourse(Aircraft a, Unit target, string mode, out GlobalPosition destination, out float throttle)
    {
        destination = default;
        throttle = 1f;
        var enc = Encounters.EncounterOf(a);
        if (enc == null || enc.Ended || !IsVital(a) || mode is "Bombing" or "GlideBombing") return false;
        Vector3 ahead = a.transform.forward;
        ahead.y = 0f;
        // Just dropped: straight on, away from the blast, until the game's break-off timer brings it round again.
        Vector3 to = mode == "BreakOffAttack" ? ahead
            : (target != null && !target.disabled && target is not (Aircraft or Missile) ? target.GlobalPosition() : enc.MissionPoint) - a.GlobalPosition();
        to.y = 0f;
        bool leaving = Carrier.TryGetExit(enc, out var exit);
        if (leaving) to = exit;
        if (Airlift.TryGetCourse(enc, a, out var way, out bool home)) { to = way; leaving = home; }
        if (to.magnitude < 500f && mode != "BreakOffAttack") to = ahead;
        if (to.sqrMagnitude < 0.0001f) to = Vector3.forward;
        destination = new Vector3(a.transform.position.x, CruiseY(enc, a), a.transform.position.z).ToGlobalPosition() + to.normalized * 8000f;
        if (Airlift.GoingHome(a)) destination = Airlift.Home(enc, a, CruiseY(enc, a));
        throttle = leaving ? 1f : a.GetAircraftParameters()?.cruiseThrottle ?? 0.9f;
        return true;
    }

    /// <summary>The height it holds (local y): the one it came in at, never close to the ground.</summary>
    internal static float CruiseY(ActiveEncounter enc, Aircraft a)
    {
        var s = StateOf(enc);
        if (s.Cruise < 0f) s.Cruise = Mathf.Clamp(a.GlobalPosition().y, 4000f, 8000f);
        float ground = TerrainTactics.GroundY(a.transform.position);
        if (float.IsNaN(ground)) ground = Datum.LocalSeaY;
        return Mathf.Max(Datum.LocalSeaY + s.Cruise, ground + MinClearance);
    }

    private static float Leash(ConvoyPost post) => post switch
    {
        ConvoyPost.Ahead => 25000f,
        ConvoyPost.Behind => 8000f,
        _ => 14000f,
    };

    /// <summary>
    /// The hostile aircraft this escort should take on: one its side tracks, inside its post's reach of the vital
    /// aircraft, nearest that aircraft first, no more than two escorts to each while others are free. Null: none.
    /// </summary>
    internal static Aircraft ThreatFor(ActiveEncounter enc, Aircraft escort)
    {
        var vital = VitalAircraft(enc);
        if (vital == null || escort == null || enc.TargetHQ == null) return null;
        Threats.TryGetValue(escort, out var had);
        if (had.threat != null && had.threat.disabled) had.threat = null;
        if (Time.time - had.at < 0.5f) return had.threat;
        float leash = Leash(PostOf(enc, escort));
        Aircraft best = null;
        float bestScore = float.MaxValue;
        foreach (var h in Encounters.SideAircraft(enc.TargetHQ))
        {
            if (h == null || h.disabled || h.radarAlt < 5f) continue;
            float d = (h.GlobalPosition() - vital.GlobalPosition()).magnitude;
            if (d > leash * (h == had.threat ? LeashSlack : 1f)) continue;
            if (enc.EnemyHQ != null && !enc.EnemyHQ.IsTargetPositionAccurate(h, 1000f)) continue;
            int others = enc.Members.Count(m => m.Alive && m.Aircraft != null && m.Aircraft != escort && Threats.TryGetValue(m.Aircraft, out var t) && t.threat == h);
            float score = d + (others >= 2 ? 50000f : 0f) - (h == had.threat ? 3000f : 0f);
            if (score < bestScore) { bestScore = score; best = h; }
        }
        Threats[escort] = (Time.time, best);
        return best;
    }

    private static ConvoyPost PostOf(ActiveEncounter enc, Aircraft a)
    {
        var m = enc.Members.FirstOrDefault(x => x.Aircraft == a);
        if (m == null) return ConvoyPost.Close;
        return m.Post != ConvoyPost.None ? m.Post : m.Role == AceRole.Sead ? ConvoyPost.Behind : ConvoyPost.Close;
    }

    /// <summary>The vital aircraft is slow or on the ground: its escort goes round over it, spread out, each at its own height.</summary>
    private static bool Circle(ActiveEncounter enc, Aircraft a, Aircraft vital, out GlobalPosition destination, out float throttle)
    {
        const float Radius = 5000f;
        int nth = Mathf.Max(0, enc.Members.FindIndex(m => m.Aircraft == a));
        Vector3 out_ = a.GlobalPosition() - vital.GlobalPosition();
        out_.y = 0f;
        out_ = out_.sqrMagnitude > 1f ? out_.normalized : Vector3.forward;
        Vector3 at = Quaternion.Euler(0f, 35f, 0f) * out_ * Radius;
        GlobalPosition p = vital.GlobalPosition() + at;
        float ground = Strips.Ground(p), under = Strips.Ground(a.GlobalPosition());
        float floor = Mathf.Max(float.IsNaN(ground) ? 0f : ground, float.IsNaN(under) ? 0f : under);
        destination = new GlobalPosition(p.x, Mathf.Max(floor + 1000f, vital.GlobalPosition().y + 1500f) + nth * 180f, p.z);
        throttle = Mathf.Clamp(0.6f + (190f - a.speed) * 0.02f, 0.35f, 1f);
        return true;
    }

    /// <summary>Where an escort with nothing to engage flies: its post, alternating sides with others of the same post.</summary>
    internal static bool TryGetPost(Aircraft a, out GlobalPosition destination, out float throttle)
    {
        destination = default;
        throttle = 1f;
        var enc = Encounters.EncounterOf(a);
        if (enc == null || enc.Ended) return false;
        var vital = VitalAircraft(enc);
        if (vital == null || vital == a) return false;
        if (Airlift.Slow(vital)) return Circle(enc, a, vital, out destination, out throttle);
        var post = PostOf(enc, a);
        Vector3 fwd = vital.rb != null && vital.rb.velocity.sqrMagnitude > 100f ? vital.rb.velocity : vital.transform.forward;
        fwd.y = 0f;
        fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        var slots = StateOf(enc).Slots;
        if (!slots.TryGetValue(a, out int nth))
        {
            // Given out once, left to right as they fly now, so that nobody has to cross anybody to reach a post.
            var group = enc.Members.Where(m => m.Alive && m.Aircraft != null && !m.Vital && PostOf(enc, m.Aircraft) == post)
                .OrderBy(m => Vector3.Dot(m.Aircraft.transform.position - vital.transform.position, right)).ToList();
            var order = Enumerable.Range(0, group.Count).OrderBy(n => (n % 2 == 0 ? 1f : -1f) * (1f + n / 2)).ToList();
            for (int i = 0; i < group.Count; i++) slots[group[i].Aircraft] = order[i];
            slots.TryGetValue(a, out nth);
        }
        float side = nth % 2 == 0 ? 1f : -1f, rank = 1f + nth / 2;
        // x right, y up, z ahead of the vital aircraft
        Vector3 slot = post switch
        {
            ConvoyPost.Ahead => new Vector3(3000f * side * rank, 500f, 9000f),
            ConvoyPost.Behind => new Vector3(1200f * side * rank, 700f, -4000f),
            _ => new Vector3(1000f * side * rank, 250f, -400f),
        };
        slot.y += side * 60f; // nobody at exactly the same height
        GlobalPosition at = vital.GlobalPosition() + right * slot.x + Vector3.up * slot.y + fwd * slot.z;
        Vector3 off = at - a.GlobalPosition();
        float along = Vector3.Dot(off, fwd);
        // Far past the slot: turn back for it. Otherwise fly along with the convoy, easing across to the slot, and let the
        // speed do the rest (a jet that is a little too far ahead slows down; it does not turn round into the others).
        destination = along < -8000f ? at : at + fwd * (Mathf.Max(3000f, along + 3000f) - along);
        // Never into a hill on the way: the slot's height is the vital aircraft's, but the ground under this jet may be higher.
        float ground = TerrainTactics.GroundY(a.transform.position);
        if (!float.IsNaN(ground))
        {
            float floor = new Vector3(0f, ground + 800f, 0f).ToGlobalPosition().y;
            if (destination.y < floor) destination = new GlobalPosition(destination.x, floor, destination.z);
        }
        float closing = a.speed - vital.speed; // m/s
        throttle = Mathf.Clamp(0.7f + (along - closing * 12f) / 2500f, 0.25f, 1f);
        return true;
    }
}
