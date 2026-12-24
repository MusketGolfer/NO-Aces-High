using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Scripted entrances: intros in which the aces fly a move for the camera instead of just holding formation.
/// - BombBurst: the formation comes at the camera, then every jet fans out at once (the lead up, the wingmen out to
///   alternate sides, each pair wider than the last).
/// - PeelOff: one jet after another (the lead first, 0.7 s apart) rolls away and down out of the formation.
/// - Vertical: the flight pulls up into a near-vertical climb together, then bursts apart at the top.
/// Each move is flown from the intro's own clock (IntroDirector) through the formation steering law; when it is over
/// the wingmen rejoin their slots the usual way. Never for helicopters. With less than
/// LowRoom between the flight and the ground ahead the moves only ever go up (BombBurst and PeelOff climb out instead of
/// spreading level or diving), and the mirror, which sinks, is not flown at all; a jet the ground is rushing up at drops
/// its part and pulls up.
/// </summary>
internal static class Entrances
{
    internal static bool IsEntrance(IntroShots s) => s is IntroShots.BombBurst or IntroShots.PeelOff or IntroShots.Vertical or IntroShots.Mirror;

    /// <summary>When the move starts and ends, in intro seconds (matches the shot timing in IntroPlan).</summary>
    internal static (float start, float end) Window(IntroShots s) => s switch
    {
        IntroShots.BombBurst => (3.4f, 6.6f),
        IntroShots.PeelOff => (2.6f, 6.8f),
        IntroShots.Vertical => (2.6f, 6.8f),
        IntroShots.Mirror => (0.4f, MirrorEnd),
        _ => (0f, 0f),
    };

    private static ActiveEncounter _for;
    private static float _forStart;
    private static bool _low;                          // the flight has the ground close under it: upward moves only
    internal const float LowRoom = 1200f;              // m to the ground ahead below which the low versions are flown
    private static Vector3 _fwd;                       // the flight's heading when the move began
    private static readonly Dictionary<Aircraft, int> Slot = new();

    internal static void Reset()
    {
        _for = null;
        Slot.Clear();
    }

    /// <summary>Flies the jet through its part of the move; false when it has none right now.</summary>
    internal static bool Fly(Aircraft a)
    {
        if (a?.rb == null || !IntroDirector.Playing) return false;
        var plan = IntroDirector.Plan;
        var enc = IntroDirector.Encounter;
        if (plan == null || enc == null || !IsEntrance(plan.Shots) || Encounters.EncounterOf(a) != enc) return false;
        var (start, end) = Window(plan.Shots);
        float t = IntroDirector.Clock;
        if (t < start || t > end) return false;
        // Survival before show: too near the ground, or heading for it, and the jet leaves the move.
        if (a.radarAlt < 70f || AceFlight.GroundRush(a, out _)) return false;
        if (plan.Shots == IntroShots.Mirror && a.radarAlt < 800f) return false;

        if (_for != enc || _forStart != start)
        {
            // The move begins: note the heading and each jet's place in the flight.
            _for = enc;
            _forStart = start;
            var lead = enc.LeadMember?.Aircraft ?? a;
            _fwd = Formations.FlatForward(lead, lead.transform.forward);
            // Every jet's room counts: one of them may have the hill in front of it.
            _low = enc.Members.Any(m => m.Alive && m.Aircraft != null && EntryHeights.Room(m.Aircraft) < LowRoom);
            Slot.Clear();
            int i = 0;
            foreach (var m in enc.Members.Where(m => m.Alive && m.Aircraft != null).OrderByDescending(m => m.Lead))
                Slot[m.Aircraft] = i++;
            Plugin.Log.LogInfo($"Entrance: {plan.Shots} for {enc.SquadronName} ({Slot.Count} jets, {Slot.Keys.Max(k => k.maxRadius):0.0} m radius){(_low ? $", low version ({a.radarAlt:0} m up)" : "")}.");
        }
        if (!Slot.TryGetValue(a, out int slot)) return false;
        int n = Mathf.Max(1, Slot.Count);
        float k = t - start;
        Vector3 right = Vector3.Cross(Vector3.up, _fwd).normalized;
        float speed = Mathf.Max(a.speed, 180f);
        Vector3 dir;

        switch (plan.Shots)
        {
            case IntroShots.BombBurst:
            {
                if (slot == 0) dir = Tilt(_fwd, right, 0f, 55f);
                else
                {
                    int ring = (slot + 1) / 2;
                    float side = slot % 2 == 1 ? 1f : -1f;
                    dir = _low ? Tilt(_fwd, right, side * Mathf.Min(24f + 14f * (ring - 1), 80f), Mathf.Max(38f - 7f * (ring - 1), 16f))
                               : Tilt(_fwd, right, side * (30f + 22f * (ring - 1)), 22f - 14f * (ring - 1));
                }
                FormationFlying.SteerTo(a, dir * speed, 1f, _low ? 60f : 85f);
                return true;
            }
            case IntroShots.PeelOff:
            {
                float at = slot * 0.7f;
                if (k < at) return false; // still in formation: the usual slot keeping flies it
                dir = _low ? Tilt(_fwd, right, -65f, 24f) : Tilt(_fwd, right, -75f, -14f);
                FormationFlying.SteerTo(a, dir * speed, 1f, _low ? 60f : 80f);
                return true;
            }
            case IntroShots.Mirror:
                return FlyMirror(a, slot, t, speed, right);
            case IntroShots.Vertical:
            {
                if (k < 2.2f) dir = Tilt(_fwd, right, 0f, 72f);
                else
                {
                    // Over the top: each jet its own way round the compass, the lead carrying on.
                    float yaw = slot == 0 ? 0f : 360f * slot / n;
                    dir = Tilt(_fwd, right, yaw, 10f);
                }
                FormationFlying.SteerTo(a, dir * speed, 1f, 90f);
                return true;
            }
        }
        return false;
    }

    // ---- the mirror ----------------------------------------------------------------------------------

    // After the Mimic Squadron entrance (Ace Combat 7), in intro seconds:
    internal const float MirrorFlipAt = 4.8f;    // the pair has converged on one centre line, head-on to the camera
    internal const float MirrorScrewAt = 6.0f;   // the wingman is over the top, inverted, canopy to canopy
    internal const float MirrorAwayAt = 12.2f;   // about when the slow corkscrew is done (a light 1.7 g): they run for the fight
    internal const float MirrorEnd = 14.4f;
    // Kept for the camera plan (seven o'clock dolly from the flip to the end of the corkscrew).
    internal const float MirrorRollAt = MirrorFlipAt;

    private const float MirrorWide = 40f;        // m between the pair at the start (10 and 2 o'clock to the camera)
    private const float MirrorAbreast = 0f;      // m apart sideways when the convergence ends: the wingman finishes straight above
    // The wingman flies the ingress MirrorGap higher than the lead: the convergence is purely sideways, always with
    // that much height between them, so even an overshoot passes over the lead.
    private const float MirrorAbove = 25f;       // m the wingman flies above the lead until the corkscrew (height in hand)
    private const float MirrorHigh = 30f;        // m above the lead on the way in and through the convergence (height in hand)
    internal static readonly Vector3 MirrorIngressSlot = new(MirrorWide, MirrorHigh, 0f);
    private static float _nextTrace;
    private static ActiveEncounter _lineFor;
    private static GlobalPosition _lineOrigin;
    private static ActiveEncounter _abortedFor;
    private static float _abortT;
    private const float MirrorOrbitAt = MirrorFlipAt - 0.8f; // the wingman's corkscrew begins, still up to its right
    private const float MirrorLost = 70f;        // m apart at which the corkscrew is given up (a Revoker can swing out past 45 and come back)
    private const float MirrorOrbitR = 22f;      // m canopy to canopy as the wingman goes round the lead
    private const float MirrorOrbitRate = 0.82f; // rad/s round the lead: a 7.7 s turn, even all the way, about 2 g
    private const float MirrorCrossSpeed = 16f;  // m/s sideways as the wingman comes over the lead (about that rate x the gap)

    /// <summary>The wingman's place to the right of the lead during the convergence: from MirrorWide, closing, and still
    /// moving left at an even rate (MirrorOrbitRate) as it comes over the lead (a cubic, no kinks), on past it at that speed.</summary>
    private static float MirrorSpacing(float t)
    {
        const float t0 = 0.4f;
        float span = MirrorFlipAt - t0;
        if (t <= t0) return MirrorWide;
        if (t >= MirrorFlipAt) return -MirrorCrossSpeed * (t - MirrorFlipAt);
        float x = (t - t0) / span, m1 = -MirrorCrossSpeed * span / MirrorWide;
        return MirrorWide * ((2f * x - 3f) * x * x + 1f + m1 * (x * x * x - x * x));
    }

    /// <summary>
    /// The mirror, for a two-ship:
    /// - converge: from wide apart the pair close onto one line, head-on to the camera, the wingman high;
    /// - corkscrew: the wingman's sideways speed carries it over the lead, rolling inverted as it goes, and on round
    ///   one full turn counterclockwise (seen from behind), canopy to canopy, held on the circle by a light pull;
    /// - away: back on top, the pair run for the fight at full power.
    /// </summary>
    private static bool FlyMirror(Aircraft a, int slot, float t, float speed, Vector3 right)
    {
        var lead = Slot.FirstOrDefault(s => s.Value == 0).Key;
        var wing = Slot.FirstOrDefault(s => s.Value == 1).Key;
        if (lead == null || lead.disabled || lead.rb == null || slot > 1) return false;
        if (wing == null || wing.disabled || wing.rb == null) return false;
        // Safety first. The closest the two will come on their present paths within the next 0.7 s; under 10 m and the
        // mirror is abandoned: the wingman climbs away, the lead turns down and away, then the ordinary AI.
        // A botched move ends as a plain intro, never a collision.
        Vector3 apart = wing.transform.position - lead.transform.position;
        Vector3 relV = wing.rb.velocity - lead.rb.velocity;
        float tClose = relV.sqrMagnitude > 1e-3f ? Mathf.Clamp(-Vector3.Dot(apart, relV) / relV.sqrMagnitude, 0f, 0.7f) : 0f;
        float closest = (apart + relV * tClose).magnitude;
        bool lost = t >= MirrorFlipAt && apart.magnitude > MirrorLost;
        if (_abortedFor != IntroDirector.Encounter && (closest < 10f || lost))
        {
            _abortedFor = IntroDirector.Encounter;
            _abortT = t;
            Plugin.Log.LogInfo(lost ? $"Mirror: abandoned, the wingman lost its place (over {MirrorLost:0} m off)."
                                    : $"Mirror: abandoned, the pair would pass {closest:0} m apart ({apart.magnitude:0} m now).");
        }
        if (_abortedFor == IntroDirector.Encounter)
        {
            // Abandoned: the lead flies straight on, the wingman climbs away from it, then the ordinary AI.
            if (t > MirrorEnd) return false;
            Vector3 awayDir = Vector3.ProjectOnPlane(apart, _fwd).normalized;
            if (t < _abortT + 1.5f)
            {
                // First a gentle separation with no roll at all: each eases off along its own lift line away from the
                // other (about 1.5 g), wherever it is banked. Rolling back level from mid-corkscrew at 900 km/h and
                // pulling is what snapped an Ifrit's wing.
                var trS = (a.CockpitRB() ?? a.rb).transform;
                Vector3 myAway = slot == 0 ? -awayDir : awayDir;
                float qS = Mathf.Clamp(Vector3.Dot(myAway, trS.up), -1f, 1f) * 0.06f;
                // Whatever roll and yaw it had die away over the 1.5 s rather than being stopped dead (a full-stick
                // stop at knife edge tore an Alkyon's flap off).
                Vector3 spin = Vector3.ProjectOnPlane((a.CockpitRB() ?? a.rb).angularVelocity, trS.right) * Mathf.Clamp01(1f - (t - _abortT) / 1.5f);
                Rates(a, spin + trS.right * -qS, 0.9f);
                return true;
            }
            // Then both break away: the wingman up and away from the lead, the lead down and away from the wingman.
            if (slot == 0) FormationFlying.SteerTo(a, _fwd * Mathf.Max(lead.rb.velocity.magnitude, 150f) + (-awayDir - Vector3.up * 0.6f).normalized * 30f, 0.8f, 75f, 1.6f, 1.2f);
            else FormationFlying.SteerTo(a, lead.rb.velocity + (awayDir + Vector3.up * 0.8f).normalized * 35f, 1f, 75f, 1.6f, 1.2f);
            return true;
        }
        if (t < (slot == 1 ? MirrorOrbitAt : MirrorFlipAt))
        {
            // The convergence, both jets at once: from opposite sides onto a shared centre line, closing the
            // gap between them (the lead ends on the line, the wingman its gap to the right). The line is fixed sideways and in
            // height where the pair began; along it, it rides with the pair.
            if (_lineFor != IntroDirector.Encounter)
            {
                _lineFor = IntroDirector.Encounter;
                // A point on the line, kept in global coordinates: the floating origin shifts while the camera roams.
                _lineOrigin = (lead.transform.position + right * (MirrorWide - MirrorAbreast) * 0.3f).ToGlobalPosition();
            }
            Vector3 mid = (lead.transform.position + wing.transform.position) * 0.5f;
            Vector3 origin = _lineOrigin.ToLocalPosition();
            Vector3 onLine = mid + right * Vector3.Dot(origin - mid, right) + Vector3.up * (origin.y - mid.y);
            Vector3 midVel = (lead.rb.velocity + wing.rb.velocity) * 0.5f;
            midVel = _fwd * Vector3.Dot(midVel, _fwd);
            // Aim at the schedule a second ahead: banking into a correction lags about that much.
            const float lag = 0.3f;
            float half = (MirrorSpacing(t + lag) - MirrorAbreast) * 0.5f;
            float halfRate = ((MirrorSpacing(t + lag + 0.1f) - MirrorAbreast) * 0.5f - half) / 0.1f;
            // Uneven: the lead closes 30% of the way, the wingman the rest (both seen to move, closing speed kept in hand).
            float share = slot == 0 ? 0.6f : 1.4f; // x half of the remaining gap
            float side = slot == 0 ? -half * share : MirrorAbreast + half * share;
            float sideRate = slot == 0 ? -halfRate * share : halfRate * share;
            // Never too close side by side: within 16 m, at about the same height (wing to wing), and still closing,
            // both steer apart. (Above or below the lead is the plan, not a risk.)
            Vector3 between = wing.transform.position - lead.transform.position;
            float apartRate = Vector3.Dot(wing.rb.velocity - lead.rb.velocity, between.normalized);
            if (between.magnitude < 16f && Mathf.Abs(between.y) < 8f && apartRate < 0f) { side += slot == 0 ? -10f : 10f; sideRate = slot == 0 ? -15f : 15f; }
            // (Height on the schedule as it stands, not ahead of it: climbing is quick, and aiming ahead overshot.)
            // The wingman crosses high (MirrorHigh) and only eases down to MirrorAbove once it is nearly over the lead.
            float Down(float x) { float d = Mathf.Clamp01(Mathf.InverseLerp(1.8f, MirrorFlipAt - 1.2f, x)); return Mathf.Lerp(MirrorHigh, MirrorAbove, d * d * (3f - 2f * d)); }
            float up = slot == 1 ? Down(t) : 0f;
            float upRate = slot == 1 ? (Down(t + 0.1f) - Down(t)) / 0.1f : 0f;
            if (slot == 0)
            {
                // The lead makes its share of the convergence early (a gentle S finished by 3.4 s), then flies straight.
                float sL = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.4f, 3.4f, t + 0.5f));
                float sideL = -(MirrorWide - MirrorAbreast) * 0.3f * (1f - sL);
                float sideLRate = (MirrorWide - MirrorAbreast) * 0.3f * (Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.4f, 3.4f, t + 0.6f)) - sL) / 0.1f;
                Orbit(a, onLine, midVel + right * sideLRate, right * sideL, Vector3.zero, 0f, 0f, 0.8f);
            }
            else
            {
                // The wingman's mark is measured from where the lead actually is (the lead may run late on its own path):
                // the gap between them follows the schedule whatever the lead does.
                float rel = MirrorSpacing(t + lag);
                float relRate = (MirrorSpacing(t + lag + 0.1f) - rel) / 0.1f;
                // Over the last 1.2 s before the corkscrew it rolls counterclockwise, smoothly, until its canopy faces the
                // lead: it comes over the top already inverted and can pull round at once.
                Vector3 wantUpW = Vector3.zero;
                float sR = Mathf.InverseLerp(MirrorOrbitAt - 1.2f, MirrorOrbitAt, t);
                if (sR > 0f)
                {
                    Vector3 toLead = -Vector3.ProjectOnPlane(a.transform.position - lead.transform.position, _fwd);
                    float full = Vector3.SignedAngle(Vector3.up, toLead, _fwd);
                    if (full < 0f) full += 360f;                    // counterclockwise only
                    float e = sR * sR * (3f - 2f * sR);
                    // No further than 95 deg before the corkscrew takes over: past knife edge, still out to the lead's
                    // right, the lift points down and the wingman sinks (a quick-rolling Ifrit got there and fell
                    // into the lead's path); the corkscrew rolls it on as it comes over the top.
                    wantUpW = Quaternion.AngleAxis(Mathf.Min(full * e, 95f), _fwd) * Vector3.up;
                }
                Orbit(a, lead.transform.position, lead.rb.velocity + right * relRate + Vector3.up * upRate, right * rel + Vector3.up * up, wantUpW, 0f, 0f, 0.8f);
            }
            if (slot == 1) Trace(a, lead, "converging");
            return true;
        }
        FlyCorkscrew(a, slot, lead, wing, t);
        return true;
    }

    // ---- the corkscrew --------------------------------------------------------------------------------

    private static ActiveEncounter _orbitFor, _leadRollFor;
    private static float _orbitT0, _orbitR0, _orbitEnd, _swept, _prevAng, _wingRoll, _leadRoll, _wingRollRate, _leadRollRate;

    /// <summary>
    /// The corkscrew, flown from where the jets actually are, not from a clock. The wingman goes round the lead
    /// counterclockwise (seen from behind) at an even rate (MirrorOrbitRate), held on the circle by a light pull toward the lead
    /// (lift, banked at most 20 deg off canopy to canopy, and a touch of rudder for the rest); its own sideways speed
    /// from the convergence is what carries it round. Each jet's canopy faces the other where it actually is, so the
    /// two roll as one, and only ever counterclockwise. The lead flies straight with the stick centred in pitch.
    /// Once round, the wingman slows its turn and settles on top; both run at full power.
    /// </summary>
    private static void FlyCorkscrew(Aircraft a, int slot, Aircraft lead, Aircraft wing, float t)
    {
        Vector3 rel = Vector3.ProjectOnPlane(wing.transform.position - lead.transform.position, _fwd);
        Vector3 relVel = Vector3.ProjectOnPlane(wing.rb.velocity - lead.rb.velocity, _fwd);
        float r = Mathf.Max(rel.magnitude, 1f);
        Vector3 outward = rel / r;                                     // lead -> wingman
        Vector3 around = Quaternion.AngleAxis(90f, _fwd) * outward;    // counterclockwise seen from behind
        float ang = Vector3.SignedAngle(Vector3.up, outward, _fwd);    // 0 = on top, + counterclockwise
        if (_orbitFor != IntroDirector.Encounter)
        {
            _orbitFor = IntroDirector.Encounter;
            _orbitT0 = t;
            _orbitR0 = r;
            _swept = 0f;
            _prevAng = ang;
            _orbitEnd = 360f - Mathf.Clamp(ang, -120f, 30f);            // round to the top again
            var trW0 = (wing.CockpitRB() ?? wing.rb).transform;
            _wingRoll = Vector3.SignedAngle(Vector3.up, Vector3.ProjectOnPlane(trW0.up, _fwd), _fwd);
            _wingRollRate = 0f;
        }
        float dt = Mathf.Max(Time.deltaTime, 1e-3f);
        float left = _orbitEnd - _swept;                               // deg still to go round
        bool runOut = left <= 0f || t >= MirrorAwayAt + 1.5f;
        var rb = a.CockpitRB() ?? a.rb;
        Transform tr = rb.transform;
        float speed = Mathf.Max(a.rb.velocity.magnitude, 60f);
        if (slot == 0)
        {
            // The lead: canopy toward the wingman, rolling only counterclockwise; straight path, stick centred in pitch.
            if (_leadRollFor != IntroDirector.Encounter)
            {
                _leadRollFor = IntroDirector.Encounter;
                _leadRoll = Vector3.SignedAngle(Vector3.up, Vector3.ProjectOnPlane(tr.up, _fwd), _fwd);
                _leadRollRate = 0f;
            }
            // Canopy exactly toward the wingman, so the two roll as one. Stick centred in pitch and no rudder: on its side
            // it sinks a little, exactly as the wingman does at the same moment, so the pair only drifts down together.
            float stepL = Mathf.Clamp(Mathf.DeltaAngle(_leadRoll, ang), -5f * dt, 200f * dt);
            _leadRoll += stepL;
            _leadRollRate = Mathf.Lerp(_leadRollRate, stepL / dt, 0.2f);
            Vector3 upL = Quaternion.AngleAxis(_leadRoll, _fwd) * Vector3.up;
            Vector3 onPlaneL = Vector3.ProjectOnPlane(upL, tr.forward);
            float rollL = _leadRollRate * Mathf.Deg2Rad + (onPlaneL.sqrMagnitude > 1e-4f ? Vector3.Dot(PostStall.TurnToward(tr.up, onPlaneL.normalized, 4f, 3f), tr.forward) : 0f);
            Rates(a, tr.forward * rollL, runOut ? 1f : 0.6f);
            return;
        }
        _swept += Mathf.DeltaAngle(_prevAng, ang);
        _prevAng = ang;

        float vT = Vector3.Dot(relVel, around);
        // The circle is the gap they have when it begins (within reason), held: pulling in would spin it up, like a
        // skater, and the circle would go lopsided. Round at an even rate, slowing over the last 60 deg to stop on top.
        float radius = Mathf.Clamp(_orbitR0, 20f, 34f);
        float wantT = MirrorOrbitRate * radius * Mathf.Clamp01(left / 60f);
        float radialSpeed = Vector3.Dot(relVel, outward);
        // (The turn's pull is reckoned on the circle wanted, not the gap as it is: closer in must mean less pull. And
        // only for the speed it actually has round the lead: at the start, still slow round and moving in, pulling for
        // the full turn would drag it in toward the lead.)
        float vRound = Mathf.Clamp(vT, 0f, wantT);
        float pullIn = vRound * vRound / radius + Mathf.Clamp(0.6f * (r - radius) + 2.0f * radialSpeed, -15f, 10f);
        // Swinging wide: a firmer pull, still under 1 g more, and only for as long as it is still going out.
        pullIn += Mathf.Clamp(0.8f * (r - radius - 6f), 0f, 8f) * Mathf.Clamp01((radialSpeed + 4f) / 8f);
        float aroundAccel = Mathf.Clamp(1.2f * (wantT - vT), -8f, 8f);
        // What it needs relative to the lead (gravity acts on both alike, so it is left out): the turn round it.
        Vector3 lift = -outward * pullIn + around * aroundAccel;
        // The fly-by-wire holds a jet up only along its canopy: on its side it sinks (up to 1 g). When both are banked
        // alike they sink alike and the gap is untouched; only the difference matters, and only that is made up.
        var trL = (lead.CockpitRB() ?? lead.rb).transform;
        float cosW = Vector3.Dot(tr.up, Vector3.up), cosL = Vector3.Dot(trL.up, Vector3.up);
        lift += Vector3.ProjectOnPlane(Vector3.up, _fwd) * Mathf.Clamp(9.81f * (cosL * cosL - cosW * cosW), -9.81f, 9.81f);
        // Canopy toward the lead, banked lightly (at most 25 deg) toward the lift it wants; only ever rolling counterclockwise.
        Vector3 wantUp = -outward;
        if (Vector3.Dot(lift, -outward) > 0f) wantUp = Vector3.RotateTowards(-outward, lift.normalized, 25f * Mathf.Deg2Rad, 0f);
        float step = Mathf.Clamp(Mathf.DeltaAngle(_wingRoll, Vector3.SignedAngle(Vector3.up, wantUp, _fwd)), -5f * dt, 200f * dt);
        _wingRoll += step;
        _wingRollRate = Mathf.Lerp(_wingRollRate, step / dt, 0.2f);
        Vector3 up = Quaternion.AngleAxis(_wingRoll, _fwd) * Vector3.up;
        Vector3 onPlane = Vector3.ProjectOnPlane(up, tr.forward);
        float roll = _wingRollRate * Mathf.Deg2Rad + (onPlane.sqrMagnitude > 1e-4f ? Vector3.Dot(PostStall.TurnToward(tr.up, onPlane.normalized, 4f, 3f), tr.forward) : 0f);
        float q = Mathf.Clamp(Vector3.Dot(lift, tr.up) / speed, -0.12f, 0.18f);
        float yawRate = Mathf.Clamp(Vector3.Dot(lift, tr.right) / speed, -0.3f, 0.3f);
        float alongErr = Vector3.Dot(lead.transform.position - a.transform.position, _fwd);
        float thr = Mathf.Clamp((runOut ? 1f : 0.7f) + alongErr * 0.05f + Vector3.Dot(lead.rb.velocity - a.rb.velocity, _fwd) * 0.08f, 0f, 1f);
        Rates(a, tr.forward * roll + tr.right * -q + tr.up * yawRate, thr);
        if (!runOut) Trace(a, lead, $"corkscrew {_swept:0} deg, r {r:0} round {vT:0} m/s");
    }

    /// <summary>
    /// The rate controller for the mirror's moves: PostStall.ApplyRates for roll, yaw and throttle, but the pitch stick
    /// set for the fly-by-wire, which reads it as a pitch-rate request (stick x g limit x 9.81 / speed): the rate wanted
    /// plus a little correction, capped at gentle rates. Ordinary stick input; the airframe is left as it is.
    /// </summary>
    private static void Rates(Aircraft a, Vector3 omega, float throttle)
    {
        PostStall.ApplyRates(a, omega, throttle);
        float g = AceFlight.FbwG(a);
        if (g <= 0f || a.rb == null) return; // no fly-by-wire: the stick is the elevator, as ApplyRates assumes
        var rb = a.CockpitRB() ?? a.rb;
        float k = g * 9.81f / Mathf.Max(a.rb.velocity.magnitude, 60f);
        float want = Mathf.Clamp(rb.transform.InverseTransformDirection(omega).x, -0.4f, 0.4f);
        float now = rb.transform.InverseTransformDirection(rb.angularVelocity).x;
        a.GetInputs().pitch = Mathf.Clamp((want + 0.8f * (want - now)) / k, -1f, 1f);
    }

    /// <summary>
    /// Flies one jet of a turning pair: to centre + radial, moving with the pair and round it at orbitRate (rad/s,
    /// + counterclockwise from behind), its canopy toward wantUp, rolling at rollRate. The pull toward the centre is
    /// what keeps it on the circle; position and speed errors are trimmed on top.
    /// </summary>
    private static void Orbit(Aircraft a, Vector3 centre, Vector3 centreVel, Vector3 radial, Vector3 wantUp, float orbitRate, float rollRate, float throttle, bool hard = false)
    {
        var rb = a.CockpitRB() ?? a.rb;
        Transform tr = rb.transform;
        Vector3 fwd = tr.forward, up = tr.up;
        Vector3 vel = a.rb.velocity;
        float speed = Mathf.Max(vel.magnitude, 30f);
        Vector3 velDir = vel.sqrMagnitude > 1f ? vel.normalized : fwd;
        Vector3 spin = _fwd * orbitRate;
        Vector3 wantPos = centre + radial;
        Vector3 wantVel = centreVel + Vector3.Cross(spin, radial);
        // Damped hard: banking into a correction takes about a second, so speed errors are fought before position ones.
        Vector3 accel = (wantPos - a.transform.position) * 0.4f + (wantVel - vel) * 2.0f - radial * orbitRate * orbitRate;
        accel = Vector3.ClampMagnitude(accel, 70f);
        // A canopy direction given (the mirror's roll-in): banked over, the fly-by-wire no longer holds the jet up (it
        // carries gravity only along the canopy), so the sink is made up here; level, this adds nothing.
        if (wantUp != Vector3.zero && wantUp != Vector3.one) { float c = Vector3.Dot(up, Vector3.up); accel += Vector3.up * 9.81f * (1f - c * c); }
        // No canopy direction given: bank to turn, the lift (with gravity carried) tilted at most 60 deg.
        if (wantUp == Vector3.zero) wantUp = Vector3.RotateTowards(Vector3.up, (accel + Vector3.up * 9.81f).normalized, 60f * Mathf.Deg2Rad, 0f);
        // Vector3.one: bank wherever the lift is needed, all the way round (the barrel roll).
        else if (wantUp == Vector3.one) wantUp = (accel + Vector3.up * 9.81f).normalized;
        // Roll: the canopy onto wantUp, with the roll rate fed forward.
        Vector3 wantOnPlane = Vector3.ProjectOnPlane(wantUp, fwd);
        float rollCmd = rollRate;
        // The helix (hard) rolls and pulls harder than the gentle moves before it.
        if (wantOnPlane.sqrMagnitude > 1e-4f) rollCmd += Vector3.Dot(PostStall.TurnToward(up, wantOnPlane.normalized, hard ? 5f : 4f, hard ? 4f : 3f), fwd);
        float pitchCap = hard ? 0.4f : 0.25f;
        // Pitch: the part of the wanted acceleration along the canopy axis bends the path (a / V); a little rudder
        // for the sideways part.
        Vector3 accelPerp = accel - velDir * Vector3.Dot(accel, velDir);
        Vector3 pathRate = Vector3.Cross(velDir, accelPerp) / speed;
        // Pitch for the part of the turn along the lift; rudder, properly, for the part across it (in the corkscrew
        // that is the way round the circle, which the lift cannot give).
        Vector3 omega = fwd * rollCmd + tr.right * Mathf.Clamp(Vector3.Dot(pathRate, tr.right), -pitchCap, pitchCap)
                        + up * Mathf.Clamp(Vector3.Dot(pathRate, up), -0.4f, 0.4f);
        float along = Vector3.Dot(wantPos - a.transform.position, _fwd);
        float thr = Mathf.Clamp(throttle + along * 0.05f + (Vector3.Dot(wantVel, _fwd) - Vector3.Dot(vel, _fwd)) * 0.05f, 0f, 1f);
        Rates(a, omega, thr);
    }


    private static void Trace(Aircraft a, Aircraft lead, string what)
    {
        if (!RecordMode.Requested || Time.time < _nextTrace) return; // test runs only: not every frame of real play
        _nextTrace = Time.time + 0.4f;
        Vector3 rel = Quaternion.Inverse(Quaternion.LookRotation(_fwd, Vector3.up)) * (a.transform.position - lead.transform.position);
        Plugin.Log.LogInfo($"Mirror: {what}, wingman at right {rel.x:0} up {rel.y:0} back {-rel.z:0} m from the lead; banks {Bank(lead):0} / {Bank(a):0}; climb {lead.rb.velocity.y:0} / {a.rb.velocity.y:0} m/s, speed {lead.rb.velocity.magnitude:0} / {a.rb.velocity.magnitude:0}.");
    }

    private static float Bank(Aircraft a) =>
        Vector3.SignedAngle(Vector3.ProjectOnPlane(Vector3.up, a.transform.forward), a.transform.up, a.transform.forward);

    /// <summary>The scheduled angle round the lead (deg, 0 = above, + counterclockwise from behind), held within 45 deg
    /// ahead of and 20 deg behind where the wingman actually is.</summary>
    private static float Paced(Aircraft wing, Aircraft lead, float scheduled)
    {
        Vector3 rel = Vector3.ProjectOnPlane(wing.transform.position - lead.transform.position, _fwd);
        if (rel.sqrMagnitude < 1f) return scheduled;
        float actual = Vector3.SignedAngle(Vector3.up, rel, _fwd);
        return actual + Mathf.Clamp(Mathf.DeltaAngle(actual, scheduled), -20f, 45f);
    }

    /// <summary>A mirror two-ship flies its ingress wide abreast, the wingman on the right; null for anyone else.</summary>
    internal static Vector3? SlotOverride(ActiveEncounter enc, int wingman) =>
        wingman == 1 && enc != null && enc.Shots == IntroShots.Mirror && enc.Members.Count == 2 ? MirrorIngressSlot : null;

    /// <summary>True while the mirror pair flies close together on purpose (collision avoidance only below 8 m).</summary>
    internal static bool MirrorPair(Aircraft a, Aircraft b)
    {
        if (!IntroDirector.Playing || IntroDirector.Plan?.Shots != IntroShots.Mirror || IntroDirector.Clock > MirrorEnd) return false;
        if (_abortedFor == IntroDirector.Encounter) return false; // abandoned: ordinary collision avoidance again
        return Slot.TryGetValue(a, out int sa) && Slot.TryGetValue(b, out int sb) && sa + sb == 1;
    }

    /// <summary>The heading turned by yaw (deg, + right) and pitched by pitch (deg, + up).</summary>
    private static Vector3 Tilt(Vector3 fwd, Vector3 right, float yaw, float pitch)
    {
        Vector3 h = Quaternion.AngleAxis(yaw, Vector3.up) * fwd;
        Vector3 r = Vector3.Cross(Vector3.up, h).normalized;
        return (Quaternion.AngleAxis(-pitch, r) * h).normalized;
    }
}
