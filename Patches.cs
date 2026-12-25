using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

namespace NOAcesHigh;

internal static class Patches
{
    /// <summary>Applies each patch on its own so a game update that breaks one leaves the rest working.</summary>
    internal static void Apply(Harmony harmony)
    {
        Patch(harmony, "threat from kills",
            AccessTools.Method(typeof(FactionHQ), nameof(FactionHQ.ReportKillAction)),
            postfix: nameof(ReportKillActionPostfix));
        Patch(harmony, "threat from captured bases",
            AccessTools.Method(typeof(Airbase), "CaptureFaction"),
            prefix: nameof(CaptureFactionPrefix), postfix: nameof(CaptureFactionPostfix));
        // MissionManager.OnDestroy sets onMissionLoad to null, so subscribing to the event does not survive a
        // return to the menu; patch the method that raises it instead.
        Patch(harmony, "reset on mission load",
            AccessTools.Method(typeof(MissionManager), nameof(MissionManager.SetMission)),
            postfix: nameof(SetMissionPostfix));
        // Egress replaces the attack half of the combat state; RunEvadeMode (missile defence) still runs after it.
        Patch(harmony, "ace egress and formation steering",
            AccessTools.Method(typeof(AIPilotCombatModes), "RunAttackMode"),
            prefix: nameof(RunAttackModePrefix), postfix: nameof(RunAttackModePostfix));
        Patch(harmony, "aces leave instead of landing (no ejecting for want of a runway)",
            AccessTools.Method(typeof(Pilot), nameof(Pilot.SwitchState)),
            prefix: nameof(SwitchStatePrefix));
        Patch(harmony, "formation: no dive on a radar lock",
            AccessTools.Method(typeof(AIPilotCombatModes), "RunEvadeMode"),
            prefix: nameof(RunEvadeModePrefix), postfix: nameof(RunEvadeModePostfix));
        foreach (var name in new[] { "ChooseCombatMode", "AssessHQTargets", "ManageTarget" })
            Patch(harmony, "ace egress: no " + name,
                AccessTools.Method(typeof(AIPilotCombatModes), name),
                prefix: nameof(SkipWhileEgressingPrefix));
        Patch(harmony, "coordinated squadrons hold single shots",
            AccessTools.Method(typeof(Pilot), nameof(Pilot.Fire)),
            prefix: nameof(Coordination.FirePrefix), owner: typeof(Coordination));
        Patch(harmony, "a convoy's transport uses its weapons",
            AccessTools.Method(typeof(WeaponStation), nameof(WeaponStation.CalcOpportunityThreat)),
            postfix: nameof(Convoy.OpportunityPostfix), owner: typeof(Convoy));
        Carrier.Apply(harmony);
        Airlift.Apply(harmony);
        LossLog.Apply(harmony);
        AceFlight.Apply(harmony);
        Helos.Apply(harmony);
        NetSync.Apply(harmony);
        AcesMenu.Apply(harmony);
        PostStall.Apply(harmony);
        FlightTest.Apply(harmony);
        FlightTest.ApplyPilotPatch(harmony);
        FlightTest.ApplyPhysicsPatch(harmony);
        LiveryForge.ApplyPatch(harmony);
        Breakups.Apply(harmony);
        IntroDirector.Apply(harmony);
        IntroGate.Apply(harmony);
        HudLayoutBridge.Apply(harmony);
        Chatter.ApplyUiPlusPatch(harmony);
        RadioEvents.Apply(harmony);
        Patch(harmony, "aces prefer the player",
            AccessTools.Method(typeof(CombatAI), nameof(CombatAI.ChooseHQTarget)),
            postfix: nameof(ChooseHQTargetPostfix));
    }

    /// <summary>Features whose patch could not be applied (shown at the top of the settings).</summary>
    internal static readonly System.Collections.Generic.List<string> Failed = new();

    internal static void Patch(Harmony harmony, string what, MethodBase target, string prefix = null, string postfix = null, Type owner = null)
    {
        owner ??= typeof(Patches);
        if (target == null)
        {
            Plugin.Log.LogError($"Patch target for '{what}' not found; that feature is off. The game may have updated.");
            Failed.Add(what);
            return;
        }
        ClearDeadPatches(harmony, target);
        try
        {
            harmony.Patch(target,
                prefix: prefix == null ? null : new HarmonyMethod(owner, prefix),
                postfix: postfix == null ? null : new HarmonyMethod(owner, postfix));
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"Patching '{what}' failed; that feature is off. {ex.Message}");
            Failed.Add(what);
        }
    }

    /// <summary>
    /// A mod whose patch names a parameter the game has since renamed fails to apply, but Harmony keeps the patch on its
    /// list and then every later patch of that method fails too. (0.35 renamed AutopilotPlane.AutoAim's "destination",
    /// which stops several aircraft mods' hooks.) Such a patch can never run, so it is taken off the list.
    /// </summary>
    private static void ClearDeadPatches(Harmony harmony, MethodBase target)
    {
        try
        {
            var info = Harmony.GetPatchInfo(target);
            if (info == null) return;
            var names = new HashSet<string>();
            foreach (var p in target.GetParameters()) names.Add(p.Name);
            var all = new List<Patch>(info.Prefixes);
            all.AddRange(info.Postfixes);
            all.AddRange(info.Finalizers);
            foreach (var patch in all)
            {
                string missing = null;
                foreach (var p in patch.PatchMethod.GetParameters())
                {
                    // "__instance", "__0", "___field" and the like are Harmony's own; a postfix's first parameter may be the result passed through.
                    if (p.Name.StartsWith("__") || names.Contains(p.Name) || p.IsDefined(typeof(HarmonyArgument), false)) continue;
                    if (p.Position == 0 && patch.PatchMethod.ReturnType == p.ParameterType) continue;
                    if (typeof(Delegate).IsAssignableFrom(p.ParameterType)) continue;
                    missing = p.Name;
                    break;
                }
                if (missing == null || patch.PatchMethod.IsDefined(typeof(HarmonyArgument), false) || patch.PatchMethod.DeclaringType.IsDefined(typeof(HarmonyArgument), false)) continue;
                Plugin.Log.LogWarning($"{patch.owner}'s patch of {target.DeclaringType?.Name}.{target.Name} asks for a parameter \"{missing}\" the game no longer has. It cannot run and blocks other mods' patches, so it was removed.");
                try { harmony.Unpatch(target, patch.PatchMethod); }
                catch { /* off the list; rebuilding the method throws while another dead patch is still on it */ }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Could not check the patches of {target.Name}: {ex.Message}");
        }
    }

    private static void SetMissionPostfix()
    {
        try
        {
            Encounters.ResetForMission();
            NetSync.Reset();
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("Mission reset failed: " + ex.Message);
        }
    }

    // ---- Threat meter -------------------------------------------------------------------------

    private static void ReportKillActionPostfix(Player player, Unit target, float factor)
    {
        try
        {
            // Human kills only (AI kills report no player); each side's pilots raise their own side's meter.
            if (target == null || target is Missile || player == null || player.HQ == null) return;
            if (target.NetworkHQ == player.HQ) return; // friendly fire is not a threat to the enemy
            Encounters.AddThreat(player.HQ, player, ThreatValue(target) * factor,
                target.definition != null ? target.definition.unitName : target.name);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("Threat from kill failed: " + ex.Message);
        }
    }

    /// <summary>Fighter 10, other fixed-wing (bomber, AWACS, transport) 20, helicopter 6, ship 30, vehicle 2, building 1.</summary>
    internal static float ThreatValue(Unit target)
    {
        switch (target)
        {
            case Aircraft aircraft:
                if (aircraft.GetControlsFilter() is HeloControlsFilter) return 6f;
                return aircraft.definition.roleIdentity.antiAir >= 0.2f ? 10f : 20f;
            case Ship:
                return 30f;
            case Building:
                return 1f;
            default:
                return 2f;
        }
    }

    private static void CaptureFactionPrefix(Airbase __instance, out FactionHQ __state)
    {
        __state = __instance.CurrentHQ;
    }

    private static void CaptureFactionPostfix(Airbase __instance, FactionHQ __state)
    {
        try
        {
            // The side that took the base becomes more of a threat to the side that lost it.
            FactionHQ before = __state, after = __instance.CurrentHQ;
            if (before == null || after == null || before == after) return;
            RadioEvents.BaseLost(before);
            Encounters.AddThreat(after, null, Plugin.BaseLossBonus.Value, $"{Factions.Short(before)} lost airbase {__instance.name}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("Threat from base capture failed: " + ex.Message);
        }
    }

    // ---- Egress -------------------------------------------------------------------------------

    internal static readonly AccessTools.FieldRef<PilotBaseState, Aircraft> StateAircraft =
        AccessTools.FieldRefAccess<PilotBaseState, Aircraft>("aircraft");
    private static readonly AccessTools.FieldRef<PilotBaseState, GlobalPosition> StateDestination =
        AccessTools.FieldRefAccess<PilotBaseState, GlobalPosition>("destination");
    private static readonly AccessTools.FieldRef<AIPilotCombatModes, Unit> CurrentTarget =
        AccessTools.FieldRefAccess<AIPilotCombatModes, Unit>("currentTarget");
    private static readonly AccessTools.FieldRef<AIPilotCombatModes, bool> AimVelocity =
        AccessTools.FieldRefAccess<AIPilotCombatModes, bool>("aimVelocity");
    private static readonly AccessTools.FieldRef<AIPilotCombatModes, float> TargetHeight =
        AccessTools.FieldRefAccess<AIPilotCombatModes, float>("targetHeight");
    private static readonly AccessTools.FieldRef<AIPilotCombatModes, bool> FollowTerrain =
        AccessTools.FieldRefAccess<AIPilotCombatModes, bool>("followTerrain");
    private static readonly AccessTools.FieldRef<AIPilotCombatModes, bool> IgnoreCollision =
        AccessTools.FieldRefAccess<AIPilotCombatModes, bool>("ignoreCollision");
    private static readonly AccessTools.FieldRef<AIPilotCombatModes, float> AimEffort =
        AccessTools.FieldRefAccess<AIPilotCombatModes, float>("aimEffort");
    private static readonly AccessTools.FieldRef<AIPilotCombatModes, Vector3> AimTargetVel =
        AccessTools.FieldRefAccess<AIPilotCombatModes, Vector3>("aimTargetVel");

    /// <summary>
    /// An egressing ace drops its target and all attack logic and runs for the map edge at full throttle.
    /// Skipping only this leaves RunEvadeMode free to bend that course to defeat missiles and pop countermeasures.
    /// </summary>
    /// A wingman holding formation on the way in does the same with its slot as the destination, keeping its target.
    /// Destinations carry the slot's altitude, so terrain following (which holds a radar height instead) is off;
    /// the terrain warning still pulls up.
    /// </summary>
    private static bool RunAttackModePrefix(AIPilotCombatModes __instance)
    {
        try
        {
            Aircraft aircraft = StateAircraft(__instance);
            // Terrain masking: low and behind the ground, with the game's own terrain following holding the height.
            if (TerrainTactics.TryGetSteer(aircraft, out var cover, out float coverHeight))
            {
                StateDestination(__instance) = cover;
                AimVelocity(__instance) = false;
                FollowTerrain(__instance) = true;
                TargetHeight(__instance) = coverHeight;
                IgnoreCollision(__instance) = false;
                AimEffort(__instance) = 1f;
                AimTargetVel(__instance) = Vector3.zero;
                aircraft.GetInputs().throttle = 1f;
                return false;
            }
            bool egress = Encounters.TryGetEgressDestination(aircraft, out var destination, out float throttle);
            if (!egress && !Encounters.TryGetFormationDestination(aircraft, out destination, out throttle) &&
                !GroundWar.TryGetCrank(aircraft, out destination, out throttle) &&
                !GroundWar.TryGetHold(aircraft, out destination, out throttle) &&
                !Convoy.TryGetVitalCourse(aircraft, CurrentTarget(__instance), AttackModeField?.GetValue(__instance)?.ToString(), out destination, out throttle) &&
                !ConvoyPosted(aircraft, CurrentTarget(__instance), out destination, out throttle) &&
                !GroundWar.TryGetEscortDestination(aircraft, out destination, out throttle) &&
                !GroundWar.TryGetIngress(aircraft, CurrentTarget(__instance), out destination, out throttle))
            {
                Carrier.Steer(aircraft, CurrentTarget(__instance), AttackModeField?.GetValue(__instance)?.ToString(), ref StateDestination(__instance), ref TargetHeight(__instance));
                return true;
            }
            if (egress) CurrentTarget(__instance) = null;
            StateDestination(__instance) = destination;
            AimVelocity(__instance) = !egress && Airlift.GoingHome(aircraft);
            FollowTerrain(__instance) = false;
            IgnoreCollision(__instance) = false;
            AimEffort(__instance) = egress ? 0.5f : 0.6f;
            AimTargetVel(__instance) = Vector3.zero;
            aircraft.GetInputs().throttle = throttle;
            return false;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("Ace formation steering failed: " + ex.Message);
            return true;
        }
    }

    /// <summary>A convoy escort with no threat to deal with, or its radar hunter with no radar to shoot at: back to its post.</summary>
    private static bool ConvoyPosted(Aircraft a, Unit target, out GlobalPosition destination, out float throttle)
    {
        destination = default;
        throttle = 1f;
        var enc = Encounters.EncounterOf(a);
        if (enc == null || enc.Ended || !Convoy.Escorts(enc, a)) return false;
        if (Roles.Of(a) == AceRole.Sead ? target != null && !target.disabled && GroundWar.HasTarget(a) : Convoy.ThreatFor(enc, a) != null) return false;
        return Convoy.TryGetPost(a, out destination, out throttle);
    }

    private static readonly AccessTools.FieldRef<AIPilotCombatModes, List<Missile>> MissileAlerts =
        AccessTools.FieldRefAccess<AIPilotCombatModes, List<Missile>>("missileAlerts");

    /// <summary>
    /// A flight holding formation does not dive for the deck when it is only locked: the stock radar evasion drops
    /// the target height to 10 m on a lock alone. With a missile actually in the air the formation breaks anyway
    /// and the evasion runs as normal.
    /// </summary>
    /// <summary>An airborne ace is never switched into the game's landing state; it leaves instead (Encounters.RefuseLanding).</summary>
    private static bool SwitchStatePrefix(Pilot __instance, PilotBaseState state)
    {
        try
        {
            if (state is not (AIPilotLandingState or AIHeloLandingState) || __instance == null) return true;
            return !Encounters.RefuseLanding(__instance.aircraft);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("Ace landing check failed: " + ex.Message);
            return true;
        }
    }

    /// <summary>Terrain masking also beats the stock missile evasion's course (its countermeasures still run).</summary>
    private static readonly FieldInfo AttackModeField = AccessTools.Field(typeof(AIPilotCombatModes), "attackMode");
    private static readonly FieldInfo MissileAlertsField = AccessTools.Field(typeof(AIPilotCombatModes), "missileAlerts");

    private static float Nz(float y) => float.IsNaN(y) ? float.MinValue : y;

    /// <summary>The stock AI is in its "no target" mode with no missile to dodge.</summary>
    private static bool IsNoTarget(AIPilotCombatModes ai)
    {
        if (AttackModeField?.GetValue(ai)?.ToString() != "NoTarget") return false;
        return !(MissileAlertsField?.GetValue(ai) is System.Collections.ICollection alerts && alerts.Count > 0);
    }

    private static void RunEvadeModePostfix(AIPilotCombatModes __instance, ref GlobalPosition evadeDestination)
    {
        try
        {
            var a = StateAircraft(__instance);
            if (Convoy.IsVital(a) && MissileAlerts(__instance) is { Count: > 0 })
            {
                // A heavy transport cannot out-turn a missile, and the game's dive for the deck would take its laser into
                // thick air: it turns across the missile's path as usual, but keeps its height.
                Vector3 e = evadeDestination.ToLocalPosition();
                float cruise = Convoy.CruiseY(Encounters.EncounterOf(a), a);
                e.y = a.transform.position.y + Mathf.Clamp(cruise - a.transform.position.y, -100f, 100f);
                evadeDestination = e.ToGlobalPosition();
                FollowTerrain(__instance) = false;
                return;
            }
            if (Convoy.IsVital(a)) return; // locked, or with nothing to shoot at: it keeps its course
            if (TerrainTactics.TryGetSteer(a, out var cover, out float h))
            {
                evadeDestination = cover;
                FollowTerrain(__instance) = true;
                TargetHeight(__instance) = h;
            }
            else if (GroundWar.TryGetLowIngress(a, out float low))
            {
                // An attacker near a SAM it cannot outrange comes in below the radar, the game's terrain following holding it.
                FollowTerrain(__instance) = true;
                TargetHeight(__instance) = low;
            }
            else if (a != null && Encounters.IsAce(a) && !Encounters.IsEgressing(a) && IsNoTarget(__instance))
            {
                // With nothing to fight the stock AI flies at a point on the ground (the nearest objective or
                // airbase), which at speed is a steep dive at the ground or the sea. Aces hold their height instead,
                // at least 1,000 m above the ground under them and at the point.
                Vector3 d = evadeDestination.ToLocalPosition();
                float ground = Mathf.Max(Datum.LocalSeaY, Nz(TerrainTactics.GroundY(a.transform.position)), Nz(TerrainTactics.GroundY(d)));
                d.y = Mathf.Max(a.transform.position.y, ground + 1000f);
                evadeDestination = d.ToGlobalPosition();
                FollowTerrain(__instance) = false;
            }
        }
        catch { /* steering only */ }
    }

    private static bool RunEvadeModePrefix(AIPilotCombatModes __instance, ref GlobalPosition evadeDestination)
    {
        try
        {
            Aircraft aircraft = StateAircraft(__instance);
            // Lock-only evasion is skipped in formation, and for any ace while the intro runs (holding fire).
            if (!(Encounters.InFormationSlot(aircraft) || Encounters.IsFormationLead(aircraft) || (Encounters.IsAce(aircraft) && IntroGate.HoldingFor(aircraft)) || Convoy.KeepsCourse(aircraft) || Convoy.IsVital(aircraft))) return true;
            var alerts = MissileAlerts(__instance);
            if (alerts != null && alerts.Count > 0) return true;
            if (aircraft.countermeasureTrigger && !aircraft.disabled) aircraft.Countermeasures(false, aircraft.countermeasureManager.activeIndex); // the last missile is gone: stop
            evadeDestination = StateDestination(__instance);
            return false;
        }
        catch { return true; }
    }

    /// <summary>While the flight holds formation its lead flies no faster than cruise, so the wingmen can keep station.</summary>
    private static void RunAttackModePostfix(AIPilotCombatModes __instance)
    {
        try
        {
            Aircraft aircraft = StateAircraft(__instance);
            if (!Encounters.IsFormationLead(aircraft)) return;
            var inputs = aircraft.GetInputs();
            float cruise = aircraft.GetAircraftParameters()?.cruiseThrottle ?? 0.85f;
            if (inputs.throttle > cruise) inputs.throttle = cruise;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("Ace formation lead throttle failed: " + ex.Message);
        }
    }

    /// <summary>No target picks or attack-mode changes while egressing (those can fire weapons).</summary>
    private static bool SkipWhileEgressingPrefix(AIPilotCombatModes __instance)
    {
        try
        {
            return !Encounters.IsEgressing(StateAircraft(__instance));
        }
        catch
        {
            return true;
        }
    }

    // ---- Targeting ----------------------------------------------------------------------------

    /// <summary>Aces go for their target pilot whenever their HQ has a good track on them and a weapon can use it.</summary>
    private static void ChooseHQTargetPostfix(Unit searcher, List<WeaponStation> stationList, ref CombatAI.TargetSearchResults __result)
    {
        try
        {
            if (!Encounters.IsAce(searcher)) return;
            var role = Roles.Of(searcher as Aircraft);
            // Attackers pick their ground target by mission; escorts turn on whoever goes for the attackers.
            if (Roles.IsAttacker(role))
            {
                if (GroundWar.TryPickTarget(searcher as Aircraft, stationList, __result, out var picked)) __result = picked;
                return;
            }
            Aircraft player = Encounters.TargetOf(searcher as Aircraft);
            // Squadron against squadron: an ace of the rival flight close by comes first.
            var rival = Encounters.NearestRivalAce(searcher as Aircraft, 10000f);
            bool dealt = Coordination.TryGetAssigned(Encounters.EncounterOf(searcher as Aircraft), searcher as Aircraft, out _);
            if (!dealt && rival != null && (player == null || player.disabled ||
                (rival.GlobalPosition() - searcher.GlobalPosition()).magnitude < (player.GlobalPosition() - searcher.GlobalPosition()).magnitude))
                player = rival;
            if (Encounters.EncounterOf(searcher as Aircraft) is { Ended: false } convoy && Convoy.Escorts(convoy, searcher as Aircraft))
            {
                // A convoy's escort takes on what comes near the aircraft it guards, and nothing else.
                player = Convoy.ThreatFor(convoy, searcher as Aircraft);
                GroundWar.NoteEscortThreat(searcher as Aircraft, player);
            }
            else if (role == AceRole.Escort && Encounters.EncounterOf(searcher as Aircraft) is { Ended: false, Mission: not AceMission.Hunt } escortEnc)
            {
                var threat = GroundWar.ThreatToAttackers(escortEnc);
                GroundWar.NoteEscortThreat(searcher as Aircraft, threat);
                player = threat ?? (System.Linq.Enumerable.Any(GroundWar.Attackers(escortEnc)) ? null : player);
            }
            if (player == null || player.disabled) return;
            if (__result.target == player) return;

            FactionHQ hq = searcher.NetworkHQ;
            if (hq == null || !hq.trackingDatabase.TryGetValue(player.persistentID, out var tracking)) return;
            if (!hq.IsTargetPositionAccurate(player, 1000f)) return;

            float range = FastMath.Distance(tracking.GetPosition(), searcher.GlobalPosition());
            WeaponStation best = null;
            float bestOpportunity = 0f;
            foreach (var station in stationList)
            {
                if (station.Ammo <= 0 || station.Cargo) continue;
                var ot = CombatAI.AnalyzeTarget(station, searcher, tracking, out _, 0f, range, 100f);
                if (ot.opportunity > bestOpportunity)
                {
                    bestOpportunity = ot.opportunity;
                    best = station;
                }
            }
            if (best != null)
                __result = new CombatAI.TargetSearchResults(player, best, bestOpportunity, __result.outOfAmmo, false);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("Ace targeting failed: " + ex.Message);
        }
    }
}
