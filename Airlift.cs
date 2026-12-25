using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// A vital aircraft (Convoy) with vehicles in its hold ("delivery" on its package).
///
/// - "parachute": it comes down from its cruise near the objective, drops them in a line from low level, and goes home.
/// - "landing": it lands on open ground (Strips) near the objective, braking rockets firing, rolls on slowly while they
///   drive off the ramp one at a time, and takes off again with its other rockets.
///
/// The vehicles are the aces' side's own from then on: the game's own orders drive them at the nearest enemy, except
/// those that work from where they stand ("hold" on the package). Shot down before it is away, the squadron is beaten.
/// The flying is <see cref="AirliftPilot"/>; the rest of the way it is flown like any other vital aircraft.
/// </summary>
internal static class Airlift
{
    private const float LeaveAt = 5000f;    // m from the edge of the map: away
    private const float DropHeight = 300f;  // m above the highest ground along the drop
    internal const float DropRun = 3600f;   // m

    internal sealed class State
    {
        public PackageDef Package;
        public WeaponStation Cargo;
        public Strip Line;         // where it lands, or the line it drops along (Start: the first drop)
        public float Height;       // of the drop, above the sea
        public AirliftPilot Pilot;
        public readonly List<(Unit unit, float at)> Out = new();
        public Vector3 Exit;
        public bool Leaving, Arrived, Away;
        public int Full;
        public float NextLook, NextWay, Steep;
        public Vector3 Way; // home, round the high ground
    }

    private static readonly Dictionary<ActiveEncounter, State> States = new();

    internal static void Reset() => States.Clear();

    internal static State Of(ActiveEncounter enc)
    {
        if (enc == null) return null;
        if (States.TryGetValue(enc, out var s)) return s;
        if (Convoy.VitalOf(enc)?.Package is not { } package || string.IsNullOrWhiteSpace(package.Delivery)) return null;
        var a = Convoy.VitalAircraft(enc);
        if (a?.weaponStations == null || a.weaponStations.Count == 0) return null;
        var cargo = a.weaponStations.FirstOrDefault(w => w is { Cargo: true, Ammo: > 0 });
        if (cargo == null) { Plugin.Log.LogWarning($"{enc.SquadronName}: {a.unitName} came without its cargo."); States[enc] = null; return null; }
        s = States[enc] = new State { Package = package, Cargo = cargo, Full = cargo.Ammo, NextLook = Time.time + 3f };
        Plugin.Log.LogInfo($"{enc.SquadronName}: {a.unitName} carries {s.Full} units to deliver by {package.Delivery}, {a.GetMass() / 1000f:0} t in all.");
        return s;
    }

    /// <summary>This aircraft is delivering something, or on its way home from it.</summary>
    internal static bool Is(Aircraft a) => a != null && Encounters.EncounterOf(a) is { Ended: false } enc && Convoy.VitalAircraft(enc) == a && Of(enc) != null;

    /// <summary>Its own pilot has the controls: nothing else of ours may touch them.</summary>
    internal static bool Flying(Aircraft a) => States.Count > 0 && a != null && a.pilots is { Length: > 0 } && a.pilots[0]?.currentState is AirliftPilot;

    /// <summary>On its landing ground, or just off it.</summary>
    internal static bool OnField(Aircraft a) => Flying(a) && ((AirliftPilot)a.pilots[0].currentState).OnField;

    /// <summary>Too slow (or not flying at all) for its escort to keep a post beside it: they circle over it.</summary>
    internal static bool Slow(Aircraft a) => a != null && a.speed < 140f && Flying(a);

    internal static bool Done(ActiveEncounter enc) => enc != null && States.TryGetValue(enc, out var s) && s is { Away: true };

    /// <summary>Where it is going until its own pilot takes over, and the way home.</summary>
    internal static bool TryGetCourse(ActiveEncounter enc, Aircraft a, out Vector3 to, out bool leaving)
    {
        to = default;
        leaving = false;
        if (Of(enc) is not { } s) return false;
        leaving = s.Leaving;
        if (s.Leaving) { to = s.Exit * 10000f; return true; }
        if (s.Line == null) return false;
        to = s.Line.Start - a.GlobalPosition();
        return true;
    }

    internal static void Tick(ActiveEncounter enc, Aircraft a)
    {
        var s = Of(enc);
        if (s == null) return;
        float now = Time.time;
        if (s.Package.Hold)
            foreach (var (unit, at) in s.Out)
                if (now - at > 9f && unit is GroundVehicle { disabled: false } v && !v.GetHoldPosition()) v.SetHoldPosition(true);
        if (s.Leaving)
        {
            if (!s.Away && Encounters.NearMapEdge(a, LeaveAt)) s.Away = true;
            return;
        }
        if (IntroGate.HoldingFor(a) || a.pilots == null || a.pilots.Length == 0 || a.pilots[0] == null) return;
        if (s.Line == null)
        {
            if (now < s.NextLook) return;
            s.NextLook = now + 5f;
            if (!Choose(enc, a, s)) { Plugin.Log.LogWarning($"{enc.SquadronName}: nowhere to deliver to; going home."); Leave(enc, a, s); return; }
        }
        Vector3 left = s.Line.Start - a.GlobalPosition();
        left.y = 0f;
        if (!s.Arrived && left.magnitude < 15000f)
        {
            s.Arrived = true;
            Chatter.Say(enc, "vitalArrived", Convoy.VitalOf(enc), 0.3f);
        }
        // From here on the way down fits.
        if (s.Pilot == null && a.pilots[0].currentState is AIPilotCombatModes && left.magnitude < 14000f + Mathf.Max(0f, a.GlobalPosition().y - s.Line.Start.y) * 7f)
        {
            s.Pilot = new AirliftPilot(enc, s);
            s.Pilot.Initialize(a.pilots[0]);
            a.pilots[0].SwitchState(s.Pilot);
        }
    }

    // ---- high ground ---------------------------------------------------------------------------------------

    private static readonly int[] StraightOn = { 0 };
    private static readonly int[] WaysOut = { 0, -12, 12, -25, 25, -40, 40, -60, 60, -85, 85 };

    /// <summary>The way it wants where the ground allows it, else round the high ground: the one that asks for the least climb (a gradient).</summary>
    internal static Vector3 WayRound(Aircraft a, Vector3 ahead, Vector3 want, Vector3 last, bool straight, out float steep)
    {
        float best = float.MaxValue;
        Vector3 way = want;
        steep = 0f;
        foreach (int turn in straight ? StraightOn : WaysOut)
        {
            Vector3 dir = Quaternion.Euler(0f, turn, 0f) * want;
            float s = Steepness(a, ahead, dir);
            float cost = Mathf.Max(s, 0.035f) + Mathf.Abs(turn) * 0.0004f + (last != Vector3.zero ? Vector3.Angle(dir, last) * 0.0002f : 0f); // no swinging to and fro
            if (cost < best) { best = cost; way = dir; steep = s; }
            if (turn == 0 && s <= 0.035f) break;
        }
        return way;
    }

    /// <summary>The gradient that clears the ground over the next kilometres, turning from one way to the other as tightly as it can this slowly.</summary>
    private static float Steepness(Aircraft a, Vector3 from, Vector3 to)
    {
        const float step = 150f;
        float bend = 5f / Mathf.Max(a.speed * a.speed, 3600f) * step; // rad a step, at a bank of 27 degrees
        GlobalPosition here = a.GlobalPosition(), p = here;
        Vector3 dir = from;
        float steep = 0f, reach = Mathf.Max(6000f, a.speed * 60f);
        for (float d = step; d <= reach; d += step)
        {
            dir = Vector3.RotateTowards(dir, to, bend, 0f);
            p += dir * step;
            Vector3 side = Vector3.Cross(Vector3.up, dir) * (25f + d * 0.02f);
            float g = Mathf.Max(High(p), High(p + side), High(p - side));
            steep = Mathf.Max(steep, (g + Mathf.Min(15f + d * 0.04f, 120f) - here.y) / d);
        }
        return steep;
    }

    internal static float High(GlobalPosition p) => Strips.Ground(p) is var g && float.IsNaN(g) ? 0f : g;

    /// <summary>On its way home, flown by the ordinary AI on our course.</summary>
    internal static bool GoingHome(Aircraft a) => States.Count > 0 && a != null && Encounters.EncounterOf(a) is { Ended: false } enc && States.TryGetValue(enc, out var s) && s is { Leaving: true } && Convoy.VitalAircraft(enc) == a && !Flying(a);

    /// <summary>The way home: to the edge of the map, climbing as it gathers speed, over or round what is in the way.</summary>
    internal static GlobalPosition Home(ActiveEncounter enc, Aircraft a, float cruise)
    {
        var s = Of(enc);
        Vector3 ahead = a.rb.velocity;
        ahead.y = 0f;
        ahead = ahead.sqrMagnitude > 1f ? ahead.normalized : s.Exit;
        if (Time.time >= s.NextWay || s.Way == Vector3.zero) { s.NextWay = Time.time + 0.8f; s.Way = WayRound(a, ahead, s.Exit, s.Way, false, out s.Steep); }
        float fast = Mathf.InverseLerp(100f, 165f, a.speed);
        float climb = Mathf.Max(Mathf.Lerp(0.025f, 0.1f, fast), Mathf.Min(s.Steep + 0.015f, Mathf.Lerp(0.08f, 0.2f, fast)));
        return a.GlobalPosition() + s.Way * 8000f + Vector3.up * Mathf.Clamp(cruise - a.transform.position.y, -400f, 8000f * climb);
    }

    /// <summary>Empty, or not able to deliver: the way out.</summary>
    internal static void Leave(ActiveEncounter enc, Aircraft a, State s)
    {
        if (s.Leaving) return;
        s.Leaving = true;
        s.Exit = Encounters.ExitDirection(a, Encounters.TargetOf(a));
        Plugin.Log.LogInfo($"{enc.SquadronName}: {a.unitName} turns for home, {s.Out.Count} of {s.Full} delivered.");
        Chatter.Say(enc, "vitalLeaving", Convoy.VitalOf(enc), 1f);
    }

    private static bool Choose(ActiveEncounter enc, Aircraft a, State s)
    {
        float min = s.Package.Near * 1000f, max = s.Package.Far * 1000f;
        if (s.Package.Lands)
        {
            s.Line = Strips.Best(enc.MissionPoint, a.GlobalPosition(), min, max, enc.TargetHQ, enc.EnemyHQ)
                     ?? Strips.Best(enc.MissionPoint, a.GlobalPosition(), 3000f, float.MaxValue, enc.TargetHQ, enc.EnemyHQ); // (no base to go by, or not the one expected)
        }
        else ChooseDrop(enc, a, s, min, max);
        if (s.Line == null) return false;
        Plugin.Log.LogInfo($"{enc.SquadronName}: {(s.Package.Lands ? "landing" : "dropping")} at {s.Line.Start.AsVector3():0}, heading {Quaternion.LookRotation(s.Line.Direction).eulerAngles.y:0}{(s.Package.Lands ? $", way out {s.Line.WayOut:P0}" : "")}, " +
                           $"{(s.Line.Start - enc.MissionPoint).magnitude / 1000f:0.0} km from {enc.MissionName}, {(s.Line.Start - a.GlobalPosition()).magnitude / 1000f:0.0} km to go.");
        return true;
    }

    /// <summary>A line over dry, fairly level ground on this side of the objective, flown across the way in or straight along it.</summary>
    private static void ChooseDrop(ActiveEncounter enc, Aircraft a, State s, float min, float max)
    {
        Vector3 back = a.GlobalPosition() - enc.MissionPoint;
        back.y = 0f;
        back = back.sqrMagnitude > 1f ? back.normalized : Vector3.forward;
        var threats = Threats(enc.TargetHQ);
        float best = float.MaxValue;
        for (float d = min; d <= max; d += 1000f)
            for (int side = -90; side <= 90; side += 15)
            {
                GlobalPosition mid = enc.MissionPoint + Quaternion.Euler(0f, side, 0f) * back * d;
                foreach (int turn in new[] { 0, -40, 40, -80, 80 })
                {
                    Vector3 way = mid - a.GlobalPosition();
                    way.y = 0f;
                    Vector3 dir = Quaternion.Euler(0f, turn, 0f) * way.normalized;
                    float low = float.MaxValue, high = float.MinValue, last = float.NaN, steep = 0f;
                    for (float x = -DropRun * 0.5f; x <= DropRun * 0.5f + 1200f; x += 200f)
                    {
                        float g = Strips.Ground(mid + dir * x);
                        if (float.IsNaN(g)) { low = float.NaN; break; }
                        low = Mathf.Min(low, g);
                        high = Mathf.Max(high, g);
                        if (!float.IsNaN(last)) steep = Mathf.Max(steep, Mathf.Abs(g - last) / 200f);
                        last = g;
                    }
                    if (float.IsNaN(low) || steep > 0.3f || high - low > 350f) continue;
                    float before = 0f; // hills on the last leg to it, above the height it is flown at
                    for (float x = 400f; x <= 6000f; x += 400f)
                    {
                        float g = Strips.Ground(mid - dir * (DropRun * 0.5f + x));
                        if (!float.IsNaN(g)) before = Mathf.Max(before, g + 200f - (high + DropHeight));
                    }
                    if (before > 500f) continue;
                    float score = d * 0.5f + before * (Strips.Worst ? -200f : 20f) + Mathf.Abs(turn) * 20f + Mathf.Abs(side) * 20f + steep * 20000f + (high - low) * 10f + Danger(threats, mid);
                    if (score >= best) continue;
                    best = score;
                    GlobalPosition start = mid - dir * (DropRun * 0.5f);
                    s.Line = new Strip { Start = new GlobalPosition(start.x, high, start.z), Direction = dir, Length = DropRun };
                    s.Height = high + DropHeight;
                }
            }
    }

    /// <summary>What stands on the ground and shoots at aircraft, or is simply in the way.</summary>
    internal static List<(GlobalPosition at, float reach)> Threats(FactionHQ side)
    {
        var list = new List<(GlobalPosition, float)>();
        foreach (var u in UnitRegistry.allUnits)
            if (u != null && !u.disabled && u.NetworkHQ == side && u is GroundVehicle or Ship)
                list.Add((u.GlobalPosition(), GroundWar.IsAirDefence(u) ? Mathf.Clamp(u.GetMaxRange(), 4000f, 20000f) : 3000f));
        return list;
    }

    internal static float Danger(List<(GlobalPosition at, float reach)> threats, GlobalPosition p)
    {
        float sum = 0f;
        foreach (var (at, reach) in threats)
        {
            float d = (at - p).magnitude;
            if (d < reach) sum += 4000f + 8000f * (1f - d / reach);
        }
        return Mathf.Min(sum, 60000f);
    }

    /// <summary>For the record-mode log.</summary>
    internal static string Describe(ActiveEncounter enc) => enc == null || !States.TryGetValue(enc, out var s) || s == null ? "" :
        $"; {(s.Leaving ? "leaving" : s.Pilot != null ? s.Pilot.Describe() : s.Line == null ? "no place chosen" : $"{(s.Line.Start - (Convoy.VitalAircraft(enc)?.GlobalPosition() ?? s.Line.Start)).magnitude / 1000f:0.0} km to its place")}, " +
        $"aboard {s.Cargo.Ammo}/{s.Full}, out {s.Out.Count(o => o.unit != null && !o.unit.disabled)}/{s.Out.Count}";

    internal static IEnumerable<Unit> Delivered(ActiveEncounter enc) => enc != null && States.TryGetValue(enc, out var s) && s != null ? s.Out.Select(o => o.unit) : Enumerable.Empty<Unit>();

    internal static void Apply(Harmony harmony) =>
        Patches.Patch(harmony, "units set down by a transport",
            AccessTools.Method(typeof(Spawner), nameof(Spawner.SpawnUnit)), postfix: nameof(SpawnUnitPostfix), owner: typeof(Airlift));

    private static void SpawnUnitPostfix(Unit __result, Unit owner)
    {
        if (States.Count == 0 || __result == null || owner is not Aircraft a || __result is Missile) return;
        foreach (var s in States.Values)
            if (s?.Pilot != null && s.Pilot.Flies(a))
            {
                s.Out.Add((__result, Time.time));
                Plugin.Log.LogInfo($"{a.unitName}: {__result.definition?.unitName} out at {a.radarAlt:0} m, {a.speed:0} m/s; {s.Cargo.Ammo} left aboard.");
                return;
            }
    }
}

/// <summary>Flies the delivery itself, from the way down until it is on its way up again; the stock AI has nothing for open ground.</summary>
internal sealed class AirliftPilot : PilotBaseState
{
    private enum Phase { Inbound, Final, Run, Roll, Unload, Takeoff, Climb }

    private const float Glide = 0.06f;       // the game's own approach
    private const float LandFinal = 8500f;   // m from touching down where the final approach begins
    private const float DropFinal = 5000f;
    private const float Touchdown = 120f;    // m past the start of the strip
    private const float DropSpeed = 108f;    // m/s
    private const float Turn = 3000f;        // m: radius of its last turn
    private const float WalkingPace = 3f;    // m/s while the ramp is down

    private readonly ActiveEncounter _enc;
    private readonly Airlift.State _s;
    private Phase _phase;
    private float _since, _stuck, _nextFire, _nextSlow, _touchdownTime = 30f, _flare, _landingSpeed, _lastMissile;
    private int _tries, _rockets;
    private Vector3 _correction;
    private AircraftParameters _parameters;
    private ControlsFilter _filter;
    private GlobalPosition? _touch;
    private float _side;

    internal AirliftPilot(ActiveEncounter enc, Airlift.State s) { _enc = enc; _s = s; }

    internal bool OnField => _phase is Phase.Roll or Phase.Unload or Phase.Takeoff || _phase is Phase.Final && aircraft.radarAlt < 10f || _phase is Phase.Climb && aircraft.radarAlt < 30f;

    internal bool Flies(Aircraft a) => a == aircraft;

    internal string Describe() => $"{_phase} {Time.time - _since:0}s (try {_tries + 1}), {aircraft.radarAlt:0} m up, {aircraft.speed:0} m/s, along {Along():0}, across {Across():0}, gear {aircraft.gearState}, " +
                                  $"thr {controlInputs.throttle:0.0} axis {controlInputs.customAxis1:0.0} brake {controlInputs.brake:0.0}{(_phase == Phase.Climb ? $" ground ahead {_steep:P0}" : "")}, lost parts {aircraft.partDamageTracker.GetDetachedRatio():P0}, weakest part {aircraft.partLookup.Where(p => p != null).Min(p => p.hitPoints):0} hp";

    public override void EnterState(Pilot p)
    {
        pilot = p;
        stateDisplayName = "Delivering";
        _parameters = aircraft.GetAircraftParameters();
        _filter = aircraft.GetControlsFilter();
        aircraft.SetFlightAssist(true);
        Go(Phase.Inbound);
    }

    public override void LeaveState()
    {
        controlInputs.customAxis1 = 1f;
        controlInputs.brake = 0f;
        if (aircraft != null && !aircraft.disabled && aircraft.countermeasureTrigger) aircraft.Countermeasures(false, aircraft.countermeasureManager.activeIndex);
    }

    public override void UpdateState(Pilot p) { }

    private void Go(Phase phase)
    {
        _phase = phase;
        _since = Time.time;
        Plugin.Log.LogInfo($"{aircraft.unitName}: {phase}, {aircraft.radarAlt:0} m up, {aircraft.speed:0} m/s, {Along():0} m along, {Across():0} m off the line.");
    }

    private Strip Line => _s.Line;
    private bool Lands => _s.Package.Lands;
    private Vector3 Dir => Line.Direction;
    private Vector3 Right => Vector3.Cross(Vector3.up, Dir);
    private float Along() => Vector3.Dot(aircraft.GlobalPosition() - Line.Start, Dir);
    private float Across() => Vector3.Dot(aircraft.GlobalPosition() - Line.Start, Right);
    private static Vector3 Level(Vector3 v) => new(v.x, 0f, v.z);

    private float Airspeed()
    {
        Vector3 wind = NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.GetWind(aircraft.GlobalPosition()) : Vector3.zero;
        return Vector3.Dot(aircraft.transform.forward, aircraft.rb.velocity - wind);
    }

    private void HoldSpeed(float want)
    {
        float over = Airspeed() - want;
        controlInputs.throttle = Mathf.Clamp01(0.5f - over * 0.1f);
        controlInputs.customAxis1 = 1f;
        controlInputs.brake = 0f;
        if (over > 10f && _filter.ReverseThrust) { controlInputs.throttle = 1f; controlInputs.customAxis1 = 0f; }
    }

    /// <summary>Flies at a height above the sea toward a place, never steeper than this, and clear of the ground on the way.</summary>
    private void Steer(GlobalPosition to, float height, float clearance, float bank = 60f)
    {
        Vector3 way = Level(to - aircraft.GlobalPosition());
        Vector3 dir = way.sqrMagnitude > 1f ? way.normalized : Level(aircraft.transform.forward).normalized;
        Vector3 ahead = Level(aircraft.rb.velocity).normalized;
        for (float d = 0f; d <= 4000f; d += 500f)
        {
            float g = Strips.Ground(aircraft.GlobalPosition() + ahead * d);
            height = Mathf.Max(height, (float.IsNaN(g) ? 0f : g) + clearance);
        }
        float rise = Mathf.Clamp(height - aircraft.GlobalPosition().y, -850f, 450f);
        GlobalPosition aim = aircraft.GlobalPosition() + dir * 3000f + Vector3.up * rise;
        aircraft.autopilot.AutoAim(aim, aimVelocity: true, ignoreCollisions: false, runwayAlign: false, 0.95f, bank, followTerrain: false, Mathf.Min(clearance * 0.5f, 100f), Vector3.zero);
    }

    public override void FixedUpdateState(Pilot p)
    {
        try
        {
            if (aircraft == null || aircraft.disabled || Line == null) return;
            Guard();
            if (Time.time >= _nextSlow) { _nextSlow = Time.time + 0.5f; Countermeasures(); }
            switch (_phase)
            {
                case Phase.Inbound: Inbound(); break;
                case Phase.Final: if (Lands) Approach(); else DropFinalLeg(); break;
                case Phase.Run: Run(); break;
                case Phase.Roll: Roll(); break;
                case Phase.Unload: Unload(); break;
                case Phase.Takeoff: Takeoff(); break;
                case Phase.Climb: Climb(); break;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("Delivery flying failed: " + ex);
            Finish();
        }
    }

    // ---- the way down ------------------------------------------------------------------------------------

    private float FinalLength => Lands ? LandFinal : DropFinal;
    private float FinalHeight => Lands ? Line.Start.y + LandFinal * Glide : _s.Height;

    /// <summary>
    /// To the gate, where the final approach begins, by way of a wide circle that touches the line there: straight to the edge
    /// of the circle, then round it until it points down the line. Too high, it goes round again and comes down on the way.
    /// </summary>
    private void Inbound()
    {
        GlobalPosition gate = Line.Start - Dir * FinalLength;
        Vector3 heading = Level(aircraft.rb.velocity).normalized;
        float high = aircraft.GlobalPosition().y - FinalHeight;
        if (_side == 0f) _side = Across() < 0f ? -1f : 1f;
        GlobalPosition middle = gate + Right * (_side * Turn);
        Vector3 from = Level(aircraft.GlobalPosition() - middle); // round it clockwise when it lies to the right of the line
        float dist = from.magnitude;
        // A drop is flown over whatever hills there are: there, as low as they let it come is low enough. (It has 5 km to come down the rest.)
        if (high < (Lands ? 350f : Mathf.Clamp(Hills() + 340f - FinalHeight, 350f, 750f)) && Vector3.Angle(heading, Dir) < 30f && Mathf.Abs(Along() + FinalLength) < 2000f && Mathf.Abs(Across()) < 900f)
        {
            Go(Phase.Final);
            return;
        }
        float left; // m still to fly to the gate
        GlobalPosition aim;
        float round = Mathf.Repeat(Vector3.SignedAngle(from, -Right * _side, Vector3.up) * _side, 360f); // degrees of the circle left
        if (dist > Turn * 1.25f)
        {
            float open = Mathf.Acos(Turn / dist) * Mathf.Rad2Deg; // the tangent: from here onto the circle, the right way round
            aim = middle + Quaternion.Euler(0f, open * _side, 0f) * from.normalized * Turn;
            float straight = Level(aim - aircraft.GlobalPosition()).magnitude;
            left = straight + Mathf.Repeat(round - open, 360f) * Mathf.Deg2Rad * Turn;
        }
        else
        {
            aim = middle + Quaternion.Euler(0f, 32f * _side, 0f) * from.normalized * Turn;
            left = round * Mathf.Deg2Rad * Turn;
        }
        HoldSpeed(Mathf.Clamp(140f + left * 0.004f, 155f, 230f));
        // Round once more is no reason to climb again.
        float height = Mathf.Min(FinalHeight + Mathf.Max(0f, left - 5000f) * 0.18f, Mathf.Max(aircraft.GlobalPosition().y, FinalHeight + 100f));
        Steer(aim, height, Mathf.Clamp(left * 0.05f, 220f, Mathf.Clamp(aircraft.radarAlt, 220f, 800f)), 50f);
        if (Time.time - _since > 330f) GiveUp("no way in");
    }

    /// <summary>The highest ground from where it is to 4 km on, along the line.</summary>
    private float Hills()
    {
        float high = 0f;
        for (float d = 0f; d <= 4000f; d += 400f) high = Mathf.Max(high, High(aircraft.GlobalPosition() + Dir * d));
        return high;
    }

    private void GoAround(string why)
    {
        Plugin.Log.LogInfo($"{aircraft.unitName}: going round, {why} ({Along():0} m along, {Across():0} m off, {aircraft.radarAlt:0} m up, {aircraft.speed:0} m/s).");
        aircraft.SetGear(false);
        _correction = Vector3.zero;
        _flare = 0f;
        _side = 0f;
        if (++_tries >= 3) { GiveUp(why); return; }
        Go(Phase.Inbound);
    }

    private void GiveUp(string why)
    {
        Plugin.Log.LogInfo($"{aircraft.unitName}: gives up the delivery: {why}.");
        if (aircraft.radarAlt > 100f && aircraft.speed > 110f) Finish(); else Go(Phase.Climb);
    }

    // ---- by parachute ------------------------------------------------------------------------------------

    private void AlongLine(float height)
    {
        float ahead = Along() + 1800f;
        Steer(Line.Start + Dir * ahead, height, 180f, 35f);
    }

    private void DropFinalLeg()
    {
        HoldSpeed(DropSpeed + Mathf.Clamp(-Along() - 2500f, 0f, 3000f) * 0.012f);
        AlongLine(_s.Height);
        if (Along() < -150f) return;
        if (Mathf.Abs(Across()) > 500f || Mathf.Abs(aircraft.GlobalPosition().y - _s.Height) > 200f) { GoAround("not on the line"); return; }
        Go(Phase.Run);
        Chatter.Say(_enc, "vitalLaunch", Convoy.VitalOf(_enc), 0.3f);
    }

    private void Run()
    {
        HoldSpeed(DropSpeed);
        AlongLine(_s.Height);
        if (_s.Cargo.Ammo <= 0) { if (Time.time >= _nextFire + 3f) Finish(); return; }
        if (Along() > Airlift.DropRun + 900f) { GoAround("out of room with some still aboard"); return; }
        if (aircraft.radarAlt > 150f) FireCargo(1.6f);
    }

    private void FireCargo(float every)
    {
        aircraft.weaponManager.currentWeaponStation = _s.Cargo; // (also what opens the ramp)
        if (Time.time < _nextFire) return;
        int before = _s.Cargo.Ammo;
        foreach (var w in _s.Cargo.Weapons.ToList())
            if (w != null && w.IsAttached() && w.GetAmmoLoaded() > 0) w.Fire(aircraft, null, aircraft.rb.velocity, _s.Cargo, default);
        _nextFire = Time.time + (_s.Cargo.Ammo < before ? every : 0.3f);
    }

    // ---- landing (the game's own approach and flare, on a line that is no runway) ------------------------------

    private void Approach()
    {
        if (_touch == null)
        {
            var at = Line.At(Touchdown);
            float g = Strips.Ground(at); // the ground itself, not the straight line through it
            _touch = float.IsNaN(g) ? at : new GlobalPosition(at.x, g, at.z);
        }
        GlobalPosition touch = _touch.Value;
        float rest = aircraft.definition.spawnOffset.y;
        if (aircraft.gearState == LandingGear.GearState.LockedRetracted) aircraft.SetGear(true);
        _landingSpeed = Mathf.Max(Mathf.Sqrt(aircraft.GetMass() / aircraft.definition.aircraftInfo.maxWeight) * _parameters.landingSpeed, 60f);
        Vector3 slope = (-Dir * Line.Length + Vector3.up * (-Line.Rise + Line.Length * Glide)).normalized;
        GlobalPosition OnSlope(GlobalPosition from) => touch + Vector3.up * rest + Vector3.Project(from - touch, slope);

        Vector3 to = touch - aircraft.GlobalPosition();
        float dist = to.magnitude;
        _touchdownTime = Mathf.Clamp(dist / Mathf.Max(Vector3.Dot(aircraft.rb.velocity, to.normalized), 1f), 0f, 30f);
        Vector3 off = aircraft.GlobalPosition() - OnSlope(aircraft.GlobalPosition());
        if (_touchdownTime < 10f)
            _correction += new Vector3(Mathf.Clamp(off.x, -4f, 4f), Mathf.Clamp(off.y, -1f, 1f), Mathf.Clamp(off.z, -4f, 4f)) * (0.2f * Time.fixedDeltaTime);
        if (aircraft.radarAlt < 0.1f && Along() > -50f) { Go(Phase.Roll); return; }
        float left = Touchdown - Along();
        if (left < 2500f && left > 600f && (Mathf.Abs(Across()) > 25f + left * 0.02f || Mathf.Abs(off.y) > 25f + left * 0.02f)) { GoAround("not lined up"); return; }
        if (Along() > 900f) { GoAround("too far down it"); return; }

        float signed = left > 0f ? dist : -dist;
        GlobalPosition aim = OnSlope(aircraft.GlobalPosition() + aircraft.transform.forward * (200f + Mathf.Max(signed, 0f) * 0.2f)) - _correction;
        float over = Airspeed() - (_landingSpeed + 0.015f * Mathf.Max(signed - 500f, 0f));
        controlInputs.brake = 0f;
        controlInputs.throttle = Mathf.Clamp01(0.5f - over * 0.1f);
        controlInputs.customAxis1 = 1f;
        if (_filter.ReverseThrust && over > 8f) { controlInputs.throttle = Mathf.Clamp01((over - 5f) * 0.1f); controlInputs.customAxis1 = 0f; }
        if (_touchdownTime < 2f)
        {
            float sink = aircraft.rb.velocity.y + 1f;
            _flare = _flare == 0f ? -sink * 4f : _flare + Mathf.Clamp(-sink, -4f, 4f) * Time.fixedDeltaTime;
            controlInputs.throttle = 0f;
            aim += Vector3.up * _flare;
        }
        aircraft.autopilot.AutoAim(aim, aimVelocity: true, ignoreCollisions: true, runwayAlign: _touchdownTime < 5f, 1.01f, 65f, followTerrain: false, 0f, Vector3.zero);
    }

    private void Rockets(string name)
    {
        foreach (var st in aircraft.weaponStations)
            if (st?.WeaponInfo != null && st.WeaponInfo.jato && (st.WeaponInfo.weaponName ?? "").StartsWith(name, StringComparison.OrdinalIgnoreCase))
                foreach (var w in st.Weapons.ToList())
                    if (w != null && w.IsAttached() && w.GetAmmoLoaded() > 0) { w.Fire(aircraft, null, aircraft.rb.velocity, st, default); _rockets++; }
    }

    private void KeepStraight()
    {
        GlobalPosition aim = Line.Start + Dir * (Along() + 100f);
        aim.y = aircraft.GlobalPosition().y;
        aircraft.autopilot.AutoAim(aim, aimVelocity: false, ignoreCollisions: true, runwayAlign: true, 1.01f, 5f, followTerrain: false, 0f, Vector3.zero);
    }

    private void Roll()
    {
        float t = Time.time - _since;
        bool slow = aircraft.speed < 14f;
        controlInputs.brake = Mathf.Clamp01(t * 2f);
        controlInputs.throttle = slow || !_filter.ReverseThrust ? 0f : 1f;
        controlInputs.customAxis1 = slow ? 1f : 0f;
        if (t > 0.4f && aircraft.radarAlt < 0.3f && aircraft.speed > 35f) Rockets("JAL");
        KeepStraight();
        if (aircraft.speed < 7f) { Go(Phase.Unload); Chatter.Say(_enc, "vitalLaunch", Convoy.VitalOf(_enc), 0.3f); }
    }

    private void Unload()
    {
        // Rolling on at a walk, so that each one has the ground behind the ramp to itself.
        float over = Vector3.Dot(aircraft.rb.velocity, aircraft.transform.forward) - WalkingPace;
        controlInputs.customAxis1 = 1f;
        controlInputs.throttle = Mathf.Clamp(0.25f - over * 0.2f, 0f, 0.6f);
        controlInputs.brake = Mathf.Clamp01((over - 0.7f) * 0.4f);
        KeepStraight();
        bool clear = true;
        foreach (var (unit, at) in _s.Out)
            if (unit != null && !unit.disabled && (Time.time - at < 2f || Time.time - at < 25f && (unit.transform.position - aircraft.transform.position).magnitude < aircraft.maxRadius + 14f)) clear = false;
        if (_s.Cargo.Ammo > 0 && Time.time - _since < 150f)
        {
            if (clear && aircraft.radarAlt < 0.8f && aircraft.speed < 9f) FireCargo(3f);
            else aircraft.weaponManager.currentWeaponStation = _s.Cargo;
            return;
        }
        if (clear && Time.time > _nextFire) Go(Phase.Takeoff);
    }

    private void Takeoff()
    {
        controlInputs.throttle = 1f;
        controlInputs.brake = 0f;
        controlInputs.customAxis1 = 1f;
        if (Time.time - _since > 2.5f) Rockets("JATO");
        bool rotate = Airspeed() > _parameters.takeoffSpeed * 0.62f;
        GlobalPosition aim = rotate ? aircraft.GlobalPosition() + Dir * 300f + Vector3.up * 50f : Line.Start + Dir * (Along() + 150f);
        if (!rotate) aim.y = aircraft.GlobalPosition().y;
        aircraft.autopilot.AutoAim(aim, aimVelocity: true, ignoreCollisions: true, runwayAlign: aircraft.radarAlt < 3f, 0.95f, 30f, followTerrain: false, 0f, Vector3.zero);
        if (aircraft.radarAlt > 25f) { aircraft.SetGear(false); Go(Phase.Climb); }
    }

    private void Climb()
    {
        controlInputs.throttle = 1f;
        controlInputs.brake = 0f;
        controlInputs.customAxis1 = 1f;
        Vector3 ahead = Level(aircraft.rb.velocity).normalized;
        if (Time.time >= _nextWay) { _nextWay = Time.time + 0.4f; ChooseWayOut(ahead); }
        float rise = Mathf.Lerp(aircraft.radarAlt < 40f ? 90f : 25f, 330f, Mathf.InverseLerp(80f, 125f, aircraft.speed)); // over 3 km: speed first
        rise = Mathf.Max(rise, 3000f * Mathf.Min(_steep, Mathf.Lerp(0.05f, 0.14f, Mathf.InverseLerp(74f, 105f, aircraft.speed)))); // unless there is high ground ahead
        aircraft.autopilot.AutoAim(aircraft.GlobalPosition() + (_wayOut == Vector3.zero ? ahead : _wayOut) * 3000f + Vector3.up * rise, aimVelocity: true, ignoreCollisions: aircraft.radarAlt < 60f, runwayAlign: false, 0.95f, 40f, followTerrain: false, 40f, Vector3.zero);
        if (aircraft.gearState == LandingGear.GearState.LockedExtended) aircraft.SetGear(false);
        if (aircraft.speed > 125f && aircraft.radarAlt > 250f) Finish();
    }

    private float _nextWay, _steep; // how steeply it has to climb on its way out
    private Vector3 _wayOut;

    private void ChooseWayOut(Vector3 ahead) => _wayOut = Airlift.WayRound(aircraft, ahead, ahead, _wayOut, aircraft.radarAlt < 35f, out _steep);

    private static float High(GlobalPosition p) => Airlift.High(p);

    /// <summary>Back to the ordinary AI (and Convoy's course home).</summary>
    private void Finish()
    {
        Airlift.Leave(_enc, aircraft, _s);
        if (pilot.AICombatState == null) pilot.AICombatState = new AIPilotCombatModes(aircraft);
        pilot.SwitchState(pilot.AICombatState);
    }

    // ---- trouble ---------------------------------------------------------------------------------------

    /// <summary>Wrecked, or standing where it should not: the crew gets out, as the game's own pilots do.</summary>
    private void Guard()
    {
        _stuck = aircraft.speed < 1f && aircraft.radarAlt < 5f && _phase != Phase.Unload ? _stuck + Time.fixedDeltaTime : 0f;
        bool low = aircraft.radarAlt < 5f || aircraft.radarAlt > 40f;
        if (_stuck > 20f || low && aircraft.partDamageTracker.GetDetachedRatio() > 0.12f || WaterManager.IsUnderWater(aircraft.cockpit.xform.position))
        {
            Plugin.Log.LogInfo($"{aircraft.unitName}: the crew gets out ({Describe()}).");
            aircraft.StartEjectionSequence();
            pilot.SwitchState(pilot.parkedState);
        }
    }

    private void Countermeasures()
    {
        var known = missileWarningSystem?.knownMissiles;
        Missile near = null;
        float best = 6000f;
        if (known != null)
            foreach (var m in known)
                if (m != null && !m.disabled && Vector3.Distance(m.transform.position, aircraft.transform.position) is var d && d < best) { best = d; near = m; }
        if (near == null)
        {
            if (aircraft.countermeasureTrigger && Time.time - _lastMissile > 1f) aircraft.Countermeasures(false, aircraft.countermeasureManager.activeIndex);
            return;
        }
        _lastMissile = Time.time;
        if (!aircraft.countermeasureTrigger && aircraft.countermeasureManager.ChooseCountermeasure(near) != "")
            aircraft.Countermeasures(true, aircraft.countermeasureManager.activeIndex);
        else if (aircraft.countermeasureTrigger && near.GetSeekerType() == "IR") aircraft.Countermeasures(false, aircraft.countermeasureManager.activeIndex); // in bursts
    }
}
