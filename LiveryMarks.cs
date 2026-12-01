using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>
/// Where the squadron emblem goes on a generated livery: where the jet's stock livery carries its faction markings,
/// found by looking for them, else the classic insignia spots (top of the left wing, under the right wing, both sides
/// of the fuselage). The emblem is painted into the texture there, turned to read forward on wings and upright on
/// the fuselage. All arithmetic on arrays: runs on a worker thread.
/// </summary>
internal static class LiveryMarks
{
    internal struct Spot
    {
        public int X, Y;   // centre texel
        public float R;    // radius in texels
    }

    /// <summary>
    /// The stock livery's markings: compact blobs of strong colour in at least two hues (a roundel's blue, green and
    /// yellow; a star's red and white edge), on the skin, 0.25-2.5 m across on the aircraft.
    /// </summary>
    internal static List<Spot> FindMarkings(Color32[] px, LiveryMap map, float[] detail = null)
    {
        int size = map.Size, n = size * size;
        var mark = new bool[n];
        var hue = new byte[n];
        var sat = new bool[n];
        for (int i = 0; i < n; i++)
        {
            if (map.Part[i] == 0) continue;
            Color.RGBToHSV(px[i], out float h, out float s, out float v);
            if (s > 0.5f && v > 0.3f) { mark[i] = sat[i] = true; hue[i] = (byte)(Mathf.FloorToInt(h * 6f) % 6); }
            // Grey insignia (some liveries paint the markings in greys): strong local contrast.
            else if (detail != null && Mathf.Abs(detail[i] - 1f) > 0.08f) mark[i] = true;
        }
        var spots = new List<Spot>();
        var seen = new bool[n];
        var stack = new Stack<int>();
        for (int start = 0; start < n; start++)
        {
            if (!mark[start] || seen[start]) continue;
            int count = 0, minX = int.MaxValue, minY = int.MaxValue, maxX = 0, maxY = 0, saturated = 0;
            var hues = new int[6];
            Vector3 pmin = Vector3.positiveInfinity, pmax = Vector3.negativeInfinity;
            stack.Push(start); seen[start] = true;
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                int x = i % size, y = i / size;
                count++;
                if (sat[i]) { saturated++; hues[hue[i]]++; }
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                pmin = Vector3.Min(pmin, map.Position[i]); pmax = Vector3.Max(pmax, map.Position[i]);
                // 8-neighbours, with a 2-texel reach so a roundel's rings join up across thin white gaps.
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if (xx < 0 || yy < 0 || xx >= size || yy >= size) continue;
                        int j = yy * size + xx;
                        if (mark[j] && !seen[j]) { seen[j] = true; stack.Push(j); }
                    }
            }
            float across = (pmax - pmin).magnitude;
            int w = maxX - minX + 1, h = maxY - minY + 1;
            int distinctHues = hues.Count(c => c > Math.Max(1, saturated) * 0.1f);
            bool colourful = saturated > count * 0.5f && distinctHues >= 2 && across <= 2.5f && Math.Max(w, h) <= 3 * Math.Min(w, h);
            // A grey roundel: round (not lettering or a panel line), a sensible size.
            bool greyRound = saturated <= count * 0.5f && across >= 0.3f && across <= 1.8f && Math.Max(w, h) <= 1.4f * Math.Min(w, h);
            if (count < 40 || across < 0.25f || !(colourful || greyRound)) continue;
            if (count < 0.2f * w * h) continue;
            spots.Add(new Spot { X = (minX + maxX) / 2, Y = (minY + maxY) / 2, R = Math.Max(w, h) * 0.55f });
        }
        // The biggest few: small finds are lettering, stencils and warning patches more often than markings.
        return spots.OrderByDescending(s => s.R).Take(6).ToList();
    }

    /// <summary>
    /// Classic insignia spots, for jets whose stock livery has no markings to find: top of the left wing and under the
    /// right one at 60% span, and both sides of the fuselage a third of the way from the tail; about 1.2 m across
    /// (scaled with the jet).
    /// </summary>
    internal static List<Spot> DefaultSpots(LiveryMap map)
    {
        int size = map.Size;
        var b = map.Bounds;
        float half = Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x), 1f);
        float diameter = Mathf.Clamp(half * 0.2f, 0.8f, 2f);
        var wanted = new (Vector3 at, Vector3 facing)[]
        {
            (new Vector3(-0.6f * half, b.center.y, b.center.z), Vector3.up),
            (new Vector3(0.6f * half, b.center.y, b.center.z), Vector3.up),
            (new Vector3(-0.6f * half, b.center.y, b.center.z), Vector3.down),
            (new Vector3(0.6f * half, b.center.y, b.center.z), Vector3.down),
            (new Vector3(-0.15f * half, b.center.y, b.min.z + 0.33f * b.size.z), Vector3.left),
            (new Vector3(0.15f * half, b.center.y, b.min.z + 0.33f * b.size.z), Vector3.right),
        };
        var spots = new List<Spot>();
        foreach (var (at, facing) in wanted)
        {
            // Candidates facing the right way, nearest the wanted spot across the surface first.
            var candidates = new List<(int i, float score)>();
            for (int i = 0; i < map.Part.Length; i += 2)
            {
                if (map.Part[i] == 0 || Vector3.Dot(map.Normal[i], facing) < 0.75f) continue;
                Vector3 p = map.Position[i];
                candidates.Add((i, new Vector2(p.x - at.x, p.z - at.z).sqrMagnitude));
            }
            candidates.Sort((a, b) => a.score.CompareTo(b.score));
            // The nearest whose whole disc lies on the same piece of skin: one at an island's edge put most of the
            // emblem into unused texture space.
            foreach (var (i, _) in candidates.Take(4000))
            {
                int x = i % size, y = i / size;
                float density = TexelsPerMetre(map, x, y);
                if (density <= 0f) continue;
                float r = diameter * 0.5f * density;
                if (r < 6f) continue;
                if (!WholeDisc(map, x, y, r, facing)) continue;
                spots.Add(new Spot { X = x, Y = y, R = r });
                break;
            }
        }
        return spots;
    }

    /// <summary>
    /// Adds each off-centre spot's mirror image across the centreline (markings come in pairs: a roundel on each
    /// wing, one on each side), at the texel nearest the mirrored place that faces the mirrored way.
    /// </summary>
    internal static void AddMirrors(List<Spot> spots, LiveryMap map)
    {
        int size = map.Size;
        foreach (var s in spots.ToList())
        {
            int c = s.Y * size + s.X;
            Vector3 p = map.Position[c], n = map.Normal[c];
            if (Mathf.Abs(p.x) < 0.3f) continue;
            Vector3 want = new(-p.x, p.y, p.z), facing = new(-n.x, n.y, n.z);
            if (spots.Any(o => (map.Position[o.Y * size + o.X] - want).sqrMagnitude < 0.6f * 0.6f)) continue;
            int best = -1;
            float bestD = 0.25f * 0.25f;
            for (int i = 0; i < map.Part.Length; i++)
            {
                if (map.Part[i] == 0) continue;
                float d = (map.Position[i] - want).sqrMagnitude;
                if (d < bestD && Vector3.Dot(map.Normal[i], facing) > 0.8f) { bestD = d; best = i; }
            }
            if (best < 0) continue;
            float here = TexelsPerMetre(map, s.X, s.Y), there = TexelsPerMetre(map, best % size, best / size);
            spots.Add(new Spot { X = best % size, Y = best / size, R = here > 0f && there > 0f ? s.R * there / here : s.R });
        }
    }

    /// <summary>Keeps the bigger of any two spots within 1.6 m of each other on the aircraft (they overlapped).</summary>
    internal static void Thin(List<Spot> spots, LiveryMap map)
    {
        int size = map.Size;
        var kept = new List<Spot>();
        foreach (var s in spots.OrderByDescending(x => x.R))
        {
            Vector3 p = map.Position[s.Y * size + s.X];
            if (kept.Any(k => (map.Position[k.Y * size + k.X] - p).sqrMagnitude < 1.6f * 1.6f)) continue;
            kept.Add(s);
        }
        spots.Clear();
        spots.AddRange(kept);
    }

    /// <summary>Sixteen points around the disc's edge (and halfway in) on the same part, facing the same way.</summary>
    private static bool WholeDisc(LiveryMap map, int x, int y, float r, Vector3 facing)
    {
        int size = map.Size;
        ushort part = map.Part[y * size + x];
        foreach (float f in new[] { 0.5f, 0.95f })
            for (int k = 0; k < 16; k++)
            {
                float a = k * Mathf.PI / 8f;
                int xx = x + Mathf.RoundToInt(Mathf.Cos(a) * r * f), yy = y + Mathf.RoundToInt(Mathf.Sin(a) * r * f);
                if (xx < 0 || yy < 0 || xx >= size || yy >= size) return false;
                int j = yy * size + xx;
                if (map.Part[j] != part || Vector3.Dot(map.Normal[j], facing) < 0.6f) return false;
            }
        return true;
    }

    private static float TexelsPerMetre(LiveryMap map, int x, int y)
    {
        int size = map.Size, i = y * size + x;
        float sum = 0f; int k = 0;
        for (int d = 1; d <= 4; d++)
            foreach (var (dx, dy) in new[] { (d, 0), (-d, 0), (0, d), (0, -d) })
            {
                int xx = x + dx, yy = y + dy;
                if (xx < 0 || yy < 0 || xx >= size || yy >= size) continue;
                int j = yy * size + xx;
                if (map.Part[j] != map.Part[i]) continue;
                float m = (map.Position[j] - map.Position[i]).magnitude;
                if (m > 1e-4f) { sum += d / m; k++; }
            }
        return k > 0 ? sum / k : 0f;
    }

    /// <summary>
    /// Paints the emblem (RGBA, emblemSize square) into the livery at each spot, on that spot's own part only. Its up
    /// points forward on a wing, up on the fuselage and fins; mirrored where the texture is laid out mirrored.
    /// </summary>
    internal static void Paint(Color32[] px, LiveryMap map, List<Spot> spots, Color32[] emblem, int emblemSize)
    {
        if (emblem == null || spots == null) return;
        int size = map.Size;
        foreach (var s in spots)
        {
            int c = s.Y * size + s.X;
            if (c < 0 || c >= px.Length || map.Part[c] == 0) continue;
            Vector3 n = map.Normal[c];
            Vector3 up = Mathf.Abs(n.y) > 0.6f ? Vector3.forward : Vector3.up;
            // How the aircraft frame runs across the texture here.
            Vector3 dPdu = Diff(map, s.X, s.Y, 1, 0), dPdv = Diff(map, s.X, s.Y, 0, 1);
            if (dPdu == Vector3.zero || dPdv == Vector3.zero) continue;
            float a = Vector3.Dot(up, dPdu) / dPdu.sqrMagnitude, b = Vector3.Dot(up, dPdv) / dPdv.sqrMagnitude;
            float angle = Mathf.Atan2(b, a) - Mathf.PI * 0.5f;
            bool mirrored = Vector3.Dot(Vector3.Cross(dPdu, dPdv), n) < 0f;
            float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
            // A third larger than the marking it replaces, and the old marking painted out first (its ghost showed
            // through the panel-line detail): the disc takes the colour of the paint around it.
            float R = s.R * 1.3f;
            int r = Mathf.CeilToInt(R);
            ushort part = map.Part[c];
            int rr = 0, rg = 0, rb = 0, rn = 0;
            for (int k = 0; k < 24; k++)
            {
                float ang = k * Mathf.PI / 12f;
                int xx = s.X + Mathf.RoundToInt(Mathf.Cos(ang) * R * 1.08f), yy = s.Y + Mathf.RoundToInt(Mathf.Sin(ang) * R * 1.08f);
                if (xx < 0 || yy < 0 || xx >= size || yy >= size) continue;
                int j = yy * size + xx;
                if (map.Part[j] != part) continue;
                rr += px[j].r; rg += px[j].g; rb += px[j].b; rn++;
            }
            bool paintOut = rn >= 8;
            var rim = paintOut ? new Color32((byte)(rr / rn), (byte)(rg / rn), (byte)(rb / rn), 255) : default;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    int x = s.X + dx, y = s.Y + dy;
                    if (x < 0 || y < 0 || x >= size || y >= size) continue;
                    int i = y * size + x;
                    if (map.Part[i] != part) continue;
                    if (paintOut && dx * dx + dy * dy <= R * R) px[i] = new Color32(rim.r, rim.g, rim.b, px[i].a);
                    // Into the emblem's frame: rotate so its up runs along "up", flip if mirrored.
                    float u = (dx * cos + dy * sin) / R, v = (-dx * sin + dy * cos) / R;
                    if (mirrored) u = -u;
                    if (u < -1f || u > 1f || v < -1f || v > 1f) continue;
                    Color32 e = Sample(emblem, emblemSize, (u + 1f) * 0.5f, (v + 1f) * 0.5f);
                    var o = px[i];
                    if (e.a < 128)
                    {
                        // A thin dark outline, so an emblem in the same colour as the paint behind it still reads.
                        Color32 grown = Sample(emblem, emblemSize, (u * 0.93f + 1f) * 0.5f, (v * 0.93f + 1f) * 0.5f);
                        if (grown.a >= 128 && e.a < 64)
                        {
                            px[i] = new Color32((byte)(o.r * 0.25f), (byte)(o.g * 0.25f), (byte)(o.b * 0.25f), o.a);
                            continue;
                        }
                    }
                    if (e.a == 0) continue;
                    float t = e.a / 255f;
                    px[i] = new Color32((byte)(o.r + (e.r - o.r) * t), (byte)(o.g + (e.g - o.g) * t), (byte)(o.b + (e.b - o.b) * t), o.a);
                }
        }
    }

    private static Vector3 Diff(LiveryMap map, int x, int y, int dx, int dy)
    {
        int size = map.Size, i = y * size + x;
        for (int k = 3; k >= 1; k--)
        {
            int xa = x + dx * k, ya = y + dy * k, xb = x - dx * k, yb = y - dy * k;
            if (xa < 0 || ya < 0 || xa >= size || ya >= size || xb < 0 || yb < 0 || xb >= size || yb >= size) continue;
            int a = ya * size + xa, b = yb * size + xb;
            if (map.Part[a] != map.Part[i] || map.Part[b] != map.Part[i]) continue;
            return (map.Position[a] - map.Position[b]) / (2f * k);
        }
        return Vector3.zero;
    }

    private static Color32 Sample(Color32[] img, int size, float u, float v)
    {
        float x = u * (size - 1), y = v * (size - 1);
        int x0 = Mathf.Clamp((int)x, 0, size - 1), y0 = Mathf.Clamp((int)y, 0, size - 1);
        int x1 = Math.Min(x0 + 1, size - 1), y1 = Math.Min(y0 + 1, size - 1);
        float fx = x - x0, fy = y - y0;
        Color c = Color.Lerp(Color.Lerp(img[y0 * size + x0], img[y0 * size + x1], fx), Color.Lerp(img[y1 * size + x0], img[y1 * size + x1], fx), fy);
        return c;
    }

    // ---- mip levels off the main thread ---------------------------------------------------------------

    /// <summary>The full mip chain (level 0 first) by 2x2 averaging, so the main thread only uploads.</summary>
    internal static List<Color32[]> Mips(Color32[] level0, int size)
    {
        var levels = new List<Color32[]> { level0 };
        var cur = level0;
        int s = size;
        while (s > 1)
        {
            int ns = s / 2;
            var next = new Color32[ns * ns];
            for (int y = 0; y < ns; y++)
                for (int x = 0; x < ns; x++)
                {
                    Color32 a = cur[(2 * y) * s + 2 * x], b = cur[(2 * y) * s + 2 * x + 1], c = cur[(2 * y + 1) * s + 2 * x], d = cur[(2 * y + 1) * s + 2 * x + 1];
                    next[y * ns + x] = new Color32((byte)((a.r + b.r + c.r + d.r) >> 2), (byte)((a.g + b.g + c.g + d.g) >> 2), (byte)((a.b + b.b + c.b + d.b) >> 2), (byte)((a.a + b.a + c.a + d.a) >> 2));
                }
            levels.Add(next);
            cur = next;
            s = ns;
        }
        return levels;
    }
}
