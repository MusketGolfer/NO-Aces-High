using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Airframes tearing themselves apart. Two causes, two guards:
///
/// 1. Physics mode switches. The game simulates aircraft within 10 km of the camera as jointed parts and the rest as
///    one body, switching as the camera moves. The intro's camera cut moves it tens of kilometres at once, so whole
///    groups switch in a moment (the player's own jet as the camera leaves and comes back, the aces as it arrives),
///    and a switch made mid-manoeuvre can snap a joint. While the intro camera is cut away, and for 3 s after it
///    returns, no aircraft changes physics mode.
/// 2. Pulls past what the joints take. The aces' control law (PostStall.ApplyRates) caps the commanded pitch rate at
///    the one that makes a safe g at the present speed (see SafeG), whenever the wing is flying (AoA under 25 deg).
///
/// Every part an ace or the local player loses is logged with g, speed, joint stress and physics mode.
/// </summary>
internal static class Breakups
{
    private static float _freezeUntil;

    internal static void Apply(Harmony harmony)
    {
        Patches.Patch(harmony, "breakups: no physics switch around the intro cut",
            AccessTools.Method(typeof(Aircraft), "CheckPhysicsLod"), prefix: nameof(CheckPhysicsLodPrefix), owner: typeof(Breakups));
        Patches.Patch(harmony, "breakups: log lost parts",
            AccessTools.Method(typeof(UnitPart), nameof(UnitPart.Break)), prefix: nameof(DetachPrefix), owner: typeof(Breakups));
        Patches.Patch(harmony, "breakups: log broken joints",
            AccessTools.Method(typeof(UnitPart), "OnJointBreak"), prefix: nameof(JointBreakPrefix), owner: typeof(Breakups));
        Patches.Patch(harmony, "breakups: remember damage",
            AccessTools.Method(typeof(UnitPart), nameof(UnitPart.ApplyDamage)), prefix: nameof(DamagePrefix), owner: typeof(Breakups));
    }

    /// <summary>A joint gave way: which, at what load, and what was near (a collision and an overload look alike in the loss line).</summary>
    private static void JointBreakPrefix(UnitPart __instance, float breakForce)
    {
        try
        {
            var a = __instance.parentUnit as Aircraft;
            if (a == null || a.disabled || !(Encounters.IsAce(a) || a == Session.LocalAircraft)) return;
            if (LastJointLog.TryGetValue(a, out var t) && Time.time - t < 0.25f) return;
            LastJointLog[a] = Time.time;
            string joints = "";
            if (__instance is AeroPart aero && aero.Joints != null)
                foreach (var pj in aero.Joints)
                    joints += pj?.joint == null ? " [gone]" : $" [{pj.joint.GetType().Name} to {(pj.connectedPart != null ? pj.connectedPart.name : "?")}: {pj.joint.currentForce.magnitude:0}/{pj.joint.breakForce:0} N, {pj.joint.currentTorque.magnitude:0}/{pj.joint.breakTorque:0} Nm]";
            float near = float.MaxValue; string who = "nobody";
            foreach (var u in UnitRegistry.allUnits)
            {
                if (u == null || u == a) continue;
                float d = (u.transform.position - a.transform.position).magnitude;
                if (d < near) { near = d; who = u.definition?.unitName ?? u.name; }
            }
            Plugin.Log.LogInfo($"Joint: {a.definition?.unitName} #{a.GetInstanceID()} {__instance.name} gave way at {breakForce:0}, {a.gForce:0.0} g;{joints}; part hp {__instance.hitPoints:0}; nearest {who} {near:0} m; last hit {LastHit(a)}; {Motion(a)}.");
            if (!Hits.ContainsKey(a) && Trails.TryGetValue(a, out var q) && q.Count > 0) { Plugin.Log.LogInfo("Joint trail: " + string.Join(" | ", q)); q.Clear(); }
        }
        catch (Exception ex) { Plugin.Log.LogInfo("Joint log failed: " + ex.Message); }
    }

    // The last second of flying before an undamaged jet comes apart: who flew it, g, joint load, stick, rates.
    private static readonly bool Recording = Environment.CommandLine.IndexOf("-noahRecord", StringComparison.OrdinalIgnoreCase) >= 0;
    private static readonly Dictionary<Aircraft, Queue<string>> Trails = new();
    private static readonly Dictionary<Aircraft, float> NextTrail = new();

    /// <summary>Notes who is flying an ace this physics step (record mode only: it is a debugging trail).</summary>
    internal static void Trail(Aircraft a, string source)
    {
        if (!Recording || a == null || a.rb == null || !Encounters.IsAce(a)) return;
        if (NextTrail.TryGetValue(a, out var n) && Time.time < n) return;
        NextTrail[a] = Time.time + 0.08f;
        if (Trails.Count > 64) Trails.Clear();
        if (!Trails.TryGetValue(a, out var q)) Trails[a] = q = new Queue<string>();
        while (q.Count >= 14) q.Dequeue();
        var rb = a.CockpitRB() ?? a.rb;
        Vector3 w = rb.transform.InverseTransformDirection(rb.angularVelocity) * Mathf.Rad2Deg;
        var i = a.GetInputs();
        q.Enqueue($"{Time.time % 100f:00.00} {source} {a.gForce:0.0}g lim {AceFlight.SafeG(a):0.0}/{AceFlight.FbwG(a):0.0} load {AceFlight.StressOf(a):P0} p{i.pitch:0.00} r{i.roll:0.00} w({w.x:0},{w.y:0},{w.z:0})");
    }

    private static readonly Dictionary<Aircraft, float> LastJointLog = new();
    private static readonly Dictionary<Aircraft, (float at, string what)> Hits = new();
    private static string LastHit(Aircraft a) => Hits.TryGetValue(a, out var h) ? $"{h.what} {Time.time - h.at:0.00} s ago" : "none";

    private static void DamagePrefix(UnitPart __instance, float netPierceDamage, float netBlastDamage, float netFireDamage, float netImpactDamage)
    {
        if (__instance.parentUnit is not Aircraft a) return;
        if (Hits.Count > 64) Hits.Clear();
        Hits[a] = (Time.time, $"{__instance.name} pierce {netPierceDamage:0} blast {netBlastDamage:0} fire {netFireDamage:0} impact {netImpactDamage:0}");
    }

    /// <summary>Called every frame: holds the freeze while the camera is away and 3 s after it is back.</summary>
    internal static void Tick()
    {
        if (IntroDirector.Playing && IntroDirector.CameraCut) _freezeUntil = Time.unscaledTime + 3f;
    }

    private static bool CheckPhysicsLodPrefix(Aircraft __instance)
    {
        if (FlightTest.IsSubject(__instance)) return true; // the survey handles its own jet
        return Time.unscaledTime >= _freezeUntil;
    }

    private static readonly Dictionary<Aircraft, float> LastLog = new();

    /// <summary>Body rates (deg/s), stick, height and dive angle at the moment of a breakup.</summary>
    private static string Motion(Aircraft a)
    {
        try
        {
            var rb = a.CockpitRB() ?? a.rb;
            Vector3 w = rb.transform.InverseTransformDirection(rb.angularVelocity) * Mathf.Rad2Deg;
            var inp = a.GetInputs();
            Vector3 v = a.rb.velocity;
            float dive = Mathf.Asin(Mathf.Clamp(-v.y / Mathf.Max(v.magnitude, 1f), -1f, 1f)) * Mathf.Rad2Deg;
            return $"rates pitch {w.x:0} roll {w.z:0} yaw {w.y:0} deg/s, stick pitch {inp.pitch:0.00} roll {inp.roll:0.00} yaw {inp.yaw:0.00}, " +
                   $"{a.radarAlt:0} m up, {dive:0} deg {(dive >= 0f ? "down" : "up")}";
        }
        catch { return "motion unknown"; }
    }

    private static void DetachPrefix(UnitPart __instance)
    {
        try
        {
            var a = __instance.parentUnit as Aircraft;
            if (a == null || a.disabled) return;
            bool ace = Encounters.IsAce(a) || Encounters.IsRetreating(a);
            bool player = a == Session.LocalAircraft;
            if (!ace && !player) return;
            if (LastLog.TryGetValue(a, out var t) && Time.time - t < 0.5f) return; // one line per breakup, not per part
            LastLog[a] = Time.time;
            Plugin.Log.LogInfo($"Breakup: {(player ? "player" : "ace")} {a.definition?.unitName} #{a.GetInstanceID()} lost {__instance.name} at {a.gForce:0.0} g, " +
                               $"{a.speed * 3.6f:0} km/h, joint stress {AceFlight.StressOf(a):P0}, {(a.simplePhysics ? "single-body" : "jointed")} physics, " +
                               $"hp {__instance.hitPoints:0}{(IntroDirector.Playing ? ", during the intro" : "")}{(Time.unscaledTime < _freezeUntil ? " (physics switches frozen)" : "")}, " +
                               $"flying {PostStall.Describe(a)}; last hit {LastHit(a)}; {Motion(a)}.");
        }
        catch { /* logging only */ }
    }
}
