using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using P = NOAcesHigh.Emblem.Painter;

namespace NOAcesHigh;

/// <summary>
/// A crest put together from parts: a figure, the field it stands on (or none), a frame round the field and a small
/// device beside the figure. The parts know nothing of each other: a field says where the figure and the device go and how
/// large, a figure is drawn in a square from -1 to 1, and colours are roles (field, figure, second), so more art is one
/// more entry in a list. New parts go at the end, and existing ones keep their look: saved crests name them.
/// </summary>
internal sealed class CrestDesign
{
    internal static readonly string[] Figures = { "wolf", "crown", "serpent", "eclipse", "raptor", "trident", "moth", "lantern",
        // The Armorial: these are masks (ArmorialMask), the first eight are drawn from formulas. New ones go at the end.
        "fenrir", "mooncall", "redhunt", "warg",
        "regent", "interregnum", "paladin", "heir",
        "ouroboros", "adder", "leviathan", "basilisk",
        "totality", "occult", "perihelion", "fallingstar",
        "firebird", "osprey", "strix", "corvid",
        "riptide", "keelhaul", "abyss", "breach",
        "deathwatch", "glasswing", "luna", "vespa",
        "votive", "beacon", "vespers", "reliquary",
        "joust", "armistice", "breachguard", "longbow",
        "hourglass", "requiem", "gallows", "briar",
        "redshift", "parallax", "northbound", "blackout",
        "jackal", "hart", "foxglove", "manta" };
    internal static readonly string[] Fields = { "open", "disc", "triangle", "shield", "slab" };
    internal static readonly string[] Frames = { "plain", "line", "border" };
    internal static readonly string[] Devices = { "bare", "star", "bars", "dots", "crescent", "chevron" };
    internal static readonly string[] Schemes = { "lightOnColour", "colourOnDark", "darkOnLight", "lightOnDark" };

    public string Figure = "wolf", Field = "disc", Frame = "plain", Device = "bare";

    public override string ToString() => string.Join(", ", Figure, Field, Frame, Device);

    /// <summary>What makes two crests look alike from a distance: the colours and the small device do not.</summary>
    internal string Silhouette => Figure + "/" + Field + "/" + Frame;

    internal static CrestDesign Of(int seed)
    {
        var rnd = new LiveryRandom(seed, "crest");
        var d = new CrestDesign { Figure = Figures[rnd.Next(Figures.Length)], Field = Fields[rnd.Next(5)], Frame = Frames[rnd.Next(3)], Device = rnd.Chance(0.4f) ? "bare" : Devices[1 + rnd.Next(5)] };
        return d.Settled();
    }

    internal static string SchemeOf(int seed) => Schemes[new LiveryRandom(seed, "crest colours").Next(4)];

    /// <summary>Drops what does not go together: a frame round nothing, a second light beside the lantern or the eclipse.</summary>
    private CrestDesign Settled()
    {
        if (Field == "open") Frame = "plain";
        if (Figure is "eclipse" or "lantern" or "serpent" && Device is "crescent" or "dots") Device = "bare";
        if (Figure == "trident" && Device is "bars" or "chevron") Device = "star";
        return this;
    }

    /// <summary>"wolf, triangle, line, star", in any order; what is not named is left plain. Null, and why, if a word is unknown.</summary>
    internal static CrestDesign Parse(string text, out string wrong)
    {
        wrong = null;
        var d = new CrestDesign();
        foreach (var raw in (text ?? "").Split(','))
        {
            string w = raw.Trim().ToLowerInvariant();
            if (w == "") continue;
            if (Figures.Contains(w)) d.Figure = w;
            else if (Fields.Contains(w)) d.Field = w;
            else if (Frames.Contains(w)) d.Frame = w;
            else if (Devices.Contains(w)) d.Device = w;
            else { wrong = $"\"{raw.Trim()}\" is not known; use a figure ({string.Join(", ", Figures)}), a field ({string.Join(", ", Fields)}), a frame ({string.Join(", ", Frames)}) and a device ({string.Join(", ", Devices)})."; return null; }
        }
        return d.Settled();
    }

    // ---- drawing --------------------------------------------------------------------------------------------

    /// <summary>The pixels, row 0 at the bottom. Safe on a worker thread.</summary>
    internal Color32[] Paint(Color main, string scheme, int size)
    {
        Color dark = Color.Lerp(main, Color.black, 0.78f), light = new(0.95f, 0.95f, 0.93f), ink = new(0.07f, 0.08f, 0.1f);
        Color.RGBToHSV(main, out float h, out float sat, out float val);
        Color bright = Color.HSVToRGB(h, sat, Mathf.Max(val, 0.8f));
        var (field, figure, second) = scheme switch
        {
            "colourOnDark" => (ink, bright, light),
            "darkOnLight" => (light, ink, Color.Lerp(main, Color.black, 0.1f)),
            "lightOnDark" => (dark, light, bright),
            _ => (Color.Lerp(main, Color.black, 0.12f), light, dark),
        };
        var art = ArmorialMask.Get(Figure);
        if (art != null && size > 0 && size < 128)
        {
            int factor = (191 + size) / size;
            var large = Paint(main, scheme, size * factor);
            return ArmorialMask.Reduce(large, size, factor);
        }
        var px = new Color32[size * size];
        float edge = 2f / size * 1.2f;
        Color32 Pixel(int x, int y) => At(new Vector2((x + 0.5f) / size * 2f - 1f, (y + 0.5f) / size * 2f - 1f), edge, field, figure, second, art);
        // Most of a crest is flat colour. A square whose corners and middle agree is all one colour: no part is finer than one.
        int step = art != null ? size >= 256 && size % 2 == 0 ? 2 : 1 : size >= 1024 ? 8 : size >= 256 ? 2 : 1, n = size / step;
        if (step == 1) { for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) px[y * size + x] = Pixel(x, y); return px; }
        var corner = new Color32[(n + 1) * (n + 1)];
        for (int y = 0; y <= n; y++) for (int x = 0; x <= n; x++) corner[y * (n + 1) + x] = Pixel(x * step, y * step);
        static bool Same(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
        for (int by = 0; by < n; by++)
            for (int bx = 0; bx < n; bx++)
            {
                int k = by * (n + 1) + bx, x0 = bx * step, y0 = by * step;
                var c = corner[k];
                bool flat = Same(c, corner[k + 1]) && Same(c, corner[k + n + 1]) && Same(c, corner[k + n + 2]) && Same(c, Pixel(x0 + step / 2, y0 + step / 2));
                for (int y = y0; y < y0 + step; y++) for (int x = x0; x < x0 + step; x++) px[y * size + x] = flat ? c : Pixel(x, y);
            }
        return px;
    }

    private static readonly Vector2[] Triangle = { new(0f, 0.97f), new(0.97f, -0.74f), new(-0.97f, -0.74f) },
        Kite = { new(-0.8f, 0.95f), new(0.8f, 0.68f), new(0.76f, -0.12f), new(0.42f, -0.62f), new(0.02f, -0.97f), new(-0.42f, -0.66f), new(-0.78f, -0.12f) },
        Slab = { new(-0.6f, 0.95f), new(0.96f, 0.95f), new(0.6f, -0.95f), new(-0.96f, -0.95f) };
    private static readonly Vector2[] Star5 = P.Star(5, 1f, 0.42f);

    private Color At(Vector2 p, float edge, Color field, Color figure, Color second, ArmorialMask.Mask art)
    {
        float Cover(float d) => Mathf.Clamp01(0.5f - d / edge);
        Color c = Color.clear;
        // Where the field puts things: middle and size of the figure, middle and size of the device.
        var (at, scale, spot, small) = Field switch
        {
            "disc" => (new Vector2(0f, Device is "bare" ? 0f : Above ? -0.1f : 0.1f), 0.66f, new Vector2(0f, Above ? 0.72f : -0.73f), 0.15f),
            "triangle" => (new Vector2(0f, Device is "bare" ? -0.2f : -0.28f), Device is "bare" ? 0.5f : 0.44f, new Vector2(0f, 0.4f), 0.15f),
            "shield" => (new Vector2(0f, Device is "bare" ? 0.03f : Above ? -0.08f : 0.14f), 0.56f, Above ? new Vector2(-0.52f, 0.68f) : new Vector2(0f, -0.66f), 0.14f),
            "slab" => (new Vector2(0f, Device is "bare" ? 0f : Above ? -0.12f : 0.12f), 0.64f, Above ? new Vector2(0.62f, 0.74f) : new Vector2(-0.6f, -0.76f), 0.15f),
            _ => (new Vector2(0f, Device is "bare" ? 0f : Above ? -0.14f : 0.14f), 0.82f, new Vector2(0f, Above ? 0.82f : -0.84f), 0.16f),
        };
        float shape = Field switch { "disc" => p.magnitude - 0.96f, "triangle" => P.Poly(p, Triangle), "shield" => P.Poly(p, Kite), "slab" => P.Poly(p, Slab), _ => 9f };
        if (Field != "open")
        {
            c = P.Over(c, Frame == "border" ? figure : field, Cover(shape));
            if (Frame == "border") c = P.Over(c, field, Cover(shape + 0.09f));
            else if (Frame == "line") c = P.Over(c, second, Cover(Mathf.Abs(shape + 0.1f) - 0.026f));
        }
        if (art != null)
        {
            // How far from its middle the figure may reach; the small device needs its corner of the field.
            bool alone = Device == "bare";
            float reach = Field switch { "triangle" => 0.42f, "slab" => alone ? 0.64f : 0.6f, "shield" => alone ? 0.62f : 0.57f, "disc" => alone ? 0.7f : 0.62f, _ => alone ? 0.96f : 0.74f };
            float least = Field switch { "triangle" => 0.38f, "slab" => 0.54f, "shield" => 0.49f, "disc" => 0.6f, _ => alone ? 0.9f : 0.73f };
            if (Field == "triangle") at.y = -0.31f;
            var painted = ArmorialMask.Sample(art.Pixels, (p - at) / Mathf.Max(reach / art.Reach, least) + art.Middle, Field == "open", c, field, figure, second);
            return P.Over(painted, second, Cover(Small((p - spot) / small) * small));
        }
        var q = (p - at) / scale;
        var (body, extra) = Shapes(q);
        float device = Small((p - spot) / small) * small;
        if (Field == "open")
        {
            // No field: a rim in its colour keeps the figure clear of whatever paint it lands on.
            float all = Mathf.Min(Mathf.Min(body, extra) * scale, device);
            c = P.Over(c, field, Cover(all - 0.05f));
        }
        c = P.Over(c, figure, Cover(body * scale));
        if (_cut < 9f) c = P.Over(c, field, Cover(_cut * scale));
        // The second colour keeps a little distance from the figure where the two meet.
        c = P.Over(c, field, Cover((extra - 0.05f) * scale) * (_gap ? 1f : 0f));
        c = P.Over(c, second, Cover(extra * scale));
        return P.Over(c, second, Cover(device));
    }

    private bool Above => Device is "star" or "crescent" or "dots" || Field == "triangle";

    private float Small(Vector2 v)
    {
        switch (Device)
        {
            case "star": return P.Poly(v, Star5);
            case "bars": return Mathf.Min(P.Box(v - new Vector2(0f, 0.4f), new Vector2(1.7f, 0.24f)), P.Box(v - new Vector2(0f, -0.4f), new Vector2(1.1f, 0.24f)));
            case "dots": return new Vector2(Mathf.Abs(Mathf.Abs(v.x) - 0.65f) < Mathf.Abs(v.x) ? Mathf.Abs(v.x) - 1.3f : v.x, v.y).magnitude - 0.42f;
            case "crescent": return Mathf.Max(v.magnitude - 1f, 0.82f - (v - new Vector2(0.42f, 0.22f)).magnitude);
            case "chevron": return Mathf.Max(Mathf.Abs(v.y + Mathf.Abs(v.x) * 0.55f - 0.35f) - 0.3f, Mathf.Abs(v.x) - 1.5f);
            default: return 9f;
        }
    }

    // ---- figures ----------------------------------------------------------------------------------------------

    [ThreadStatic] private static float _cut; // cut out of the figure, in the field's colour
    [ThreadStatic] private static bool _gap;

    // Halves of symmetrical figures reach past the middle, so that no seam shows there.
    private static readonly Vector2[]
        WolfHead = { new(-0.3f, 0.36f), new(0.16f, 0.36f), new(0.34f, 0.5f), new(0.66f, 0.98f), new(0.74f, 0.3f), new(0.95f, -0.08f), new(0.62f, -0.16f), new(0.66f, -0.44f), new(0.34f, -0.44f), new(0.26f, -0.8f), new(0.1f, -0.95f), new(-0.3f, -0.95f) },
        WolfEye = { new(0.16f, -0.02f), new(0.54f, 0.2f), new(0.48f, -0.02f), new(0.28f, -0.1f) }, WolfNose = { new(-0.17f, -0.6f), new(0.17f, -0.6f), new(0f, -0.82f) },
        WolfEar = { new(0.42f, 0.46f), new(0.6f, 0.74f), new(0.62f, 0.34f) },
        Crown = { new(-0.86f, -0.52f), new(-0.94f, 0.42f), new(-0.52f, 0.02f), new(-0.3f, 0.62f), new(0.02f, 0.08f), new(0.24f, 0.36f), new(0.36f, 0.12f), new(0.56f, 0.2f), new(0.66f, -0.06f), new(0.84f, -0.02f), new(0.82f, -0.52f) },
        Blade = { new(-0.1f, 0.62f), new(0.1f, 0.62f), new(0.1f, -0.74f), new(0f, -0.98f), new(-0.1f, -0.74f) },
        SerpentHead = { new(0.36f, 0.4f), new(0.7f, 0.2f), new(0.98f, 0.42f), new(0.62f, 0.62f), new(0.5f, 0.92f), new(0.3f, 0.72f) },
        Tower = { new(-0.2f, -0.52f), new(0.2f, -0.52f), new(0.11f, 0.12f), new(-0.11f, 0.12f) },
        Raptor = { new(-0.3f, 0.3f), new(0.12f, 0.34f), new(0.4f, 0.72f), new(0.98f, 0.9f), new(0.86f, 0.56f), new(0.96f, 0.36f), new(0.74f, 0.24f), new(0.8f, 0.02f), new(0.54f, 0f), new(0.52f, -0.22f), new(0.22f, -0.2f), new(0.2f, -0.5f), new(0.4f, -0.92f), new(0.1f, -0.78f), new(-0.3f, -0.78f) },
        RaptorHead = { new(-0.16f, 0.2f), new(0.18f, 0.2f), new(0.2f, 0.62f), new(0.04f, 0.78f), new(-0.16f, 0.72f), new(-0.42f, 0.5f), new(-0.18f, 0.5f) },
        Barb = { new(-0.17f, 0f), new(0.17f, 0f), new(0f, 0.36f) },
        MothUpper = { new(-0.1f, 0.3f), new(0.12f, 0.34f), new(0.62f, 0.84f), new(0.99f, 0.7f), new(0.86f, 0.1f), new(0.1f, -0.14f), new(-0.1f, -0.14f) },
        MothLower = { new(-0.1f, 0.02f), new(0.72f, 0.0f), new(0.7f, -0.42f), new(0.42f, -0.86f), new(0.3f, -0.46f), new(-0.1f, -0.4f) },
        LanternBody = { new(-0.44f, 0.36f), new(0.44f, 0.36f), new(0.56f, -0.62f), new(-0.56f, -0.62f) }, LanternGlass = { new(-0.31f, 0.24f), new(0.31f, 0.24f), new(0.4f, -0.5f), new(-0.4f, -0.5f) },
        LanternLid = { new(-0.6f, 0.36f), new(0.6f, 0.36f), new(0.24f, 0.66f), new(-0.24f, 0.66f) }, Flame = { new(0.04f, 0.2f), new(0.2f, -0.16f), new(0.1f, -0.42f), new(-0.12f, -0.42f), new(-0.2f, -0.12f) };

    /// <summary>The figure's distance and that of its part in the second colour.</summary>
    private (float body, float extra) Shapes(Vector2 q)
    {
        var a = new Vector2(Mathf.Abs(q.x), q.y);
        _cut = 9f; _gap = false;
        switch (Figure)
        {
            case "crown":
            {
                _gap = true;
                float sword = Mathf.Min(P.Poly(q, Blade), Mathf.Min(P.Box(q - new Vector2(0f, 0.64f), new Vector2(0.34f, 0.07f)), P.Box(q - new Vector2(0f, 0.82f), new Vector2(0.07f, 0.16f))));
                _cut = Mathf.Max(Mathf.Abs(q.y + 0.34f) - 0.035f, Mathf.Abs(q.x) - 0.95f);
                return (P.Poly(q, Crown), sword);
            }
            case "serpent":
            {
                float r = q.magnitude, ang = Mathf.Atan2(q.y, q.x) * Mathf.Rad2Deg; // -180..180
                // Coiled from the head, upper right, over the left and under to a thin tail on the right.
                float along = Mathf.Repeat(ang - 48f, 360f) / 300f, thick = Mathf.Lerp(0.17f, 0.03f, Mathf.Clamp01(along - 0.15f) * 1.1f);
                float coil = along > 1f ? 9f : Mathf.Abs(r - 0.74f) - thick;
                float spine = 9f;
                for (int k = 1; k < 7; k++)
                {
                    float g = (48f + k * 36f) * Mathf.Deg2Rad;
                    var v = P.Rot(q - new Vector2(Mathf.Cos(g), Mathf.Sin(g)) * 0.84f, g * Mathf.Rad2Deg - 90f);
                    spine = Mathf.Min(spine, P.Poly(v / 0.55f, Barb) * 0.55f);
                }
                _cut = (q - new Vector2(0.6f, 0.52f)).magnitude - 0.055f;
                float beacon = Mathf.Min(P.Poly(q, Tower), P.Box(q - new Vector2(0f, 0.22f), new Vector2(0.12f, 0.1f)));
                float beam = Mathf.Max(Mathf.Abs(q.y - 0.22f) - Mathf.Abs(q.x) * 0.26f, Mathf.Max(0.18f - Mathf.Abs(q.x), Mathf.Abs(q.x) - 0.46f));
                return (Mathf.Min(Mathf.Min(coil, spine), P.Poly(q, SerpentHead)), Mathf.Min(beacon, beam));
            }
            case "eclipse":
            {
                float r = q.magnitude, moon = Mathf.Max(r - 0.72f, 0.64f - (q - new Vector2(0.15f, -0.11f)).magnitude), rays = 9f;
                for (int k = 0; k < 7; k++)
                {
                    float g = 48f + k * 30f;
                    var v = P.Rot(q, g - 90f);
                    rays = Mathf.Min(rays, P.Poly(v, k % 2 == 0 ? RayLong : RayShort));
                }
                return (Mathf.Min(moon, rays), P.Poly((q - new Vector2(0.52f, -0.42f)) / 0.3f, FourPoints) * 0.3f);
            }
            case "raptor":
                _cut = (q - new Vector2(-0.06f, 0.6f)).magnitude - 0.055f;
                return (Mathf.Min(P.Poly(a, Raptor), P.Poly(q, RaptorHead)), 9f);
            case "trident":
            {
                float shaft = P.Box(q - new Vector2(0f, -0.12f), new Vector2(0.08f, 0.8f));
                float arms = Mathf.Min(P.Seg(a, new Vector2(0f, -0.08f), new Vector2(0.5f, 0.12f)), P.Seg(a, new Vector2(0.5f, 0.12f), new Vector2(0.5f, 0.6f))) - 0.08f;
                float tips = Mathf.Min(P.Poly(q - new Vector2(0f, 0.62f), Barb), P.Poly(a - new Vector2(0.5f, 0.56f), Barb));
                float wave = Mathf.Max(Mathf.Abs(q.y + 0.56f - 0.09f * Mathf.Sin(q.x * 9f)) - 0.075f, Mathf.Abs(q.x) - 0.82f);
                _gap = true;
                return (Mathf.Min(Mathf.Min(shaft, arms), tips), wave);
            }
            case "moth":
            {
                float wings = Mathf.Min(P.Poly(a, MothUpper), P.Poly(a, MothLower)), body = P.Ellipse(q - new Vector2(0f, -0.02f), new Vector2(0.13f, 0.52f));
                float feelers = P.Seg(a, new Vector2(0.03f, 0.42f), new Vector2(0.24f, 0.86f)) - 0.035f;
                _cut = Mathf.Max(Mathf.Abs(body - 0.045f) - 0.03f, wings);
                return (Mathf.Min(Mathf.Min(wings, body), feelers), Mathf.Min((a - new Vector2(0.64f, 0.44f)).magnitude - 0.15f, (a - new Vector2(0.46f, -0.32f)).magnitude - 0.09f));
            }
            case "lantern":
            {
                float ring = Mathf.Abs((q - new Vector2(0f, 0.78f)).magnitude - 0.15f) - 0.05f, foot = P.Box(q - new Vector2(0f, -0.74f), new Vector2(0.66f, 0.1f));
                _cut = P.Poly(q, LanternGlass);
                return (Mathf.Min(Mathf.Min(P.Poly(q, LanternBody), P.Poly(q, LanternLid)), Mathf.Min(ring, foot)), P.Poly(q, Flame) - 0.03f);
            }
            default: // wolf
                _cut = Mathf.Min(Mathf.Min(P.Poly(a, WolfEye), P.Poly(q, WolfNose)), P.Poly(a, WolfEar));
                return (P.Poly(a, WolfHead), 9f);
        }
    }

    private static readonly Vector2[] RayLong = { new(-0.09f, 0.74f), new(0.09f, 0.74f), new(0f, 0.99f) }, RayShort = { new(-0.09f, 0.74f), new(0.09f, 0.74f), new(0f, 0.88f) };
    private static readonly Vector2[] FourPoints = P.Star(4, 1f, 0.24f);
}
