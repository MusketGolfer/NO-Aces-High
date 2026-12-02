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
/// the wingmen rejoin their slots the usual way. Skipped for a jet below 800 m, and never for helicopters.
/// </summary>
internal static class Entrances
{
    internal static bool IsEntrance(IntroShots s) => s is IntroShots.BombBurst or IntroShots.PeelOff or IntroShots.Vertical;

    /// <summary>When the move starts and ends, in intro seconds (matches the shot timing in IntroPlan).</summary>
    internal static (float start, float end) Window(IntroShots s) => s switch
    {
        IntroShots.BombBurst => (3.4f, 6.6f),
        IntroShots.PeelOff => (2.6f, 6.8f),
        IntroShots.Vertical => (2.6f, 6.8f),
        _ => (0f, 0f),
    };

    private static ActiveEncounter _for;
    private static float _forStart;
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
        if (a.radarAlt < 800f) return false;

        if (_for != enc || _forStart != start)
        {
            // The move begins: note the heading and each jet's place in the flight.
            _for = enc;
            _forStart = start;
            var lead = enc.LeadMember?.Aircraft ?? a;
            _fwd = Formations.FlatForward(lead, lead.transform.forward);
            Slot.Clear();
            int i = 0;
            foreach (var m in enc.Members.Where(m => m.Alive && m.Aircraft != null).OrderByDescending(m => m.Lead))
                Slot[m.Aircraft] = i++;
            Plugin.Log.LogInfo($"Entrance: {plan.Shots} for {enc.SquadronName} ({Slot.Count} jets).");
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
                    dir = Tilt(_fwd, right, side * (30f + 22f * (ring - 1)), 22f - 14f * (ring - 1));
                }
                FormationFlying.SteerTo(a, dir * speed, 1f, 85f);
                return true;
            }
            case IntroShots.PeelOff:
            {
                float at = slot * 0.7f;
                if (k < at) return false; // still in formation: the usual slot keeping flies it
                dir = Tilt(_fwd, right, -75f, -14f);
                FormationFlying.SteerTo(a, dir * speed, 1f, 80f);
                return true;
            }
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

    /// <summary>The heading turned by yaw (deg, + right) and pitched by pitch (deg, + up).</summary>
    private static Vector3 Tilt(Vector3 fwd, Vector3 right, float yaw, float pitch)
    {
        Vector3 h = Quaternion.AngleAxis(yaw, Vector3.up) * fwd;
        Vector3 r = Vector3.Cross(Vector3.up, h).normalized;
        return (Quaternion.AngleAxis(-pitch, r) * h).normalized;
    }
}
