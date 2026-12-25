using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>A place for a mark: a small frame standing on the skin, in the aircraft's frame at rest.</summary>
internal struct LiveryFrame
{
    public Vector3 At, Normal, Up; // Normal points outward, Up is the artwork's top edge
    public float Width, Height;    // metres
    public float Depth;            // how far the skin may curve away from the frame, metres
    public float MaxAngle;         // degrees between the skin and the frame

    /// <summary>To the right of someone standing outside, looking at the skin.</summary>
    public readonly Vector3 Right => Vector3.Cross(Normal, Up).normalized;

    internal static LiveryFrame Make(Vector3 at, Vector3 normal, Vector3 up, float width, float height, float depth = 0f, float maxAngle = 58f)
    {
        normal = normal.normalized;
        up = Vector3.ProjectOnPlane(up, normal);
        if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.forward, normal);
        return new LiveryFrame { At = at, Normal = normal, Up = up.normalized, Width = width, Height = height, Depth = depth > 0f ? depth : Mathf.Max(width, height) * 0.4f, MaxAngle = maxAngle };
    }
}

/// <summary>One renderer's share of a mark: a patch cut from its skin, a hair above it, in that renderer's mesh space.</summary>
internal sealed class LiveryPatch
{
    public int Rend;
    public List<Vector3> Vertices = new(), Normals = new();
    public List<Vector2> Uvs = new();
    public List<Color32> Colours = new();
    public List<int> Triangles = new();
    public float Area;
}

/// <summary>
/// Marks that lie on the skin. The frame only selects: the visible skin triangles inside it are cut to its edges, keep
/// their own shape and shading, and get texture coordinates from the frame. Nothing depends on how the model's livery
/// texture is laid out, and nothing floats: the patch is the skin's own surface, lifted a few millimetres.
/// </summary>
internal static class LiveryDecals
{
    /// <summary>How far a patch sits above the skin, metres. Enough at the distances the full model is drawn from.</summary>
    internal const float Lift = 0.011f;
    /// <summary>Flat pieces (a fin cap, a band, a panel) lie under the lettering and crests.</summary>
    private const float LiftFlat = 0.006f;

    /// <summary>What became of the triangles a frame looked at, for the reports.</summary>
    internal struct Tally { public int Kept, Angle, Depth, Hidden, Protected, Outside; }

    private struct V { public Vector3 P, N; }

    /// <summary>
    /// Cuts the mark out of the skin. uv is the mark's cell in its texture. Runs on any thread. Left out: skin turned
    /// more than MaxAngle away, skin deeper than Depth, skin something else covers (which is also how the far side of a
    /// thin fin is kept clean), and protected parts.
    /// </summary>
    internal static List<LiveryPatch> Project(LiverySurface s, LiveryFrame f, Rect uv, Color32 colour, out Tally tally, bool allowProtected = false)
    {
        tally = default;
        var patches = new Dictionary<int, LiveryPatch>();
        Vector3 r = f.Right, u = f.Up, n = f.Normal;
        float hw = f.Width * 0.5f, hh = f.Height * 0.5f, cos = Mathf.Cos(f.MaxAngle * Mathf.Deg2Rad);
        var seen = new HashSet<(int, int, int, int)>();
        var poly = new List<V>(12);
        var next = new List<V>(12);
        for (int i = 0; i < s.Skin.Count; i++)
        {
            var t = s.Skin[i];
            Vector3 a = t.A - f.At, b = t.B - f.At, c = t.C - f.At;
            float ax = Vector3.Dot(a, r), bx = Vector3.Dot(b, r), cx = Vector3.Dot(c, r);
            if (ax < -hw && bx < -hw && cx < -hw || ax > hw && bx > hw && cx > hw) continue;
            float ay = Vector3.Dot(a, u), by = Vector3.Dot(b, u), cy = Vector3.Dot(c, u);
            if (ay < -hh && by < -hh && cy < -hh || ay > hh && by > hh && cy > hh) continue;
            float az = Vector3.Dot(a, n), bz = Vector3.Dot(b, n), cz = Vector3.Dot(c, n);
            if (Mathf.Min(az, Mathf.Min(bz, cz)) > f.Depth || Mathf.Max(az, Mathf.Max(bz, cz)) < -f.Depth) { tally.Depth++; continue; }
            Vector3 face = Vector3.Cross(t.B - t.A, t.C - t.A).normalized;
            float facing = Vector3.Dot(face, n);
            if (Mathf.Abs(facing) < cos) { tally.Angle++; continue; }
            if ((s.Renderers[t.Rend].Protected || s.Regions[i] == LiverySurface.Region.Protected) && !allowProtected) { tally.Protected++; continue; }
            // Many models carry their skin twice, once facing in: one copy is enough.
            Vector3 mid = (t.A + t.B + t.C) * (1000f / 3f);
            if (!seen.Add((Mathf.RoundToInt(mid.x), Mathf.RoundToInt(mid.y), Mathf.RoundToInt(mid.z), t.Rend))) continue;

            Vector3 na = t.Na, nb = t.Nb, nc = t.Nc;
            if (Vector3.Dot(na, n) < 0f) na = -na;
            if (Vector3.Dot(nb, n) < 0f) nb = -nb;
            if (Vector3.Dot(nc, n) < 0f) nc = -nc;
            poly.Clear();
            poly.Add(new V { P = t.A, N = na });
            // Wound to face outward whatever the model does.
            if (facing > 0f) { poly.Add(new V { P = t.B, N = nb }); poly.Add(new V { P = t.C, N = nc }); }
            else { poly.Add(new V { P = t.C, N = nc }); poly.Add(new V { P = t.B, N = nb }); }
            Clip(ref poly, ref next, f.At, r, hw); Clip(ref poly, ref next, f.At, -r, hw);
            Clip(ref poly, ref next, f.At, u, hh); Clip(ref poly, ref next, f.At, -u, hh);
            Clip(ref poly, ref next, f.At, n, f.Depth); Clip(ref poly, ref next, f.At, -n, f.Depth);
            if (poly.Count < 3) { tally.Outside++; continue; }
            bool any = false;
            for (int k = 1; k + 1 < poly.Count; k++) any |= Emit(s, f, uv, colour, patches, t.Rend, poly[0], poly[k], poly[k + 1], 0);
            if (any) tally.Kept++; else tally.Hidden++;
        }
        return patches.Values.Where(p => p.Triangles.Count > 0).ToList();
    }

    /// <summary>The whole skin in flat colours by region (a point of the texture for each).</summary>
    internal static List<LiveryPatch> Regions(LiverySurface s, Func<LiverySurface.Region, Vector2> colourAt)
    {
        var patches = new Dictionary<int, LiveryPatch>();
        for (int i = 0; i < s.Skin.Count; i++)
        {
            var t = s.Skin[i];
            var uv = colourAt(s.Regions[i]);
            bool turn = Vector3.Dot(Vector3.Cross(t.B - t.A, t.C - t.A), t.Na + t.Nb + t.Nc) <= 0f;
            V a = new() { P = t.A, N = t.Na }, b = new() { P = t.B, N = t.Nb }, c = new() { P = t.C, N = t.Nc };
            Lay(s, patches, t.Rend, a, turn ? c : b, turn ? b : c, uv, uv, uv, new Color32(255, 255, 255, 255));
        }
        return patches.Values.ToList();
    }

    /// <summary>
    /// A piece of the skin in one flat colour (a point of the texture): the triangles take picks, cut to what lies on the
    /// inner side of every plane (a point on it, and the way out).
    /// </summary>
    internal static List<LiveryPatch> Section(LiverySurface s, Func<int, bool> take, Vector2 colourAt, params (Vector3 on, Vector3 outward)[] planes)
    {
        var patches = new Dictionary<int, LiveryPatch>();
        var seen = new HashSet<(int, int, int, int)>();
        var poly = new List<V>(8);
        var next = new List<V>(8);
        for (int i = 0; i < s.Skin.Count; i++)
        {
            var t = s.Skin[i];
            bool outside = false;
            foreach (var (on, o) in planes) if (Vector3.Dot(t.A - on, o) > 0f && Vector3.Dot(t.B - on, o) > 0f && Vector3.Dot(t.C - on, o) > 0f) { outside = true; break; }
            if (outside || !take(i)) continue;
            Vector3 mid = (t.A + t.B + t.C) * (1000f / 3f), face = Vector3.Cross(t.B - t.A, t.C - t.A), mean = t.Na + t.Nb + t.Nc;
            if (!seen.Add((Mathf.RoundToInt(mid.x), Mathf.RoundToInt(mid.y), Mathf.RoundToInt(mid.z), t.Rend))) continue;
            poly.Clear();
            poly.Add(new V { P = t.A, N = t.Na });
            if (Vector3.Dot(face, mean) > 0f) { poly.Add(new V { P = t.B, N = t.Nb }); poly.Add(new V { P = t.C, N = t.Nc }); }
            else { poly.Add(new V { P = t.C, N = t.Nc }); poly.Add(new V { P = t.B, N = t.Nb }); }
            foreach (var (on, o) in planes) Clip(ref poly, ref next, on, o.normalized, 0f);
            for (int k = 1; k + 1 < poly.Count; k++) Lay(s, patches, t.Rend, poly[0], poly[k], poly[k + 1], colourAt, colourAt, colourAt, new Color32(255, 255, 255, 255), LiftFlat);
        }
        return patches.Values.ToList();
    }

    /// <summary>Keeps the part of the polygon within reach of the centre along dir.</summary>
    private static void Clip(ref List<V> poly, ref List<V> next, Vector3 centre, Vector3 dir, float reach)
    {
        next.Clear();
        for (int i = 0; i < poly.Count; i++)
        {
            V a = poly[i], b = poly[(i + 1) % poly.Count];
            float da = reach - Vector3.Dot(a.P - centre, dir), db = reach - Vector3.Dot(b.P - centre, dir);
            if (da >= 0f) next.Add(a);
            if (da >= 0f == db >= 0f) continue;
            float k = da / (da - db);
            next.Add(new V { P = Vector3.Lerp(a.P, b.P, k), N = Vector3.Lerp(a.N, b.N, k).normalized });
        }
        (poly, next) = (next, poly);
    }

    /// <summary>Adds a triangle if it shows from outside; one that is partly covered is split and tried in pieces.</summary>
    private static bool Emit(LiverySurface s, LiveryFrame f, Rect uv, Color32 colour, Dictionary<int, LiveryPatch> patches, int rend, V a, V b, V c, int level)
    {
        Vector3 cross = Vector3.Cross(b.P - a.P, c.P - a.P);
        float area = cross.magnitude * 0.5f;
        if (area < 1e-8f) return false;
        Vector3 mid = (a.P + b.P + c.P) / 3f;
        int shows = 0;
        shows += Shows(s, f, mid) ? 1 : 0;
        shows += Shows(s, f, Vector3.Lerp(mid, a.P, 0.7f)) ? 1 : 0;
        shows += Shows(s, f, Vector3.Lerp(mid, b.P, 0.7f)) ? 1 : 0;
        shows += Shows(s, f, Vector3.Lerp(mid, c.P, 0.7f)) ? 1 : 0;
        if (shows == 0 && area < 0.02f) return false;
        if (shows < 4 && level < 4 && area > 0.0004f)
        {
            V ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
            bool any = Emit(s, f, uv, colour, patches, rend, a, ab, ca, level + 1);
            any |= Emit(s, f, uv, colour, patches, rend, ab, b, bc, level + 1);
            any |= Emit(s, f, uv, colour, patches, rend, ca, bc, c, level + 1);
            any |= Emit(s, f, uv, colour, patches, rend, ab, bc, ca, level + 1);
            return any;
        }
        if (shows < 2) return false;
        Vector2 At(V v) { Vector3 d = v.P - f.At; return new Vector2(uv.x + (Vector3.Dot(d, f.Right) / f.Width + 0.5f) * uv.width, uv.y + (Vector3.Dot(d, f.Up) / f.Height + 0.5f) * uv.height); }
        Lay(s, patches, rend, a, b, c, At(a), At(b), At(c), colour);
        return true;
    }

    /// <summary>Adds one triangle, a hair above the skin, in its renderer's own space.</summary>
    private static void Lay(LiverySurface s, Dictionary<int, LiveryPatch> patches, int rend, V a, V b, V c, Vector2 ua, Vector2 ub, Vector2 uc, Color32 colour, float lift = Lift)
    {
        if (!patches.TryGetValue(rend, out var p)) patches[rend] = p = new LiveryPatch { Rend = rend };
        p.Area += Vector3.Cross(b.P - a.P, c.P - a.P).magnitude * 0.5f;
        Matrix4x4 toMesh = s.Renderers[rend].FromAircraft, back = s.Renderers[rend].ToAircraft.transpose;
        bool mirrored = s.Renderers[rend].Mirrored; // a mirrored part turns the winding round
        int at = p.Vertices.Count;
        foreach (var v in new[] { a, b, c })
        {
            p.Vertices.Add(toMesh.MultiplyPoint3x4(v.P + v.N * lift));
            p.Normals.Add(back.MultiplyVector(v.N).normalized); // the inverse of the inverse transpose
            p.Colours.Add(colour);
        }
        p.Uvs.Add(ua); p.Uvs.Add(ub); p.Uvs.Add(uc);
        p.Triangles.Add(at); p.Triangles.Add(at + (mirrored ? 2 : 1)); p.Triangles.Add(at + (mirrored ? 1 : 2));
    }

    private static V Mid(V a, V b) => new() { P = (a.P + b.P) * 0.5f, N = (a.N + b.N).normalized };

    /// <summary>Whether this point of the skin is the first thing met from outside the frame.</summary>
    private static bool Shows(LiverySurface s, LiveryFrame f, Vector3 p)
    {
        const float outside = 1.2f;
        float met = s.Rays.Cast(p + f.Normal * outside, -f.Normal, 0f, outside + 1f, out _);
        return met > outside - 0.012f;
    }

    // ---- Unity objects (main thread) ----------------------------------------------------------------------

    internal static Mesh ToMesh(LiveryPatch p, string name)
    {
        var mesh = new Mesh { name = name, hideFlags = HideFlags.DontSave };
        if (p.Vertices.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(p.Vertices);
        mesh.SetNormals(p.Normals);
        mesh.SetUVs(0, p.Uvs);
        mesh.SetColors(p.Colours);
        mesh.SetTriangles(p.Triangles, 0, true);
        return mesh;
    }

    /// <summary>Joins patches on the same renderer (they share one material) into one per renderer.</summary>
    internal static List<LiveryPatch> Merge(IEnumerable<LiveryPatch> patches)
    {
        var all = new Dictionary<int, LiveryPatch>();
        foreach (var p in patches)
        {
            if (!all.TryGetValue(p.Rend, out var into)) all[p.Rend] = into = new LiveryPatch { Rend = p.Rend };
            int at = into.Vertices.Count;
            into.Vertices.AddRange(p.Vertices); into.Normals.AddRange(p.Normals); into.Uvs.AddRange(p.Uvs); into.Colours.AddRange(p.Colours);
            foreach (int t in p.Triangles) into.Triangles.Add(at + t);
            into.Area += p.Area;
        }
        return all.Values.ToList();
    }
}
