using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>A livery design: colours, a pattern and the ace markings to put on, from a seed.</summary>
internal sealed class LiveryStyle
{
    internal enum Pattern { None, Splinter, Blotch, Digital }

    public string Name;
    public bool Bold;
    public Color Base, Belly, Accent, Accent2, Dark;
    public Pattern Camo;
    public Color[] CamoColours = Array.Empty<Color>();
    public float CamoScale = 3f;
    public bool Countershade, FinColour, FinBands, Wingtips, NoseBand, NoseCone, Spine, Chevrons, AntiGlare, TwoToneSplit;
    public int Seed;
    public int Planes = 7;       // splinter: how many cuts

    private static Color Hex(string h) => ColorUtility.TryParseHtmlString(h, out var c) ? c : Color.grey;

    private static readonly Color[] Greys = { Hex("#5d6670"), Hex("#7b858e"), Hex("#9aa3ab"), Hex("#454c54") };
    private static readonly Color[][] RealCamos =
    {
        new[] { Hex("#6f7850"), Hex("#3c4230"), Hex("#9a9468") },              // woodland olive
        new[] { Hex("#c2a374"), Hex("#7f6040"), Hex("#e0cfa6") },              // desert
        new[] { Hex("#e4e8ea"), Hex("#98a2aa"), Hex("#5c6770") },              // arctic
        new[] { Hex("#40608a"), Hex("#22324a"), Hex("#7092b8") },              // naval blue
        new[] { Hex("#5f6874"), Hex("#30363e"), Hex("#8d97a1") },              // urban grey
    };

    // Families for the aggressors: three tones each.
    private static readonly Color[][] Families =
    {
        new[] { Hex("#5b7fa6"), Hex("#2e4766"), Hex("#93aec6") },              // blues
        new[] { Hex("#a98c62"), Hex("#6a4f35"), Hex("#d3c09a") },              // sand and brown
        new[] { Hex("#5f7a5a"), Hex("#34452f"), Hex("#9db08e") },              // greens
        new[] { Hex("#6d747c"), Hex("#33383e"), Hex("#a9b0b6") },              // greys
        new[] { Hex("#4f8088"), Hex("#274a54"), Hex("#a3bfbf") },              // teal
    };

    /// <summary>
    /// A style for a squadron: the one named, or one from the mix in LiveryOptions, by the seed alone. The squadron's
    /// colour is the accent. The tier plays no part: a rival who comes back tougher must look the same. The choice and the details come from separate
    /// streams, so naming the style an unnamed squadron would have got gives the same paint.
    /// </summary>
    internal static LiveryStyle Pick(int seed, Color squadron, string force = null)
    {
        string name = force;
        if (name == null)
        {
            float at = new LiveryRandom(seed, "style").Next() * LiveryOptions.Styles.Sum(x => x.Weight);
            foreach (var x in LiveryOptions.Styles) { name = x.Name; if ((at -= x.Weight) < 0f) break; }
        }
        var rnd = new LiveryRandom(seed, "design");
        var s = new LiveryStyle { Name = name, Seed = seed, Accent = squadron, Dark = Hex("#1b1d21") };
        Color.RGBToHSV(squadron, out float h, out float sat, out float val);
        Color accent2 = Color.HSVToRGB(Mathf.Repeat(h + (rnd.Next() < 0.5 ? 0.5f : 0.12f), 1f), Mathf.Clamp01(sat * 0.9f), Mathf.Max(val, 0.8f));
        s.Accent2 = rnd.Next() < 0.5 ? new Color(0.92f, 0.92f, 0.9f) : accent2;
        var camo = RealCamos[rnd.Next(RealCamos.Length)];
        switch (name)
        {
            case "ace":
                s.Bold = true; s.Base = Hex(rnd.Next() < 0.5 ? "#23262b" : "#33383f"); s.Belly = Hex("#4a5058");
                s.Countershade = true; s.FinColour = true; s.Wingtips = true; s.NoseBand = true; s.Spine = rnd.Next() < 0.6; s.AntiGlare = false;
                break;
            case "split":
                s.Bold = true; s.Base = Color.Lerp(squadron, Color.white, 0.1f); s.Belly = Hex("#2a2d33");
                s.TwoToneSplit = true; s.FinBands = true; s.NoseCone = true; s.Wingtips = rnd.Next() < 0.5;
                break;
            case "racer":
                s.Bold = true; s.Base = Hex("#d8dad8"); s.Belly = Hex("#bfc4c8");
                s.Countershade = true; s.Spine = true; s.Chevrons = true; s.FinColour = true; s.Wingtips = true; s.NoseCone = true;
                break;
            case "boss":
                s.Bold = true; s.Base = Color.Lerp(squadron, Color.black, 0.15f); s.Belly = Color.Lerp(squadron, Color.black, 0.55f);
                s.Countershade = true; s.Chevrons = true; s.FinBands = true; s.NoseCone = true; s.Wingtips = true;
                s.Accent = Hex("#111214"); s.Accent2 = Hex("#d9b44a");
                break;
            case "bold-splinter":
                s.Bold = true; s.Camo = Pattern.Splinter; s.CamoScale = 2.5f;
                s.CamoColours = new[] { Color.Lerp(squadron, Color.black, 0.2f), Hex("#2a2d33"), Color.Lerp(squadron, Color.white, 0.35f) };
                s.Base = s.CamoColours[0]; s.Belly = Hex("#3a3f46"); s.Countershade = true; s.FinColour = true; s.NoseCone = true;
                break;
            case "squadron":
                s.Base = Greys[1 + rnd.Next(2)]; s.Belly = Color.Lerp(s.Base, Color.white, 0.3f); s.Countershade = true; s.NoseBand = true;
                if (rnd.Chance(0.4f)) s.FinColour = true; else s.FinBands = true;
                s.Wingtips = rnd.Chance(0.4f); s.AntiGlare = rnd.Chance(0.5f);
                break;
            case "aggressor":
                s.Camo = Pattern.Splinter; s.CamoColours = Families[rnd.Next(Families.Length)]; s.Base = s.CamoColours[0]; s.Belly = Color.Lerp(s.CamoColours[2], Color.white, 0.25f);
                s.Countershade = true; s.FinBands = true; s.Accent2 = s.CamoColours[1]; s.NoseCone = rnd.Chance(0.5f); s.Planes = 5;
                break;
            case "ceremonial":
                s.Bold = true; s.Base = Hex("#d6dadd"); s.Belly = Hex("#c2c8cd"); s.Accent2 = Hex("#d9b44a");
                s.Countershade = true; s.Spine = true; s.FinBands = true; s.NoseBand = true; s.Wingtips = true;
                break;
            case "air-superiority":
                s.Base = Greys[rnd.Next(2)]; s.Belly = Greys[2]; s.Countershade = true; s.FinBands = rnd.Next() < 0.6; s.AntiGlare = true;
                s.Accent = Color.Lerp(squadron, Greys[0], 0.3f);
                break;
            case "splinter":
                s.Camo = Pattern.Splinter; s.CamoColours = camo; s.CamoScale = 3.5f; s.Base = camo[0]; s.Belly = Greys[2]; s.Countershade = true;
                s.FinBands = rnd.Next() < 0.5; s.AntiGlare = true;
                break;
            case "blotch":
                s.Camo = Pattern.Blotch; s.CamoColours = camo; s.CamoScale = 4f; s.Base = camo[0]; s.Belly = Greys[2]; s.Countershade = true; s.AntiGlare = true;
                break;
            default: // digital
                s.Name = "digital"; s.Camo = Pattern.Digital; s.CamoColours = camo; s.CamoScale = 0.5f; s.Base = camo[0]; s.Belly = Greys[2]; s.Countershade = true;
                s.FinBands = rnd.Next() < 0.4;
                break;
        }
        return s;
    }

    /// <summary>The author's own colours in place of the style's.</summary>
    internal void Recolour(Color? primary, Color? secondary, Color? accent)
    {
        if (primary is { } p) { Base = p; if (CamoColours.Length > 0) { CamoColours = (Color[])CamoColours.Clone(); CamoColours[0] = p; } }
        if (secondary is { } b)
        {
            // The second camouflage colour, or, on a plain aircraft, the underside.
            if (CamoColours.Length > 1) { CamoColours = (Color[])CamoColours.Clone(); CamoColours[1] = b; if (CamoColours.Length > 2 && primary != null) CamoColours[2] = Color.Lerp(primary.Value, b, 0.5f); }
            else Belly = b;
        }
        if (primary is { } top && CamoColours.Length > 0) Belly = Color.Lerp(top, Color.white, 0.25f);
        if (accent is { } a) Accent = a;
    }
}

/// <summary>
/// Paints a livery from a livery map (each texel's place on the aircraft) and a detail layer (the original livery's
/// panel lines and weathering). Pure arithmetic on arrays: runs on a worker thread.
/// </summary>
internal static class LiveryPaint
{
    /// <summary>
    /// The original livery's small-scale light and dark (panel lines, rivets, grime) as a multiplier around 1, from
    /// its brightness divided by a blurred copy: large shapes (its own camouflage) mostly drop out. One byte
    /// a texel: 128 is no change, 255 steps to the whole.
    /// </summary>
    internal static byte[] Detail(Color32[] baseLivery, int size)
    {
        int n = size * size;
        var lum = new float[n];
        for (int i = 0; i < n; i++) lum[i] = (0.3f * baseLivery[i].r + 0.59f * baseLivery[i].g + 0.11f * baseLivery[i].b) / 255f + 0.02f;
        // A wide blur and half strength: panel lines stay, the old livery's own pattern (the Revoker's digital
        // camouflage showed through as blocks) fades out.
        var blur = BoxBlur(lum, size, Mathf.Max(4, size / 48));
        var detail = new byte[n];
        for (int i = 0; i < n; i++) detail[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(128f + (Mathf.Clamp(lum[i] / blur[i], 0.55f, 1.35f) - 1f) * 0.6f * 255f), 0, 255);
        return detail;
    }

    private static float[] BoxBlur(float[] src, int size, int r)
    {
        var tmp = new float[src.Length];
        var dst = new float[src.Length];
        for (int y = 0; y < size; y++)
        {
            float acc = 0f; int count = 0;
            for (int x = -r; x <= r; x++) if (x >= 0 && x < size) { acc += src[y * size + x]; count++; }
            for (int x = 0; x < size; x++)
            {
                tmp[y * size + x] = acc / count;
                int add = x + r + 1, rem = x - r;
                if (add < size) { acc += src[y * size + add]; count++; }
                if (rem >= 0) { acc -= src[y * size + rem]; count--; }
            }
        }
        for (int x = 0; x < size; x++)
        {
            float acc = 0f; int count = 0;
            for (int y = -r; y <= r; y++) if (y >= 0 && y < size) { acc += tmp[y * size + x]; count++; }
            for (int y = 0; y < size; y++)
            {
                dst[y * size + x] = acc / count;
                int add = y + r + 1, rem = y - r;
                if (add < size) { acc += tmp[add * size + x]; count++; }
                if (rem >= 0) { acc -= tmp[rem * size + x]; count--; }
            }
        }
        return dst;
    }

    // ---- noise -------------------------------------------------------------------------------------------

    private static float Hash(int x, int y, int z, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + z * 2147483647 + seed * 144665);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xffffff) / 16777216f;
        }
    }

    private static float ValueNoise(Vector3 p, int seed)
    {
        int x0 = Mathf.FloorToInt(p.x), y0 = Mathf.FloorToInt(p.y), z0 = Mathf.FloorToInt(p.z);
        float fx = p.x - x0, fy = p.y - y0, fz = p.z - z0;
        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy); fz = fz * fz * (3f - 2f * fz);
        float Lerp3(int dx, int dy) => Mathf.Lerp(Hash(x0 + dx, y0 + dy, z0, seed), Hash(x0 + dx, y0 + dy, z0 + 1, seed), fz);
        return Mathf.Lerp(Mathf.Lerp(Lerp3(0, 0), Lerp3(1, 0), fx), Mathf.Lerp(Lerp3(0, 1), Lerp3(1, 1), fx), fy);
    }

    /// <summary>Which camouflage colour this point takes (index into the style's colours).</summary>
    private static int CamoIndex(LiveryStyle s, Vector3 p, Vector3[] splinterDirs, float[] splinterOffsets)
    {
        int k = s.CamoColours.Length;
        switch (s.Camo)
        {
            case LiveryStyle.Pattern.Splinter:
            {
                // Hard-edged polygons: a handful of planes cut the aircraft; each cell gets a colour.
                int code = 0;
                for (int i = 0; i < splinterDirs.Length; i++)
                    if (Vector3.Dot(p, splinterDirs[i]) > splinterOffsets[i]) code |= 1 << i;
                return (int)(Hash(code, 7, 3, s.Seed) * k) % k;
            }
            case LiveryStyle.Pattern.Blotch:
            {
                float v = ValueNoise(p / s.CamoScale, s.Seed) * 0.7f + ValueNoise(p / (s.CamoScale * 0.4f), s.Seed + 9) * 0.3f;
                return v < 0.42f ? 0 : v < 0.62f ? 1 : 2 % k;
            }
            case LiveryStyle.Pattern.Digital:
            {
                Vector3 q = new Vector3(Mathf.Floor(p.x / s.CamoScale), Mathf.Floor(p.y / s.CamoScale), Mathf.Floor(p.z / s.CamoScale)) * s.CamoScale;
                float v = ValueNoise(q / (s.CamoScale * 5f), s.Seed) * 0.75f + Hash((int)(q.x * 7), (int)(q.y * 7), (int)(q.z * 7), s.Seed) * 0.25f;
                return v < 0.4f ? 0 : v < 0.62f ? 1 : 2 % k;
            }
        }
        return 0;
    }

    // ---- the painting --------------------------------------------------------------------------------------

    /// <summary>
    /// The finished livery: paint by place on the aircraft, times the original's detail. Texels the map does not
    /// cover stay grey. Patterns use the distance from the centreline (mirrored areas match both sides);
    /// top-versus-belly effects stay off texels the model shares between top and bottom.
    /// </summary>
    internal static Color32[] Paint(LiverySurface surface, byte[] detail, int size, LiveryStyle s, float finLow, float finHigh, float bandAt)
    {
        int n = size * size;
        var px = new Color32[n];
        var covered = new bool[n];
        Bounds b = surface.Bounds;
        float halfSpan = Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x), 0.5f);
        float zMin = b.min.z, zMax = b.max.z, len = Mathf.Max(zMax - zMin, 1f);
        float yMid = b.center.y;
        var rnd = new LiveryRandom(s.Seed, "pattern");
        var dirs = new Vector3[s.Planes];
        var offs = new float[s.Planes];
        for (int i = 0; i < dirs.Length; i++)
        {
            dirs[i] = new Vector3(rnd.Next() - 0.5f, (rnd.Next() - 0.5f) * 0.6f, rnd.Next() - 0.5f).normalized;
            offs[i] = (rnd.Next() - 0.5f) * len * 0.7f;
        }
        float chevronPitch = len * 0.11f;

        // Strip by strip: the whole map at once would take over a hundred megabytes.
        const int rows = 128;
        System.Threading.Tasks.Parallel.For(0, (size + rows - 1) / rows, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 3 }, () => (LiveryMap)null, (strip, _, map) =>
        {
        int start = strip * rows * size;
        map = LiveryMap.Strip(surface, size, strip * rows, Mathf.Min(rows, size - strip * rows), map);
        for (int i = 0; i < map.Rows * size; i++)
        {
            if (!map.Covered[i])
            {
                // Nothing of the bare aircraft is painted from here, but a turret or a pod it is fitted with may be.
                Color rest = s.Base * (detail != null ? 1f + (detail[start + i] - 128) / 255f : 1f);
                rest.a = 1f;
                px[start + i] = rest;
                continue;
            }
            covered[start + i] = true;
            Vector3 p = map.Position[i], nrm = map.Normal[i];
            Vector3 sym = new Vector3(Mathf.Abs(p.x), p.y, p.z); // the same on both sides
            bool shared = (map.Shared[i] & LiveryMap.SharedTopBottom) != 0;
            bool isFin = map.Region[i] == LiverySurface.Region.Fin;
            float t = (p.z - zMin) / len; // 0 tail .. 1 nose
            float ax = sym.x / halfSpan;  // 0 centreline .. 1 wingtip

            // Base and camouflage.
            Color c = s.Base;
            if (s.Camo != LiveryStyle.Pattern.None && s.CamoColours.Length > 0) c = s.CamoColours[CamoIndex(s, sym, dirs, offs)];
            // Lighter belly, blended over the sides (not on texels shared with the top).
            if (s.Countershade && !shared)
            {
                float belly = Mathf.InverseLerp(-0.05f, -0.55f, nrm.y);
                c = Color.Lerp(c, s.Belly, belly);
            }
            // Two-tone split: a raked line down the sides, the lower part dark.
            if (s.TwoToneSplit && !shared)
            {
                // Raked from low at the nose to high at the tail, so the dark lower half reads from the side.
                float line = yMid + 0.25f * (b.max.y - b.min.y) - (t - 0.5f) * 0.35f * (b.max.y - b.min.y);
                if (p.y < line && nrm.y < 0.5f || nrm.y < -0.2f) c = s.Belly;
            }

            // Ace markings.
            if (s.Spine && nrm.y > 0.55f && sym.x < Mathf.Max(0.18f, halfSpan * 0.035f) && t > 0.15f && t < 0.85f && !isFin) c = s.Accent;
            if (s.Chevrons && nrm.y > 0.4f && ax > 0.12f && !isFin)
            {
                float u = (p.z - zMin + sym.x * 0.9f) / chevronPitch;
                if (Mathf.Repeat(u, 2.2f) < 0.35f && t < 0.75f) c = s.Accent2;
            }
            if (s.Wingtips && ax > 0.86f && Mathf.Abs(nrm.y) > 0.25f) c = s.Accent;
            if (isFin)
            {
                if (s.FinColour) c = s.Accent;
                if (s.FinBands)
                {
                    float top = Mathf.InverseLerp(finLow, finHigh, p.y);
                    if (top > 0.8f) c = s.Accent;
                    else if (top > 0.72f) c = s.Accent2;
                }
            }
            if (s.NoseBand && Mathf.Abs(t - bandAt) < 0.02f && !(map.Region[i] == LiverySurface.Region.Wing && ax > 0.3f)) c = s.Accent;
            if (s.NoseCone && t > 0.94f) c = s.Accent2 == default ? s.Accent : s.Accent2;
            if (s.AntiGlare && t > 0.78f && t < 0.93f && nrm.y > 0.6f && sym.x < halfSpan * 0.06f) c = s.Dark;

            // The original's panel lines and grime.
            if (detail != null) c *= 1f + (detail[start + i] - 128) / 255f;
            px[start + i] = new Color32((byte)Mathf.Clamp(c.r * 255f, 0f, 255f), (byte)Mathf.Clamp(c.g * 255f, 0f, 255f), (byte)Mathf.Clamp(c.b * 255f, 0f, 255f), 255);
        }
        return map;
        }, _ => { });
        LiveryMap.Dilate(px, covered, size, 3);
        return px;
    }
}
