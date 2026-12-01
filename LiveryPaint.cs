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

    /// <summary>
    /// A style for a squadron: about two thirds bold ace schemes (colourful, marked up) and a third realistic
    /// camouflage, from the seed. The squadron colour is the accent; tier 3 leans even bolder.
    /// </summary>
    internal static LiveryStyle Pick(int seed, Color squadron, int tier, string force = null)
    {
        var rnd = new System.Random(seed);
        float boldChance = tier >= 3 ? 0.8f : 0.65f;
        string[] bold = { "ace", "split", "racer", "boss", "bold-splinter" };
        string[] real = { "air-superiority", "splinter", "blotch", "digital" };
        string name = force ?? (rnd.NextDouble() < boldChance ? bold[rnd.Next(bold.Length)] : real[rnd.Next(real.Length)]);
        var s = new LiveryStyle { Name = name, Seed = seed, Accent = squadron, Dark = Hex("#1b1d21") };
        Color.RGBToHSV(squadron, out float h, out float sat, out float val);
        Color accent2 = Color.HSVToRGB(Mathf.Repeat(h + (rnd.NextDouble() < 0.5 ? 0.5f : 0.12f), 1f), Mathf.Clamp01(sat * 0.9f), Mathf.Max(val, 0.8f));
        s.Accent2 = rnd.NextDouble() < 0.5 ? new Color(0.92f, 0.92f, 0.9f) : accent2;
        var camo = RealCamos[rnd.Next(RealCamos.Length)];
        switch (name)
        {
            case "ace":
                s.Bold = true; s.Base = Hex(rnd.NextDouble() < 0.5 ? "#23262b" : "#33383f"); s.Belly = Hex("#4a5058");
                s.Countershade = true; s.FinColour = true; s.Wingtips = true; s.NoseBand = true; s.Spine = rnd.NextDouble() < 0.6; s.AntiGlare = false;
                break;
            case "split":
                s.Bold = true; s.Base = Color.Lerp(squadron, Color.white, 0.1f); s.Belly = Hex("#2a2d33");
                s.TwoToneSplit = true; s.FinBands = true; s.NoseCone = true; s.Wingtips = rnd.NextDouble() < 0.5;
                break;
            case "racer":
                s.Bold = true; s.Base = Hex("#e8e9e6"); s.Belly = Hex("#c9ccce");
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
            case "air-superiority":
                s.Base = Greys[rnd.Next(2)]; s.Belly = Greys[2]; s.Countershade = true; s.FinBands = rnd.NextDouble() < 0.6; s.AntiGlare = true;
                s.Accent = Color.Lerp(squadron, Greys[0], 0.3f);
                break;
            case "splinter":
                s.Camo = Pattern.Splinter; s.CamoColours = camo; s.CamoScale = 3.5f; s.Base = camo[0]; s.Belly = Greys[2]; s.Countershade = true;
                s.FinBands = rnd.NextDouble() < 0.5; s.AntiGlare = true;
                break;
            case "blotch":
                s.Camo = Pattern.Blotch; s.CamoColours = camo; s.CamoScale = 4f; s.Base = camo[0]; s.Belly = Greys[2]; s.Countershade = true; s.AntiGlare = true;
                break;
            default: // digital
                s.Name = "digital"; s.Camo = Pattern.Digital; s.CamoColours = camo; s.CamoScale = 0.5f; s.Base = camo[0]; s.Belly = Greys[2]; s.Countershade = true;
                s.FinBands = rnd.NextDouble() < 0.4;
                break;
        }
        return s;
    }
}

/// <summary>
/// Paints a livery from a livery map (each texel's place on the aircraft) and a detail layer (the original livery's
/// panel lines and weathering). Pure arithmetic on arrays: runs on a worker thread.
/// </summary>
internal static class LiveryPaint
{
    private static readonly string[] FinWords = { "vstab", "vert", "fin", "rudder", "tail" };

    /// <summary>
    /// The original livery's small-scale light and dark (panel lines, rivets, grime) as a multiplier around 1, from
    /// its brightness divided by a blurred copy: large shapes (its own camouflage) mostly drop out.
    /// </summary>
    internal static float[] Detail(Color32[] baseLivery, int size)
    {
        int n = size * size;
        var lum = new float[n];
        for (int i = 0; i < n; i++) lum[i] = (0.3f * baseLivery[i].r + 0.59f * baseLivery[i].g + 0.11f * baseLivery[i].b) / 255f + 0.02f;
        // A wide blur and half strength: panel lines stay, the old livery's own pattern (the Revoker's digital
        // camouflage showed through as blocks) fades out.
        var blur = BoxBlur(lum, size, Mathf.Max(4, size / 48));
        var detail = new float[n];
        for (int i = 0; i < n; i++) detail[i] = 1f + (Mathf.Clamp(lum[i] / blur[i], 0.55f, 1.35f) - 1f) * 0.5f;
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
    /// cover keep the original. Patterns use the distance from the centreline (mirrored areas match both sides);
    /// top-versus-belly effects stay off texels the model shares between top and bottom.
    /// </summary>
    internal static Color32[] Paint(LiveryMap map, Color32[] baseLivery, float[] detail, LiveryStyle s)
    {
        int size = map.Size, n = size * size;
        var px = new Color32[n];
        Bounds b = map.Bounds;
        float halfSpan = Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x), 0.5f);
        float zMin = b.min.z, zMax = b.max.z, len = Mathf.Max(zMax - zMin, 1f);
        float yMid = b.center.y;
        var fin = map.Parts.Select(p => FinWords.Any(w => (p ?? "").ToLowerInvariant().Contains(w))).ToArray();
        var rnd = new System.Random(s.Seed);
        var dirs = new Vector3[7];
        var offs = new float[7];
        for (int i = 0; i < dirs.Length; i++)
        {
            dirs[i] = new Vector3((float)rnd.NextDouble() - 0.5f, ((float)rnd.NextDouble() - 0.5f) * 0.6f, (float)rnd.NextDouble() - 0.5f).normalized;
            offs[i] = ((float)rnd.NextDouble() - 0.5f) * len * 0.7f;
        }
        float chevronPitch = len * 0.11f;

        for (int i = 0; i < n; i++)
        {
            if (map.Part[i] == 0) { px[i] = baseLivery != null ? baseLivery[i] : new Color32(110, 110, 110, 255); continue; }
            Vector3 p = map.Position[i], nrm = map.Normal[i];
            Vector3 sym = new Vector3(Mathf.Abs(p.x), p.y, p.z); // the same on both sides
            bool shared = (map.Shared[i] & LiveryMap.SharedTopBottom) != 0;
            bool isFin = fin[map.Part[i] - 1];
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
                    float top = Mathf.InverseLerp(b.min.y, b.max.y, p.y);
                    if (top > 0.72f) c = s.Accent;
                    else if (top > 0.62f) c = s.Accent2;
                }
            }
            if (s.NoseBand && t > 0.84f && t < 0.88f) c = s.Accent;
            if (s.NoseCone && t > 0.94f) c = s.Accent2 == default ? s.Accent : s.Accent2;
            if (s.AntiGlare && t > 0.78f && t < 0.93f && nrm.y > 0.6f && sym.x < halfSpan * 0.06f) c = s.Dark;

            // The original's panel lines and grime, and a touch of its light and shade.
            float d = detail != null ? detail[i] : 1f;
            Color32 o = baseLivery != null ? baseLivery[i] : new Color32(128, 128, 128, 255);
            float ol = (0.3f * o.r + 0.59f * o.g + 0.11f * o.b) / 255f;
            c *= d * Mathf.Lerp(0.93f, 1.05f, ol);
            px[i] = new Color32((byte)Mathf.Clamp(c.r * 255f, 0f, 255f), (byte)Mathf.Clamp(c.g * 255f, 0f, 255f), (byte)Mathf.Clamp(c.b * 255f, 0f, 255f), o.a);
        }
        LiveryMap.Dilate(px, map.Part, size, 3);
        return px;
    }
}
