using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Finds the stutter around an ace launch. For 25 s after a squadron launches, any frame longer than 40 ms is logged
/// with what happened in the second before it: the launch itself, an ace's livery finishing loading, an ace switching
/// between single-body and jointed physics (the camera coming within 10 km), the intro camera cutting to them,
/// music loading. Costs a few comparisons a frame while watching, nothing otherwise.
/// </summary>
internal static class HitchWatch
{
    private const float WatchSeconds = 25f;
    private const float HitchMs = 40f;

    private static float _start = -1f, _until;
    private static readonly List<(float t, string what)> Events = new();
    private static readonly Dictionary<Aircraft, (bool loading, bool simple)> Seen = new();
    private static bool _cut, _playing;
    private static int _hitches;
    private static float _lastFrame;
    private static float _worst;

    /// <summary>Starts (or extends) watching: called at a squadron launch.</summary>
    internal static void Begin(string why)
    {
        float now = Time.realtimeSinceStartup;
        if (now > _until) { _start = now; Events.Clear(); Seen.Clear(); _hitches = 0; _worst = 0f; }
        _until = now + WatchSeconds;
        Note(why);
    }

    internal static void Note(string what)
    {
        if (Time.realtimeSinceStartup > _until) return;
        Events.Add((Time.realtimeSinceStartup, what));
    }

    internal static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        // Wall-clock time between frames (Unity's delta is fixed while record mode captures video), kept every frame.
        float ms = _lastFrame > 0f ? (now - _lastFrame) * 1000f : 0f;
        _lastFrame = now;
        if (_start < 0f) return;
        if (now > _until)
        {
            if (_hitches >= 0)
            {
                Plugin.Log.LogInfo($"Hitch watch: {_hitches} frame(s) over {HitchMs:0} ms in the {WatchSeconds:0} s after the launch, worst {_worst:0} ms.");
                _hitches = -1;
            }
            return;
        }
        Watch();

        if (ms > HitchMs)
        {
            _hitches++;
            _worst = Mathf.Max(_worst, ms);
            var recent = Events.Where(e => now - e.t < 1.2f).Select(e => $"{e.what} ({(now - e.t) * 1000f:0} ms before)").ToList();
            Plugin.Log.LogInfo($"Hitch watch: {ms:0} ms frame at +{now - _start:0.00} s; just before: {(recent.Count > 0 ? string.Join("; ", recent) : "nothing noted")}.");
        }
        Events.RemoveAll(e => now - e.t > 3f);
    }

    /// <summary>Notes state changes worth knowing about: livery loads, physics switches, the intro camera.</summary>
    private static void Watch()
    {
        foreach (var a in Encounters.AllAces)
        {
            if (a == null || a.disabled) continue;
            bool loading = false;
            try { loading = a.GetComponentInChildren<LiveryBehaviour>(true)?.IsLoading ?? false; } catch { /* none */ }
            bool simple = a.simplePhysics;
            if (Seen.TryGetValue(a, out var was))
            {
                if (was.loading && !loading) Note($"{a.unitName} livery loaded");
                if (!was.loading && loading) Note($"{a.unitName} livery loading");
                if (was.simple && !simple) Note($"{a.unitName} to jointed physics");
                if (!was.simple && simple) Note($"{a.unitName} to single-body physics");
            }
            Seen[a] = (loading, simple);
        }
        if (IntroDirector.CameraCut != _cut) { _cut = IntroDirector.CameraCut; Note(_cut ? "intro camera cut to the aces" : "intro camera back"); }
        if (IntroDirector.Playing != _playing) { _playing = IntroDirector.Playing; Note(_playing ? "intro started" : "intro ended"); }
    }
}
