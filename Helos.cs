using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Helicopter aces. Helicopters fly their own AI (AIHeloCombatState: low, terrain-following, popping up for a
/// line of sight), which none of the jet-AI hooks touch, so they get their own:
/// - spawn: close (12 km), low (150 m above the ground) and at a helicopter's cruise speed, never in a held formation;
/// - mission: close air support near the fight unless the squadron says otherwise (target choice is the shared
///   CombatAI hook, so roles and SAM umbrellas apply);
/// - steering: leaving (retreat, bingo, winchester, the encounter over) and the way in to the target area go through
///   their own state's destination, low;
/// - no landing at a base mid-encounter (they leave instead), and no jet manoeuvres or jet flight-control limits.
/// </summary>
internal static class Helos
{
    internal const float SpawnDistance = 12000f;
    internal const float SpawnHeight = 150f;

    private static readonly Dictionary<AircraftDefinition, bool> Cache = new();

    internal static bool Is(AircraftDefinition d)
    {
        if (d == null || d.unitPrefab == null) return false;
        if (Cache.TryGetValue(d, out bool h)) return h;
        h = d.unitPrefab.GetComponentInChildren<HeloControlsFilter>(true) != null;
        Cache[d] = h;
        return h;
    }

    internal static bool Is(Aircraft a) => a != null && Is(a.definition);

    /// <summary>A helicopter's cruise speed for spawning: 60% of its top speed, at least 40 m/s.</summary>
    internal static float CruiseSpeed(AircraftDefinition d) => Mathf.Max(40f, (d?.aircraftParameters?.maxSpeed ?? 70f) * 0.6f);

    private static readonly AccessTools.FieldRef<PilotBaseState, GlobalPosition> Destination =
        AccessTools.FieldRefAccess<PilotBaseState, GlobalPosition>("destination");
    private static readonly AccessTools.FieldRef<AIHeloCombatState, float> DesiredHeight =
        AccessTools.FieldRefAccess<AIHeloCombatState, float>("desiredHeight");
    private static readonly AccessTools.FieldRef<AIHeloCombatState, Unit> CurrentTarget =
        AccessTools.FieldRefAccess<AIHeloCombatState, Unit>("currentTarget");
    private static readonly AccessTools.FieldRef<PilotBaseState, Aircraft> StateAircraft =
        AccessTools.FieldRefAccess<PilotBaseState, Aircraft>("aircraft");

    internal static void Apply(Harmony harmony)
    {
        Patches.Patch(harmony, "helicopter aces: leaving and the way in",
            AccessTools.Method(typeof(AIHeloCombatState), "RunCombatModes"),
            postfix: nameof(RunCombatModesPostfix), owner: typeof(Helos));
    }

    /// <summary>After the helicopter AI picked where to fly: a leaving ace heads for the map edge, an attacker with nothing to shoot yet for the target area.</summary>
    private static void RunCombatModesPostfix(AIHeloCombatState __instance)
    {
        try
        {
            var a = StateAircraft(__instance);
            if (a == null || !Encounters.IsAce(a) && !Encounters.IsEgressing(a)) return;
            if (Encounters.TryGetEgressDestination(a, out var edge, out _))
            {
                Destination(__instance) = edge;
                CurrentTarget(__instance) = null;
                DesiredHeight(__instance) = 60f;
                return;
            }
            if (GroundWar.TryGetIngress(a, CurrentTarget(__instance), out var dest, out _))
            {
                Destination(__instance) = dest;
                DesiredHeight(__instance) = 80f;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("Helicopter ace steering failed: " + ex.Message);
        }
    }
}
