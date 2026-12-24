using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Ground missions: where the flight goes, what each attacker picks on, and where the escorts fly.
///
/// - Close air support: the area around where the hunted pilot was when the aces launched ("near the fight").
///   Attackers pick on what is fighting their own side's troops, then on air defences, then on the rest there.
/// - Strike: the hunted side's objective nearest the aces' way in (an airbase, else the fight). Attackers go for
///   ships, buildings and high-value units, air defences in their way first.
/// - Radar hunters (SEAD, either mission): air-defence radars that are emitting, nearest the attackers' way first.
/// The game's own weapon analysis still decides which weapon fits which target; this only weighs where to point it.
/// Escorts fly above and behind the lead attacker, and turn on any of the hunted side's aircraft that come within
/// 15 km of an attacker.
/// </summary>
internal static class GroundWar
{
    private const float CasRadius = 20000f;    // m around the fight
    private const float ConvoyShare = 0.6f;      // of the strike radius: how far from its objective a convoy bombs

    /// <summary>
    /// A convoy sets out knowing where its objective's buildings stand. (A side only tracks what it has seen, so an
    /// airbase nobody has flown over would have nothing on it to aim at until the bombers are on top of it.)
    /// </summary>
    internal static void BriefTargets(ActiveEncounter enc)
    {
        if (enc?.EnemyHQ == null || enc.TargetHQ == null) return;
        foreach (var u in UnitRegistry.allUnits)
        {
            if (u is not Building || u.disabled || u.NetworkHQ != enc.TargetHQ) continue;
            if ((u.GlobalPosition() - enc.MissionPoint).magnitude > StrikeRadius * ConvoyShare || enc.EnemyHQ.GetTrackingData(u.persistentID) != null) continue;
            try { enc.EnemyHQ.RpcUpdateTrackingInfo(u.persistentID); } catch { /* not networked yet: next time */ }
        }
    }

    private const float StrikeRadius = 12000f; // m around the objective
    private const float EscortGuard = 15000f;  // m: hostile aircraft this close to an attacker draw the escorts
    private const float SelfDefence = 5000f;   // m: an attacker turns on an aircraft this close if the game picks it

    /// <summary>Sets the mission point at launch: the fight for CAS, the nearest objective on the way in for a strike.</summary>
    internal static void SetUp(ActiveEncounter enc, GlobalPosition fight, GlobalPosition spawn, bool basesOnly = false)
    {
        enc.MissionPoint = fight;
        enc.MissionName = "the fight";
        if (enc.Mission != AceMission.Strike || enc.TargetHQ == null) return;
        float best = float.MaxValue;
        foreach (var airbase in FactionRegistry.airbaseLookup.Values)
        {
            if (airbase == null || airbase.CurrentHQ != enc.TargetHQ) continue;
            GlobalPosition p = airbase.transform.GlobalPosition();
            // Nearest to the aces' way in, a little toward the fight.
            float d = (p - spawn).magnitude + 0.3f * (p - fight).magnitude;
            if (d < best)
            {
                best = d;
                enc.MissionPoint = p;
                enc.MissionName = string.IsNullOrEmpty(airbase.name) ? "an airbase" : airbase.name;
            }
        }
        if (basesOnly) return; // a convoy's bombs are for buildings
        // A fleet at sea is an objective too (weighted as a better prize: it is what a strike package is for).
        foreach (var u in UnitRegistry.allUnits)
        {
            if (u is not Ship ship || ship.disabled || ship.NetworkHQ != enc.TargetHQ) continue;
            GlobalPosition p = ship.GlobalPosition();
            float d = ((p - spawn).magnitude + 0.3f * (p - fight).magnitude) * 0.8f;
            if (d < best)
            {
                best = d;
                enc.MissionPoint = p;
                enc.MissionUnit = ship;
                enc.MissionName = $"the fleet ({ship.unitName})";
            }
        }
    }

    /// <summary>A strike on a fleet follows it: the mission point moves with the ship (or the nearest of its group left).</summary>
    private static void FollowFleet(ActiveEncounter enc)
    {
        if (enc.MissionUnit == null) return;
        if (enc.MissionUnit.disabled)
        {
            Vector3 last = enc.MissionUnit.transform.position;
            enc.MissionUnit = UnitRegistry.allUnits.OfType<Ship>()
                .Where(s => !s.disabled && s.NetworkHQ == enc.TargetHQ && (s.transform.position - last).sqrMagnitude < 15000f * 15000f)
                .OrderBy(s => (s.transform.position - last).sqrMagnitude).FirstOrDefault();
            if (enc.MissionUnit == null) return;
        }
        enc.MissionPoint = enc.MissionUnit.GlobalPosition();
    }

    /// <summary>The armour tier a flight's weapons must beat: its fleet objective's, else 0.</summary>
    internal static float ObjectiveArmour(ActiveEncounter enc) => enc?.MissionUnit is Ship s && s.definition != null ? s.definition.armorTier : 0f;

    private static bool IsSurface(Unit u) => u is GroundVehicle or Building or Ship;
    internal static bool IsAirDefence(Unit u) => u.definition != null && u.definition.roleIdentity.antiAir >= 0.3f && IsSurface(u);

    /// <summary>
    /// An attacker's target: the best (game opportunity x mission weight) of what its side tracks, or false to leave
    /// the game's own choice (nothing fitting, or an enemy aircraft right on top of it).
    /// </summary>
    internal static bool TryPickTarget(Aircraft a, List<WeaponStation> stations, CombatAI.TargetSearchResults stock, out CombatAI.TargetSearchResults result)
    {
        result = stock;
        var enc = Encounters.EncounterOf(a);
        if (enc == null || enc.Ended || a?.NetworkHQ == null) return false;
        AceRole role = Roles.Of(a);
        if (!Roles.IsAttacker(role)) return false;
        bool vital = Convoy.IsVital(a);
        var convoyed = Convoy.VitalAircraft(enc);
        // Self-defence: the game wants the aircraft that is on top of us.
        if (!vital && stock.target is Aircraft near && (near.GlobalPosition() - a.GlobalPosition()).magnitude < SelfDefence) return false;

        GlobalPosition centre = enc.MissionPoint;
        float radius = enc.Mission == AceMission.Strike ? StrikeRadius : CasRadius;
        var ours = enc.EnemyHQ;
        Unit bestUnit = null;
        WeaponStation bestStation = null;
        float bestScore = 0f, bestOpp = 0f;
        foreach (var kv in a.NetworkHQ.trackingDatabase)
        {
            var info = kv.Value;
            if (!info.TryGetUnit(out var u) || u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == a.NetworkHQ) continue;
            if (!IsSurface(u)) continue;
            if (!a.NetworkHQ.IsTargetPositionAccurate(u, 1000f)) continue;
            GlobalPosition up = info.GetPosition();
            float fromCentre = (up - centre).magnitude;
            float range = (up - a.GlobalPosition()).magnitude;
            bool radar = u.HasRadarEmission();
            bool aa = IsAirDefence(u);

            float weight;
            switch (role)
            {
                case AceRole.Sead:
                    if (!radar) continue;
                    // A convoy's hunter clears the convoy's way and leaves every other radar on the map alone.
                    if (convoyed != null && Mathf.Min(fromCentre, (up - convoyed.GlobalPosition()).magnitude) > Mathf.Max(20000f, u.GetMaxRange() + 5000f)) continue;
                    weight = aa ? 10f : 3f;
                    // Radars covering the way to the mission point first.
                    weight *= Mathf.Lerp(1.5f, 0.5f, Mathf.Clamp01(fromCentre / (radius * 3f)));
                    break;
                case AceRole.Cas:
                    if (fromCentre > radius * 1.5f) continue;
                    weight = 1f;
                    if (u is GroundVehicle && InContact(u, ours)) weight *= 3f;
                    if (u is GroundVehicle && u.speed > 3f) weight *= 1.5f; // a convoy on the move
                    if (aa) weight *= 2f;
                    if (u is Building) weight *= 0.4f;
                    weight *= Mathf.Lerp(1.5f, 0.5f, fromCentre / (radius * 1.5f));
                    break;
                default: // strike
                    if (fromCentre > radius * (vital ? ConvoyShare : 1.5f) && (vital || !(aa && range < 15000f))) continue; // a convoy goes for its objective and nothing else
                    weight = u is Ship ? 3f : u is Building ? 2f : u is GroundVehicle && u.speed > 3f ? 1.5f : 1f; // ships, buildings, convoys
                    if (u == enc.MissionUnit) weight *= 2f; // the flagship of a fleet strike
                    weight *= 1f + Mathf.Sqrt(Mathf.Max(u.definition?.value ?? 0f, 0f)) * 0.05f;
                    if (aa) weight *= 2f; // what shoots at us, on the way in
                    break;
            }

            foreach (var st in stations)
            {
                if (st == null || st.Cargo || st.Ammo <= 0 || st.WeaponInfo == null || st.WeaponInfo.nuclear) continue;
                if (vital && st.WeaponInfo.energy) continue; // its laser aims itself, at missiles
                var ot = CombatAI.AnalyzeTarget(st, a, info, out _, 0f, range, 100f);
                if (ot.opportunity <= 0f) continue;
                // Under a SAM umbrella this weapon cannot outrange: leave it until the radar hunters have done their
                // work (much less while one of ours is still on it). A SAM this weapon outranges: kill it from outside.
                float umbrella = 1f;
                if (role != AceRole.Sead)
                {
                    float reach = st.WeaponInfo.targetRequirements.maxRange;
                    foreach (var sam in Umbrellas(a))
                    {
                        if (sam.unit == u) { umbrella *= reach >= sam.reach * 0.9f ? 1.5f : SeadWorking(enc) ? 0.02f : 0.15f; continue; }
                        if ((sam.pos - u.transform.position).sqrMagnitude < sam.reach * sam.reach && reach < sam.reach + 1500f)
                            umbrella *= SeadWorking(enc) ? 0.02f : 0.15f;
                    }
                }
                // Opportunity falls with range inside the weapon's reach; out of reach, still worth flying to.
                float score = Mathf.Max(ot.opportunity, 0.05f) * weight * umbrella;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestOpp = ot.opportunity;
                    bestUnit = u;
                    bestStation = st;
                }
            }
        }
        if (bestUnit == null)
        {
            if (!vital) return false;
            result = new CombatAI.TargetSearchResults(null, null, 0f, stock.outOfAmmo, false); // on to the objective, never after an aircraft
            return true;
        }
        result = new CombatAI.TargetSearchResults(bestUnit, bestStation, Mathf.Max(bestOpp, 0.05f), stock.outOfAmmo, false);
        PickedAt[a] = Time.time;
        if (!LastTarget.TryGetValue(a, out var last) || last != bestUnit)
        {
            LastTarget[a] = bestUnit;
            Plugin.Log.LogInfo($"{a.unitName} ({Roles.Describe(role)}): target {bestUnit.unitName}, " +
                               $"{(bestUnit.GlobalPosition() - a.GlobalPosition()).magnitude / 1000f:0.0} km, with {bestStation.WeaponInfo.weaponName}" +
                               $"{(bestUnit.HasRadarEmission() ? ", radar on" : "")}{(IsAirDefence(bestUnit) ? ", air defence" : "")}.");
        }
        return true;
    }

    // ---- SAM umbrellas ----------------------------------------------------------------------------------

    /// <summary>The hunted side's air defences our side knows about, with a radar on and a reach of 6 km or more.</summary>
    internal static List<(Unit unit, Vector3 pos, float reach)> Umbrellas(Aircraft a)
    {
        var list = new List<(Unit, Vector3, float)>();
        var hq = a?.NetworkHQ;
        if (hq == null) return list;
        foreach (var kv in hq.trackingDatabase)
        {
            if (!kv.Value.TryGetUnit(out var u) || u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq) continue;
            if (!IsAirDefence(u) || !u.HasRadarEmission()) continue;
            float reach = u.GetMaxRange();
            if (reach >= 6000f) list.Add((u, u.transform.position, reach));
        }
        return list;
    }

    /// <summary>
    /// Under (or within 10 km of) a radar SAM whose reach the attacker's ground weapons cannot match: come in
    /// nap-of-the-earth, below its radar and behind the ground (close air support 120 m, strikers and radar
    /// hunters 180 m; tier 1 at 220 m: lower flew jets into hills at 700-1,100 km/h). Returns the height to hold.
    /// </summary>
    internal static bool TryGetLowIngress(Aircraft a, out float height)
    {
        height = 0f;
        var enc = Encounters.EncounterOf(a);
        if (enc == null || enc.Ended || enc.Mission == AceMission.Hunt || !Plugin.GroundAttack.Value) return false;
        var role = Roles.Of(a);
        if (!Roles.IsAttacker(role) || Encounters.IsEgressing(a) || Convoy.IsVital(a)) return false; // (a convoy's aircraft stays high)
        float reach = 0f;
        if (a.weaponStations != null)
            foreach (var s in a.weaponStations)
                if (s?.WeaponInfo != null && s.Ammo > 0 && !s.Cargo && !s.WeaponInfo.gun && Roles.Serves(s.WeaponInfo, role))
                    reach = Mathf.Max(reach, s.WeaponInfo.targetRequirements.maxRange);
        Vector3 here = a.transform.position;
        bool exposed = Umbrellas(a).Any(s => s.reach > reach + 1500f && (s.pos - here).sqrMagnitude < (s.reach + 10000f) * (s.reach + 10000f));
        if (!exposed) return false;
        int tier = Encounters.TryGetAce(a, out int t, out _) ? t : 1;
        height = tier <= 1 ? 220f : role == AceRole.Cas ? 120f : 180f;
        if (WentLow.Add(a)) Encounters.Taunt(a, "lowIngress");
        return true;
    }

    /// <summary>A radar hunter of the flight is still flying with anti-radiation weapons left.</summary>
    private static bool SeadWorking(ActiveEncounter enc) =>
        enc.Members.Any(m => m.Alive && m.Aircraft != null && !m.Aircraft.disabled && m.Role == AceRole.Sead && AttackWeaponsLeft(m.Aircraft, AceRole.Sead));

    private static readonly Dictionary<Aircraft, float> HoldSince = new();
    private static readonly HashSet<Aircraft> WentLow = new(); // said its "going low" line already
    private static readonly Dictionary<Aircraft, Unit> EscortThreat = new();

    /// <summary>An escort turning on a new threat to its attackers calls it (once per threat).</summary>
    internal static void NoteEscortThreat(Aircraft escort, Unit threat)
    {
        if (escort == null) return;
        if (threat == null) { EscortThreat.Remove(escort); return; }
        if (EscortThreat.TryGetValue(escort, out var was) && was == threat) return;
        EscortThreat[escort] = threat;
        Encounters.Taunt(escort, "escort");
    }

    /// <summary>
    /// Attackers whose target sits under a SAM their weapons cannot outrange, while a radar hunter of theirs is
    /// still at work: hold 6 km outside its reach, circling, for up to two minutes, then go in anyway.
    /// </summary>
    internal static bool TryGetHold(Aircraft a, out GlobalPosition destination, out float throttle)
    {
        destination = default;
        throttle = 0.85f;
        var enc = Encounters.EncounterOf(a);
        var role = Roles.Of(a);
        if (enc == null || enc.Ended || role is not (AceRole.Cas or AceRole.Strike) || !SeadWorking(enc)) { HoldSince.Remove(a); return false; }
        if (!LastTarget.TryGetValue(a, out var target) || target == null || target.disabled) return false;
        float reach = 0f;
        if (a.weaponStations != null)
            foreach (var s in a.weaponStations)
                if (s?.WeaponInfo != null && s.Ammo > 0 && !s.Cargo && Roles.Serves(s.WeaponInfo, role))
                    reach = Mathf.Max(reach, s.WeaponInfo.targetRequirements.maxRange);
        var cover = Umbrellas(a).Where(s => s.reach > reach + 1500f && (s.pos - target.transform.position).sqrMagnitude < s.reach * s.reach)
            .OrderByDescending(s => s.reach).FirstOrDefault();
        if (cover.unit == null) { HoldSince.Remove(a); return false; }
        float now = Time.time;
        if (!HoldSince.TryGetValue(a, out float since))
        {
            HoldSince[a] = since = now;
            Plugin.Log.LogInfo($"{a.unitName} ({Roles.Describe(role)}): holding outside {cover.unit.unitName}'s reach ({cover.reach / 1000f:0} km) for the radar hunters.");
            Encounters.Taunt(a, "hold");
        }
        if (now - since > 120f) return false;
        Vector3 from = a.transform.position - cover.pos;
        from.y = 0f;
        if (from.sqrMagnitude < 1f) from = Vector3.forward;
        float ring = cover.reach + 6000f;
        // Circle the ring: aim 30 deg further round it, at the hold height.
        Vector3 round = Quaternion.AngleAxis(30f, Vector3.up) * from.normalized * ring;
        float ground = TerrainTactics.GroundY(a.transform.position);
        if (float.IsNaN(ground)) ground = Datum.LocalSeaY;
        Vector3 p = cover.pos + round;
        p.y = Mathf.Max(ground + (role == AceRole.Cas ? 1200f : 3000f), a.transform.position.y - 200f);
        destination = p.ToGlobalPosition();
        return true;
    }

    private static readonly Dictionary<Aircraft, Unit> LastTarget = new();
    private static readonly Dictionary<Aircraft, float> PickedAt = new();

    /// <summary>The attacker has something to attack: picked in the last few seconds, and still standing.</summary>
    internal static bool HasTarget(Aircraft a) =>
        a != null && PickedAt.TryGetValue(a, out float at) && Time.time - at < 12f && LastTarget.TryGetValue(a, out var t) && t != null && !t.disabled;

    /// <summary>What the flight's attackers are going for right now (KillWatch).</summary>
    internal static IEnumerable<Unit> Targets(ActiveEncounter enc) =>
        enc.Members.Where(m => m.Aircraft != null && LastTarget.ContainsKey(m.Aircraft)).Select(m => LastTarget[m.Aircraft]);

    private static readonly Dictionary<Unit, (float time, bool contact)> ContactCache = new();

    internal static void Reset()
    {
        LastTarget.Clear();
        PickedAt.Clear();
        ContactCache.Clear();
        StandOffAmmo.Clear();
        Cranks.Clear();
        HoldSince.Clear();
        WentLow.Clear();
        EscortThreat.Clear();
    }

    /// <summary>A unit with one of our own side's ground units within 4 km (cached a few seconds).</summary>
    private static bool InContact(Unit u, FactionHQ ours)
    {
        if (ours == null) return false;
        float now = Time.time;
        if (ContactCache.TryGetValue(u, out var c) && now - c.time < 5f) return c.contact;
        bool contact = false;
        Vector3 p = u.transform.position;
        foreach (var o in UnitRegistry.allUnits)
        {
            if (o == null || o.disabled || o.NetworkHQ != ours || !(o is GroundVehicle or Ship)) continue;
            if ((o.transform.position - p).sqrMagnitude < 4000f * 4000f) { contact = true; break; }
        }
        ContactCache[u] = (now, contact);
        return contact;
    }

    // ---- escorts --------------------------------------------------------------------------------------

    /// <summary>The attackers of the flight still flying.</summary>
    internal static IEnumerable<Aircraft> Attackers(ActiveEncounter enc) =>
        enc == null ? Enumerable.Empty<Aircraft>() :
        enc.Members.Where(m => m.Alive && m.Aircraft != null && !m.Aircraft.disabled && Roles.IsAttacker(m.Role)).Select(m => m.Aircraft);

    /// <summary>The hunted side's aircraft nearest an attacker, within 15 km of one: what the escorts turn on.</summary>
    internal static Aircraft ThreatToAttackers(ActiveEncounter enc)
    {
        var attackers = Attackers(enc).ToList();
        if (attackers.Count == 0 || enc.TargetHQ == null) return null;
        Aircraft best = null;
        float bestD = EscortGuard;
        foreach (var h in Encounters.SideAircraft(enc.TargetHQ))
        {
            if (h == null || h.disabled) continue;
            foreach (var at in attackers)
            {
                float d = (h.GlobalPosition() - at.GlobalPosition()).magnitude;
                if (d < bestD) { bestD = d; best = h; }
            }
        }
        return best;
    }

    /// <summary>Where an escort with nothing to engage flies: 1.5 km behind and 800 m above the lead attacker.</summary>
    internal static bool TryGetEscortDestination(Aircraft a, out GlobalPosition destination, out float throttle)
    {
        destination = default;
        throttle = 1f;
        var enc = Encounters.EncounterOf(a);
        if (enc == null || enc.Ended || Roles.Of(a) != AceRole.Escort || enc.Mission == AceMission.Hunt) return false;
        if (ThreatToAttackers(enc) != null) return false;
        var lead = Attackers(enc).OrderBy(x => (x.GlobalPosition() - enc.MissionPoint).magnitude).FirstOrDefault();
        if (lead == null) return false;
        Vector3 fwd = lead.rb != null && lead.rb.velocity.sqrMagnitude > 100f ? lead.rb.velocity : lead.transform.forward;
        fwd.y = 0f;
        fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward;
        GlobalPosition slot = lead.GlobalPosition() - fwd * 1500f + Vector3.up * 800f;
        // Aim a little ahead of the slot so the escort flies along with them instead of circling it.
        destination = slot + fwd * 2000f;
        float behind = Vector3.Dot(slot - a.GlobalPosition(), fwd);
        throttle = Mathf.Clamp(0.75f + behind / 3000f, 0.5f, 1f);
        return true;
    }

    /// <summary>
    /// An attacker with nothing to shoot at yet flies to the target area: radar hunters and strikers high (at least
    /// 3,000 m above the ground, where their stand-off weapons reach furthest), close air support lower (1,200 m).
    /// </summary>
    internal static bool TryGetIngress(Aircraft a, Unit current, out GlobalPosition destination, out float throttle)
    {
        destination = default;
        throttle = 1f;
        var enc = Encounters.EncounterOf(a);
        if (enc == null || enc.Ended || enc.Mission == AceMission.Hunt) return false;
        var role = Roles.Of(a);
        if (!Roles.IsAttacker(role) || current != null && !current.disabled) return false;
        if (Encounters.IsEgressing(a) || !AttackWeaponsLeft(a, role)) return false;
        Vector3 to = enc.MissionPoint - a.GlobalPosition();
        to.y = 0f;
        if (to.magnitude < 3000f) return false; // over the area: the game's own search takes it from here
        float ground = Mathf.Max(Datum.LocalSeaY, TerrainTactics.GroundY(a.transform.position) is var g && !float.IsNaN(g) ? g : Datum.LocalSeaY);
        float height = role == AceRole.Cas ? 1200f : 3000f;
        var here = a.transform.position;
        float y = Mathf.Max(ground + height, role == AceRole.Cas ? here.y - 300f : here.y);
        destination = new Vector3(here.x, y, here.z).ToGlobalPosition() + to.normalized * 5000f;
        throttle = a.GetAircraftParameters()?.cruiseThrottle ?? 0.9f;
        return true;
    }

    // ---- after the shot ----------------------------------------------------------------------------------

    private static readonly Dictionary<Aircraft, int> StandOffAmmo = new();
    private static readonly Dictionary<Aircraft, (float until, Vector3 dir, float floor)> Cranks = new();

    /// <summary>Rounds of stand-off weapons (15 km or more) for the role still on the jet.</summary>
    private static int StandOffLeft(Aircraft a, AceRole role)
    {
        int n = 0;
        if (a.weaponStations == null) return 0;
        foreach (var s in a.weaponStations)
        {
            var info = s?.WeaponInfo;
            if (info == null || s.Cargo || info.gun || info.nuclear || !Roles.Serves(info, role)) continue;
            if (info.targetRequirements.maxRange >= 15000f) n += s.Ammo;
        }
        return n;
    }

    /// <summary>
    /// Watches radar hunters and strikers for stand-off launches. After one, the ace turns 70 deg off the line to
    /// the target and drops toward the ground (radar hunters to 300 m, strikers to 1,000 m) for 6 s (tier 1) to 10 s,
    /// out of the reply's reach, then the game's attack logic brings it back for the next shot.
    /// </summary>
    internal static void Tick()
    {
        foreach (var enc in Encounters.Live.ToList())
            if (enc.Mission != AceMission.Hunt) TickFlight(enc);
    }

    private static void TickFlight(ActiveEncounter enc)
    {
        FollowFleet(enc);
        float now = Time.time;
        foreach (var m in enc.Members)
        {
            var a = m.Aircraft;
            if (!m.Alive || a == null || a.disabled || m.Role is not (AceRole.Sead or AceRole.Strike)) continue;
            int left = StandOffLeft(a, m.Role);
            if (StandOffAmmo.TryGetValue(a, out int before) && left < before && Plugin.GroundAttack.Value)
            {
                Unit target = LastTarget.TryGetValue(a, out var t) ? t : null;
                Vector3 toTarget = target != null && !target.disabled ? target.transform.position - a.transform.position : a.transform.forward;
                toTarget.y = 0f;
                if (toTarget.sqrMagnitude < 1f) toTarget = Vector3.forward;
                float side = Vector3.Dot(a.transform.right, toTarget) > 0f ? -1f : 1f; // turn the way that is shorter away
                Vector3 dir = Quaternion.AngleAxis(70f * side, Vector3.up) * toTarget.normalized;
                int tier = Encounters.TryGetAce(a, out int tr, out _) ? tr : 1;
                Cranks[a] = (now + (tier >= 2 ? 10f : 6f), dir, m.Role == AceRole.Sead ? 300f : 1000f);
                Plugin.Log.LogInfo($"{a.unitName} ({Roles.Describe(m.Role)}): shot away{(target != null ? $" at {target.unitName}" : "")}; turning off and going low.");
                Encounters.Taunt(a, m.Role == AceRole.Sead ? "magnum" : "rifle");
            }
            StandOffAmmo[a] = left;
        }
    }

    internal static bool TryGetCrank(Aircraft a, out GlobalPosition destination, out float throttle)
    {
        destination = default;
        throttle = 1f;
        if (a == null || !Cranks.TryGetValue(a, out var c)) return false;
        if (Time.time > c.until || a.disabled) { Cranks.Remove(a); return false; }
        float ground = TerrainTactics.GroundY(a.transform.position);
        if (float.IsNaN(ground)) ground = Datum.LocalSeaY;
        Vector3 here = a.transform.position;
        float y = Mathf.Max(ground + c.floor, here.y - 600f);
        destination = new Vector3(here.x, y, here.z).ToGlobalPosition() + c.dir * 4000f;
        return true;
    }

    /// <summary>Weapons left for the role: an attacker with none of its ground weapons left is done.</summary>
    internal static bool AttackWeaponsLeft(Aircraft a, AceRole role)
    {
        if (a.weaponStations == null) return false;
        foreach (var s in a.weaponStations)
        {
            var info = s?.WeaponInfo;
            if (info == null || s.Cargo || s.Ammo <= 0 || info.nuclear || info.energy) continue;
            if (info.gun && role == AceRole.Cas && s.Ammo > s.FullAmmo * 0.1f && info.effectiveness.antiSurface >= 0.2f) return true;
            if (!info.gun && Roles.Serves(info, role)) return true;
        }
        return false;
    }
}
