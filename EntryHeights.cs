using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace NOAcesHigh;

/// <summary>How high a squadron comes in.</summary>
internal enum EntryAltitude { Mixed, Low, Medium, High }

/// <summary>
/// Entry heights, and keeping a low flight out of the ground.
/// - Low: 200 m above the land or 120 m above the sea, over the terrain. The game's radars need a clear line to what
///   they look at, lose contacts below the horizon, and see less of a jet the nearer it is to the ground, so ridges and
///   clutter hide the flight until it is close. It climbs into the fight when it breaks formation.
/// - Medium: about 1,000 m above the hunted pilot, 3,000 to 6,000 m.
/// - High: 7,000 to 9,500 m: longer missile shots, and height to trade for speed; every radar sees them coming.
/// Only the way in: once the fight is on the aces fly it as they always did.
/// </summary>
internal static class EntryHeights
{
    internal const float OverLand = 200f, OverSea = 120f;

    /// <summary>The squadron's own "altitude", else the setting; Mixed rolls one (low is likelier on a ground mission).</summary>
    internal static EntryAltitude Resolve(SquadronDef def, AceMission mission)
    {
        string own = Variants.Pick(def?.Altitude);
        EntryAltitude kind = Variants.IsRandom(own) ? EntryAltitude.Mixed
            : Variants.TryParse(own, out EntryAltitude k) ? k : Plugin.EntryAltitudeSetting.Value;
        if (kind != EntryAltitude.Mixed) return kind;
        float r = Random.value, low = mission == AceMission.Hunt ? 0.35f : 0.55f;
        return r < low ? EntryAltitude.Low : r < low + (1f - low) * 0.55f ? EntryAltitude.Medium : EntryAltitude.High;
    }

    /// <summary>Height (global) to appear at: for a low flight above everything near the spawn point and the first 6 km ahead.</summary>
    internal static float SpawnHeight(EntryAltitude kind, GlobalPosition at, Vector3 fwd, float targetHeight)
    {
        // The highest ground round the flight (formations are up to about 1 km across) and ahead of it.
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        float top = float.MinValue;
        for (float ahead = -1500f; ahead <= 6000f; ahead += 500f)
            for (float side = -1200f; side <= 1200f; side += 400f)
                top = Mathf.Max(top, GroundUnder(at + fwd * ahead + right * side, OverLand - OverSea));
        if (kind == EntryAltitude.Low) return top + OverSea;
        float y = kind == EntryAltitude.High ? Mathf.Clamp(targetHeight + 3000f, 7000f, 9500f) : Mathf.Clamp(targetHeight + 1000f, 3000f, 6000f);
        return Mathf.Max(y, top + 1500f);
    }

    /// <summary>Global height of the ground, or of the sea; land counts <paramref name="landExtra"/> higher.</summary>
    internal static float GroundUnder(GlobalPosition p, float landExtra = 0f)
    {
        float g = TerrainTactics.GroundY(p.ToLocalPosition());
        return float.IsNaN(g) ? 0f : new Vector3(0f, g, 0f).ToGlobalPosition().y + landExtra;
    }

    // ---- keeping clear of the ground ahead -----------------------------------------------------------

    private static readonly Dictionary<Aircraft, (float at, float climb, float room)> Looked = new();

    internal static void Reset() => Looked.Clear();

    /// <summary>
    /// The climb (m/s, negative = may sink) that keeps this jet its entry height above the ground on its present
    /// track, looking 8 km ahead: the steepest any ground on the way asks for, reached a kilometre early.
    /// </summary>
    internal static float ClimbNeeded(Aircraft a, out float room)
    {
        if (Looked.TryGetValue(a, out var last) && Time.time - last.at < 0.2f) { room = last.room; return last.climb; }
        if (Looked.Count > 200) Looked.Clear();
        Vector3 v = a.rb.velocity;
        v.y = 0f;
        float speed = Mathf.Max(v.magnitude, 60f);
        Vector3 dir = v.sqrMagnitude > 1f ? v.normalized : a.transform.forward;
        Vector3 pos = a.transform.position;
        float climb = float.MinValue;
        room = float.MaxValue;
        for (float d = 0f; d <= 8000f; d += d < 3000f ? 300f : 700f)
        {
            float g = TerrainTactics.GroundY(pos + dir * d);
            float clear = float.IsNaN(g) ? Datum.LocalSeaY + OverSea : g + OverLand;
            if (d <= 5000f) room = Mathf.Min(room, pos.y - (float.IsNaN(g) ? Datum.LocalSeaY : g));
            float need = clear - pos.y;
            climb = Mathf.Max(climb, need > 0f ? need / Mathf.Max((d - 1000f) / speed, 3f) : need / Mathf.Max(d / speed, 6f));
        }
        climb = Mathf.Clamp(climb, -20f, speed * 0.45f);
        Looked[a] = (Time.time, climb, room);
        return climb;
    }

    /// <summary>Metres between this jet and the highest ground (or sea) on its way in the next 5 km.</summary>
    internal static float Room(Aircraft a)
    {
        if (a?.rb == null) return 0f;
        ClimbNeeded(a, out float room);
        return room;
    }
}
