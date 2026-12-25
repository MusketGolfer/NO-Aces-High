using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>A stretch of open ground a transport can land on.</summary>
internal sealed class Strip
{
    public GlobalPosition Start; // on the ground
    public Vector3 Direction;    // level, unit length: the way it is landed on (and taken off along)
    public float Length, Rise;   // m along it, and how much higher the far end is
    public float WayOut;         // the climb it takes to clear the ground beyond the far end (a gradient)
    public GlobalPosition At(float along) => Start + Direction * along + Vector3.up * (Rise * along / Length);
}

/// <summary>
/// Looks over the map once, a little each frame, for flat open ground: only while a squadron that lands somewhere is
/// installed. Where one can land is then known before anybody is sent there.
/// </summary>
internal static class Strips
{
    internal const float Length = 1500f;
    private const float Cell = 1000f;          // m between the places looked at
    private const float HalfWidth = 24f;
    private const float FromBase = 5000f;      // m: open ground, not somebody's airfield
    private const float EdgeMargin = 9000f;    // m from the edge of the map
    private const float MaxSlope = 0.04f;     // overall
    private const float MaxBump = 9f;          // m off the straight line over the whole strip...
    private const float MaxStep = 0.5f;        // ...and how sharply it bends, over points 25 m apart
    private const double BudgetMs = 1.2;       // a frame

    internal static readonly List<Strip> Found = new();
    internal static bool Ready { get; private set; }
    /// <summary>Record mode, -noahWorstField: the field with the highest ground behind it, to test the way out.</summary>
    internal static readonly bool Worst = Environment.GetCommandLineArgs().Contains("-noahWorstField");
    private static IEnumerator _survey;
    private static float _notBefore;
    private static int _looked, _level, _even, _smooth, _clear;

    internal static void Reset()
    {
        Found.Clear();
        Ready = false;
        _survey = null;
        _looked = _level = _even = _smooth = _clear = 0;
        _notBefore = Time.time + 5f;
    }

    internal static void Tick()
    {
        if (Ready || Time.time < _notBefore) return;
        if (_survey == null)
        {
            if (!Squadrons.Handmade.Any(d => d.Members != null && d.Members.Any(m => m?.Packages != null && m.Packages.Any(p => p is { Lands: true })))) { _notBefore = Time.time + 10f; return; }
            if (!Encounters.TryGetMapHalfExtents(out var half)) return;
            _survey = Survey(half);
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed.TotalMilliseconds < BudgetMs)
            if (!_survey.MoveNext())
            {
                Ready = true;
                _survey = null;
                Plugin.Log.LogInfo($"Open ground: {Found.Select(s => (Mathf.RoundToInt(s.Start.x / 4000f), Mathf.RoundToInt(s.Start.z / 4000f))).Distinct().Count()} different fields. By airbase, 8-45 km: " + string.Join(", ", FactionRegistry.airbaseLookup.Values.Where(b => b != null && !b.AttachedAirbase)
                    .Select(b => $"{b.name} {Found.Count(s => Flat(s.At(300f) - b.transform.GlobalPosition()).magnitude is > 8000f and < 45000f)}")) + ".");
                Plugin.Log.LogInfo($"Open ground: {Found.Count} places to land, of {_looked} spots looked at ({_level} lines level, {_even} even, {_smooth} smooth, {_clear} with nothing on them); {Found.Count(s => s.WayOut <= 0.06f)} with an open way out.");
                return;
            }
    }

    private static IEnumerator Survey(Vector2 half)
    {
        var bases = FactionRegistry.airbaseLookup.Values.Where(b => b != null).Select(b => b.transform.GlobalPosition()).ToList();
        var middles = new List<GlobalPosition>();
        for (float x = -half.x + EdgeMargin; x <= half.x - EdgeMargin; x += Cell)
            for (float z = -half.y + EdgeMargin; z <= half.y - EdgeMargin; z += Cell)
            {
                var p = new GlobalPosition(x, 0f, z);
                float g = Ground(p);
                yield return null;
                if (float.IsNaN(g) || g < 3f || bases.Any(b => Flat(b - p).magnitude < FromBase)) continue;
                _looked++;
                for (int k = 0; k < 12; k++)
                {
                    Vector3 dir = Quaternion.Euler(0f, k * 15f, 0f) * Vector3.forward;
                    GlobalPosition a = p - dir * (Length * 0.5f);
                    float ya = Ground(a), yb = Ground(a + dir * Length);
                    yield return null;
                    if (float.IsNaN(ya) || float.IsNaN(yb) || Mathf.Abs(yb - ya) > Length * MaxSlope) continue;
                    _level++;
                    bool ok = true;
                    for (float d = 200f; ok && d < Length; d += 200f) // a quick look first
                    {
                        float y = Ground(a + dir * d);
                        ok = !float.IsNaN(y) && Mathf.Abs(y - Mathf.Lerp(ya, yb, d / Length)) < MaxBump;
                    }
                    yield return null;
                    if (!ok) continue;
                    _even++;
                    var s = new Strip { Start = new GlobalPosition(a.x, ya, a.z), Direction = dir, Length = Length, Rise = yb - ya };
                    for (int side = -1; ok && side <= 1; side++)
                    {
                        ok = Smooth(s, side * HalfWidth);
                        yield return null;
                    }
                    if (!ok) continue;
                    _smooth++;
                    if (!Clear(s)) continue;
                    _clear++;
                    yield return null;
                    // Either way round, whichever has open air in front of it. (Out over the far end needs less: it leaves light.)
                    var back = new Strip { Start = s.At(Length), Direction = -dir, Length = Length, Rise = -s.Rise };
                    bool from = OpenAir(s, 0.045f), to = OpenAir(back, 0.045f);
                    s.WayOut = Steepest(back);
                    back.WayOut = Steepest(s);
                    if (from && s.WayOut <= 0.14f) Found.Add(s);
                    if (to && back.WayOut <= 0.14f) Found.Add(back);
                    yield return null;
                }
            }
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    /// <summary>Height above the sea of the ground there, or NaN over water.</summary>
    internal static float Ground(GlobalPosition p)
    {
        float y = TerrainTactics.GroundY(new GlobalPosition(p.x, 0f, p.z).ToLocalPosition());
        return float.IsNaN(y) ? y : y - Datum.LocalSeaY;
    }

    private static bool Smooth(Strip s, float side)
    {
        Vector3 across = Vector3.Cross(Vector3.up, s.Direction) * side;
        float last = float.NaN, before = float.NaN;
        for (float d = 0f; d <= s.Length; d += 25f)
        {
            GlobalPosition line = s.At(d);
            float off = Ground(line + across) - line.y;
            if (float.IsNaN(off) || Mathf.Abs(off) > MaxBump) return false;
            if (!float.IsNaN(before) && Mathf.Abs(off - 2f * last + before) > MaxStep) return false;
            before = last;
            last = off;
        }
        return true;
    }

    /// <summary>Nothing standing on it (trees, houses, vehicles).</summary>
    internal static bool Clear(Strip s)
    {
        Quaternion along = Quaternion.LookRotation(s.Direction * s.Length + Vector3.up * s.Rise);
        for (float d = 25f; d < s.Length; d += 50f)
        {
            GlobalPosition p = s.At(d);
            float g = Ground(p);
            if (float.IsNaN(g) || Physics.CheckBox(new GlobalPosition(p.x, g + 7.5f, p.z).ToLocalPosition(), new Vector3(34f, 5f, 25f), along, PhysicsLayers.OnlySolid, QueryTriggerInteraction.Ignore))
                return false;
        }
        return true;
    }

    /// <summary>The way in to its start: no ground above a path of this gradient.</summary>
    private static bool OpenAir(Strip s, float gradient) => Steepest(s) <= gradient;

    private static float Steepest(Strip s)
    {
        float steep = 0f;
        for (float d = 300f; d <= 7500f; d += 300f)
            foreach (int side in new[] { -1, 1 })
            {
                float y = Ground(s.Start - s.Direction * d + Vector3.Cross(Vector3.up, s.Direction) * (side * (30f + d * 0.03f)));
                if (!float.IsNaN(y)) steep = Mathf.Max(steep, (y + 8f - s.Start.y) / d);
            }
        return steep;
    }

    /// <summary>
    /// The one to use against an objective: within these distances of it, near the way in, out of the enemy's reach.
    /// </summary>
    internal static Strip Best(GlobalPosition objective, GlobalPosition from, float min, float max, FactionHQ enemy, FactionHQ own)
    {
        Strip best = null;
        float bestScore = float.MaxValue;
        var threats = Airlift.Threats(enemy);
        foreach (var s in Found)
        {
            GlobalPosition touch = s.At(300f);
            float d = Flat(touch - objective).magnitude;
            if (d < min || d > max) continue;
            float score = Flat(touch - from).magnitude * 0.4f + d * 0.3f + Airlift.Danger(threats, touch) + Mathf.Max(0f, s.WayOut - 0.04f) * (Worst ? -200000f : 60000f); // it climbs away slowly
            Vector3 way = Flat(touch - from);
            score = (score + Vector3.Angle(way, s.Direction) * 50f) * UnityEngine.Random.Range(0.8f, 1.2f); // landing the way it comes saves a turn; not the same field every time
            if (score < bestScore && Clear(s)) { bestScore = score; best = s; }
        }
        return best;
    }

    /// <summary>Whether there is anywhere at all, at these distances from a base of that side (or from anywhere, when it has none).</summary>
    internal static bool AnyFor(FactionHQ side, float min, float max)
    {
        if (!Ready || Found.Count == 0) return false;
        var bases = FactionRegistry.airbaseLookup.Values.Where(b => b != null && b.CurrentHQ == side).Select(b => b.transform.GlobalPosition()).ToList();
        return bases.Count == 0 || bases.All(b => Found.Any(s => Flat(s.At(300f) - b).magnitude is var d && d >= min && d <= max));
    }
}
