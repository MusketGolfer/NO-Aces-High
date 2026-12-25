using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

internal enum EmblemShape
{
    Match,
    Roundel,
    Shield,
    Pennant,
    Arrowhead,
    Wings,
    Crescent,
    Diamond,
    Hexagon,
    Delta,
    Cross,
    Sunburst,
    Tab,
    Bolt,
    Spade,
    Star,
    Octagon,
    Gear,
    Chevron,
    Laurel,
    Skull,
    Compass,
    Banner,
    Aviator,
    Propeller,
    Reticle,
    Dagger,
    Comet,
    Anchor,
    /// <summary>Put together from parts (CrestDesign).</summary>
    Composed,
}

/// <summary>A squadron emblem: one texture, or a frame sequence played at a fixed rate.</summary>
internal sealed class Emblem
{
    public Texture2D[] Frames;
    public float Fps = 12f;
    public bool Generated;

    public Texture2D FrameAt(float seconds)
    {
        if (Frames == null || Frames.Length == 0) return null;
        if (Frames.Length == 1) return Frames[0];
        int i = Mathf.FloorToInt(Mathf.Max(0f, seconds) * Fps) % Frames.Length;
        return Frames[i];
    }

    /// <summary>Loads the squadron's emblem file or frame folder; null if it has none or it fails.</summary>
    internal static Emblem Load(SquadronDef def)
    {
        if (string.IsNullOrWhiteSpace(def.Emblem) || string.IsNullOrEmpty(def.Folder)) return null;
        string path = Path.Combine(def.Folder, def.EmblemFile);
        try
        {
            if (Directory.Exists(path))
            {
                var files = Directory.GetFiles(path, "*.png").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                var frames = files.Select(LoadPng).Where(t => t != null).ToArray();
                if (frames.Length == 0)
                {
                    Plugin.Log.LogWarning($"Squadron '{def.Squadron}': no PNG frames in {path}.");
                    return null;
                }
                return new Emblem { Frames = frames, Fps = Mathf.Clamp(def.EmblemFps ?? 12f, 1f, 60f) };
            }
            if (File.Exists(path))
            {
                if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
                {
                    Plugin.Log.LogWarning(path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
                        ? $"Squadron '{def.Squadron}': emblem '{def.Emblem}' is WebP, which the game cannot decode; save it as PNG instead."
                        : $"Squadron '{def.Squadron}': emblem '{def.Emblem}' is not a PNG/JPG or frame folder (video emblems are not supported yet).");
                    return null;
                }
                var tex = LoadPng(path);
                return tex == null ? null : new Emblem { Frames = new[] { tex } };
            }
            Plugin.Log.LogWarning($"Squadron '{def.Squadron}': emblem '{path}' not found.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Squadron '{def.Squadron}': emblem failed to load: {ex.Message}");
        }
        return null;
    }

    private static Texture2D LoadPng(string file)
    {
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true) { name = Path.GetFileName(file) };
        if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(file), markNonReadable: true))
        {
            UnityEngine.Object.Destroy(tex);
            return null;
        }
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Trilinear;
        tex.mipMapBias = SharpBias;
        UnityEngine.Object.DontDestroyOnLoad(tex);
        return tex;
    }

    /// <summary>Drawn smaller than its size, an emblem picks a slightly sharper mip level than the default.</summary>
    private const float SharpBias = -0.5f;

    /// <summary>Size of a generated emblem once its sharp version is painted (the cards draw them up to ~56% of the screen height).</summary>
    private const int SharpSize = 1024;

    private static readonly List<(Emblem emblem, System.Threading.Tasks.Task<Color32[]> job, string name, int size)> Painting = new();

    /// <summary>Called every frame: swaps in sharp emblems painted in the background.</summary>
    internal static void Tick()
    {
        for (int i = Painting.Count - 1; i >= 0; i--)
        {
            var (emblem, job, name, size) = Painting[i];
            if (!job.IsCompleted) continue;
            Painting.RemoveAt(i);
            if (job.IsFaulted || job.Result == null) { Plugin.Log.LogWarning($"Emblem {name}: {size} px version failed: {job.Exception?.GetBaseException().Message}"); continue; }
            // The quick version never replaces a sharp one that finished first.
            if (size < SharpSize && emblem.Frames is { Length: > 0 } now && now[0] != null && now[0].width >= SharpSize) continue;
            try
            {
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true) { name = "emblem:" + name };
                tex.SetPixels32(job.Result);
                tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Trilinear;
                tex.mipMapBias = SharpBias;
                UnityEngine.Object.DontDestroyOnLoad(tex);
                emblem.Frames = new[] { tex }; // earlier versions stay alive for anything still holding them
                Plugin.Log.LogInfo($"Emblem {name}: {size} px version ready.");
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"Emblem {name}: could not upload the sharp version: {ex.Message}"); }
        }
    }

    private static readonly Dictionary<string, Emblem> GeneratedCache = new();

    /// <summary>
    /// A procedural emblem for squadrons without artwork, in the squadron colour. Deterministic per squadron name, so
    /// the same squadron always looks the same.
    /// - Roundel: ring with a chevron or star, optional diamonds.
    /// - Shield: heraldic unit patch with a double gold border, header band and a crescent, sword or chevrons.
    /// - Pennant: a dark square flag with a compass star, swept stripes and an angular blade in the colour.
    /// - Arrowhead: a spearhead with a centre stripe and stacked chevrons.
    /// - Wings: a disc with a star between swept, feathered wings.
    /// - Crescent: a crescent moon cradling a star inside a thin ring.
    /// </summary>
    internal static Emblem Generate(string squadronName, Color colour, EmblemShape shape = EmblemShape.Roundel, Side side = Side.Unknown, LiverySpec look = null)
    {
        if (shape == EmblemShape.Match) shape = EmblemShape.Roundel;
        // A squadron whose look has been settled (saved by the player, or remembered of a rival) has its crest everywhere.
        look ??= LiveryLooks.Known(squadronName);
        CrestDesign crest = null;
        string scheme = null;
        if (look?.Crest != null || shape == EmblemShape.Composed)
        {
            shape = EmblemShape.Composed;
            int Of(string part) => look != null && look.Seeds.TryGetValue(part, out int own) ? own : Seed(squadronName);
            crest = look?.Crest ?? CrestDesign.Of(Of("crest"));
            scheme = look?.CrestColours ?? CrestDesign.SchemeOf(Of("crestColours"));
        }
        string key = squadronName + "|" + ColorUtility.ToHtmlStringRGB(colour) + "|" + shape + "|" + side + (crest != null ? "|" + crest + "|" + scheme : "");
        if (GeneratedCache.TryGetValue(key, out var cached)) return cached;

        // Nothing is painted on the main thread (the 256 px version took over 100 ms there, a stutter at every
        // launch): a clear placeholder at once, then a 256 px version and a sharp 1024 px one from worker threads,
        // each swapped in by Tick as it finishes. The title card comes a second or two after the launch.
        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, mipChain: false) { name = "emblem:" + squadronName + " (painting)" };
        tex.SetPixels32(new Color32[16]);
        tex.Apply(false, true);
        UnityEngine.Object.DontDestroyOnLoad(tex);

        var emblem = new Emblem { Frames = new[] { tex }, Generated = true };
        GeneratedCache[key] = emblem;
        int seed = Seed(squadronName);
        var s = shape; var sd = side; var col = colour;
        Painting.Add((emblem, System.Threading.Tasks.Task.Run(() => crest != null ? crest.Paint(col, scheme, 256) : Paint(seed, col, s, sd, 256)), squadronName, 256));
        Painting.Add((emblem, System.Threading.Tasks.Task.Run(() => crest != null ? crest.Paint(col, scheme, SharpSize) : Paint(seed, col, s, sd, SharpSize)), squadronName, SharpSize));
        return emblem;
    }

    /// <summary>The emblem's pixels (row 0 at the bottom), for a seed, colour, shape and side.</summary>
    internal static Color32[] Paint(int seed, Color colour, EmblemShape shape, Side side, int size)
    {
        if (shape == EmblemShape.Match) shape = EmblemShape.Roundel;
        if (shape == EmblemShape.Composed) return CrestDesign.Of(seed).Paint(colour, CrestDesign.SchemeOf(seed), size);
        var px = new Color32[size * size];
        var painter = new Painter(seed, colour, 2f / size * 1.2f, side);

        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            // Centred coordinates in -1..1, y up.
            var uv = new Vector2((x + 0.5f) / size * 2f - 1f, (y + 0.5f) / size * 2f - 1f);
            px[y * size + x] = shape switch
            {
                EmblemShape.Shield => painter.Shield(uv),
                EmblemShape.Pennant => painter.Pennant(uv),
                EmblemShape.Arrowhead => painter.Arrowhead(uv),
                EmblemShape.Wings => painter.Wings(uv),
                EmblemShape.Crescent => painter.Crescent(uv),
                EmblemShape.Diamond => painter.Diamond(uv),
                EmblemShape.Hexagon => painter.Hexagon(uv),
                EmblemShape.Delta => painter.Delta(uv),
                EmblemShape.Cross => painter.Cross(uv),
                EmblemShape.Sunburst => painter.Sunburst(uv),
                EmblemShape.Tab => painter.Tab(uv),
                EmblemShape.Bolt => painter.BoltRoundel(uv),
                EmblemShape.Spade => painter.Spade(uv),
                EmblemShape.Star => painter.StarBadge(uv),
                EmblemShape.Octagon => painter.Octagon(uv),
                EmblemShape.Gear => painter.Gear(uv),
                EmblemShape.Chevron => painter.Chevron(uv),
                EmblemShape.Laurel => painter.Laurel(uv),
                EmblemShape.Skull => painter.Skull(uv),
                EmblemShape.Compass => painter.Compass(uv),
                EmblemShape.Banner => painter.Banner(uv),
                EmblemShape.Aviator => painter.Aviator(uv),
                EmblemShape.Propeller => painter.Propeller(uv),
                EmblemShape.Reticle => painter.Reticle(uv),
                EmblemShape.Dagger => painter.Dagger(uv),
                EmblemShape.Comet => painter.Comet(uv),
                EmblemShape.Anchor => painter.Anchor(uv),
                _ => painter.Roundel(uv),
            };
        }
        return px;
    }

    /// <summary>Record mode: every shape (rows) with every centre motif (columns) in one PNG.</summary>
    internal static void WriteGallery(string path)
    {
        var shapes = ((EmblemShape[])Enum.GetValues(typeof(EmblemShape))).Where(s => s != EmblemShape.Match).ToArray();
        const int cell = 128, cols = 16;
        var sheet = new Texture2D(cols * cell, shapes.Length * cell, TextureFormat.RGBA32, false);
        var bg = new Color32[cols * cell * shapes.Length * cell];
        for (int i = 0; i < bg.Length; i++) bg[i] = new Color32(30, 34, 42, 255);
        sheet.SetPixels32(bg);
        var colours = new[] { new Color(0.78f, 0.16f, 0.14f), new Color(0.20f, 0.42f, 0.80f), new Color(0.86f, 0.70f, 0.28f), new Color(0.20f, 0.62f, 0.45f) };
        for (int row = 0; row < shapes.Length; row++)
        for (int col = 0; col < cols; col++)
        {
            int seed = (col << 8) | (row * 37 + col * 11) & 0xFF | ((col & 1) << 6) | ((row & 1) << 20);
            var px = Paint(seed, colours[(row + col) % colours.Length], shapes[row], row % 2 == 0 ? Side.BDF : Side.PALA, cell);
            for (int y = 0; y < cell; y++)
            for (int x = 0; x < cell; x++)
            {
                var c = px[y * cell + x];
                if (c.a == 0) continue;
                var under = sheet.GetPixel(col * cell + x, (shapes.Length - 1 - row) * cell + y);
                float a = c.a / 255f;
                sheet.SetPixel(col * cell + x, (shapes.Length - 1 - row) * cell + y, Color.Lerp(under, (Color)c, a));
            }
        }
        sheet.Apply();
        System.IO.File.WriteAllBytes(path, sheet.EncodeToPNG());
        UnityEngine.Object.Destroy(sheet);
    }

    internal static int Seed(string text) => (text ?? "").Aggregate(17, (h, c) => unchecked(h * 31 + c)) & 0x7fffffff;

    /// <summary>Signed-distance shapes composited back to front; each method shades one pixel of one design.</summary>
    internal sealed class Painter
    {
        private readonly int _seed;
        private readonly Color _main, _dark, _gold, _navy;
        private readonly float _edge;
        private static readonly Color White = new(0.96f, 0.96f, 0.96f);
        private static readonly Color Ink = new(0.08f, 0.08f, 0.09f);

        // Built once per emblem.
        private readonly Vector2[] _shield, _shieldInner, _blade, _arrow, _arrowInner, _star5, _star8, _wing;

        public Painter(int seed, Color main, float edge, Side side)
        {
            _seed = seed;
            _main = main;
            _dark = Color.Lerp(main, Color.black, 0.7f);
            _gold = new Color(0.86f, 0.74f, 0.38f);
            // Pennant flag field: BDF navy, PALA dark olive, neutral navy.
            _navy = side == Side.PALA ? new Color(0.20f, 0.22f, 0.12f) : new Color(0.13f, 0.18f, 0.38f);
            _edge = edge;

            _shield = new Vector2[]
            {
                new(-0.74f, 0.88f), new(0.74f, 0.88f), new(0.74f, 0.10f), new(0.64f, -0.36f), new(0.40f, -0.70f),
                new(0f, -0.96f), new(-0.40f, -0.70f), new(-0.64f, -0.36f), new(-0.74f, 0.10f),
            };
            _shieldInner = _shield.Select(v => v * 0.84f + new Vector2(0f, 0.02f)).ToArray();
            _blade = new Vector2[] { new(-0.10f, -0.95f), new(0.92f, 0.38f), new(0.64f, 0.96f), new(0.44f, 0.30f), new(0.12f, -0.02f), new(-0.30f, -0.48f) };
            _arrow = new Vector2[] { new(0f, 0.96f), new(0.62f, -0.44f), new(0f, -0.14f), new(-0.62f, -0.44f) };
            _arrowInner = _arrow.Select(v => v * 0.78f + new Vector2(0f, 0.06f)).ToArray();
            _star5 = Star(5, 1f, 0.42f);
            _star8 = Star(8, 1f, 0.38f);
            _wing = new Vector2[] { new(-0.22f, 0.12f), new(-0.98f, 0.52f), new(-0.90f, 0.30f), new(-0.22f, -0.12f) };
        }

        private bool Bit(int n) => ((_seed >> n) & 1) == 1;

        // ---- designs ----

        public Color Roundel(Vector2 p)
        {
            // A badge: gold bezel with notched ticks, a thin white ring, a domed disc in the squadron colour and a
            // centre motif; optional sash behind the motif and three stars on the bezel.
            float r = p.magnitude;
            Color c = Color.clear;
            c = Over(c, _dark, Cover(r - 0.97f));
            // Bezel and its 24 ticks.
            float bezel = Mathf.Max(r - 0.95f, 0.8f - r);
            c = Over(c, _gold, Cover(bezel));
            float ang = Mathf.Atan2(p.y, p.x);
            float tick = Mathf.Abs(Mathf.Repeat(ang / (Mathf.PI * 2f) * 24f + 0.5f, 1f) - 0.5f) * (Mathf.PI * 2f / 24f) * r - 0.012f;
            c = Over(c, _dark, Cover(Mathf.Max(Mathf.Max(tick, 0.86f - r), r - 0.93f)), 0.85f);
            c = Over(c, _dark, Cover(Mathf.Abs(r - 0.8f) - 0.012f));
            // Domed disc: the colour, lighter toward the upper left.
            float disc = r - 0.77f;
            float light = Mathf.Clamp01(0.5f + Vector2.Dot(p, new Vector2(-0.55f, 0.65f)) * 0.6f);
            Color dome = Color.Lerp(Color.Lerp(_main, _dark, 0.35f), Color.Lerp(_main, Color.white, 0.18f), light);
            c = Over(c, dome, Cover(disc));
            c = Over(c, White, Cover(Mathf.Abs(r - 0.72f) - 0.01f), 0.8f);
            if (Bit(0))
            {
                var q = Rot(p, 35f);
                c = Over(c, _dark, Cover(Mathf.Max(Mathf.Abs(q.y) - 0.13f, disc + 0.05f)), 0.55f);
                c = Over(c, _gold, Cover(Mathf.Max(Mathf.Abs(Mathf.Abs(q.y) - 0.13f) - 0.01f, disc + 0.05f)), 0.8f);
            }
            if (Bit(1))
                for (int k = -1; k <= 1; k++)
                {
                    float a = Mathf.PI * 0.5f + k * 0.42f;
                    var q = p - new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.875f;
                    c = Over(c, White, Cover(Poly(q / 0.065f, _star5) * 0.065f));
                }
            return Motif(c, p, 0.44f, White, _gold);
        }

        public Color Shield(Vector2 p)
        {
            float outer = Poly(p, _shield);
            float inner = Poly(p, _shieldInner);
            Color c = Color.clear;
            c = Over(c, _gold, Cover(outer));
            c = Over(c, Ink, Cover(outer + 0.06f));
            c = Over(c, _gold, Cover(Mathf.Abs(inner) - 0.012f));
            // Header band with five studs.
            c = Over(c, _dark, Cover(Mathf.Max(inner, 0.56f - p.y)));
            c = Over(c, _gold, Cover(Mathf.Max(inner, Mathf.Abs(p.y - 0.56f) - 0.01f)));
            for (int k = -2; k <= 2; k++)
                c = Over(c, _gold, Cover((p - new Vector2(k * 0.2f, 0.69f)).magnitude - 0.035f));

            var m = p - new Vector2(0f, -0.06f);
            switch (_seed % 3)
            {
                case 0: // crescent and star
                    float moon = Mathf.Max(m.magnitude - 0.42f, 0.36f - (m - new Vector2(0.16f, 0.08f)).magnitude);
                    c = Over(c, _gold, Cover(Mathf.Max(moon, inner)));
                    c = Over(c, _main, Cover(Poly((m - new Vector2(0.14f, 0.06f)) / 0.15f, _star5) * 0.15f));
                    break;
                case 1: // sword over a disc
                    c = Over(c, _main, Cover(Mathf.Max(m.magnitude - 0.38f, inner)));
                    c = Over(c, _gold, Cover(Box(m - new Vector2(0f, -0.02f), new Vector2(0.035f, 0.5f))));
                    c = Over(c, _gold, Cover(Box(m - new Vector2(0f, -0.3f), new Vector2(0.16f, 0.03f))));
                    c = Over(c, _gold, Cover(Poly((m - new Vector2(0f, 0.48f)) / 0.07f, _arrow) * 0.07f));
                    break;
                default: // stacked chevrons
                    for (int k = 0; k < 3; k++)
                    {
                        var q = m - new Vector2(0f, 0.22f - k * 0.2f);
                        float chev = Mathf.Abs(Mathf.Abs(q.x) * 0.8f + q.y) - 0.045f;
                        c = Over(c, k == 0 ? _gold : _main, Cover(Mathf.Max(chev, Mathf.Abs(q.x) - 0.42f)));
                    }
                    break;
            }
            return c;
        }

        public Color Pennant(Vector2 p)
        {
            Color c = Color.clear;
            var flag = Rot(p - new Vector2(-0.22f, 0.24f), 4f);
            float sq = Box(flag, new Vector2(0.56f, 0.56f));
            c = Over(c, _navy, Cover(sq), 0.92f);
            c = Over(c, White, Cover(Mathf.Abs(sq) - 0.012f), 0.7f);
            var sc = flag - new Vector2(-0.28f, 0.26f);
            c = Over(c, White, Cover(Poly(sc / 0.2f, _star8) * 0.2f));
            c = Over(c, _main, Cover(sc.magnitude - 0.04f));
            // Swept stripes from lower left to upper right.
            for (int k = 0; k < 4; k++)
            {
                float off = -0.18f + k * 0.14f;
                float d = Seg(p, new Vector2(-0.70f, -0.20f + off), new Vector2(0.20f, 0.52f + off)) - 0.022f;
                c = Over(c, White, Cover(d), 0.9f);
            }
            float blade = Poly(p, _blade);
            c = Over(c, White, Cover(blade - 0.02f), 0.9f);
            c = Over(c, _main, Cover(blade));
            // A darker inner facet gives the blade an edge.
            float facet = Mathf.Max(blade + 0.07f, Vector2.Dot(p - new Vector2(0.4f, 0.2f), new Vector2(-0.79f, 0.61f)));
            c = Over(c, _dark, Cover(facet), 0.45f);
            return c;
        }

        public Color Arrowhead(Vector2 p)
        {
            Color c = Color.clear;
            float a = Poly(p, _arrow);
            float ai = Poly(p, _arrowInner);
            c = Over(c, White, Cover(a));
            c = Over(c, _main, Cover(a + 0.05f));
            c = Over(c, _dark, Cover(ai));
            c = Over(c, _main, Cover(Mathf.Max(Box(p - new Vector2(0f, 0.12f), new Vector2(0.04f, 0.62f)), ai)));
            int chevrons = Bit(3) ? 3 : 2;
            for (int k = 0; k < chevrons; k++)
            {
                var q = p - new Vector2(0f, -0.56f - k * 0.13f);
                float chev = Mathf.Abs(Mathf.Abs(q.x) * 0.5f + q.y) - 0.03f;
                c = Over(c, White, Cover(Mathf.Max(chev, Mathf.Abs(q.x) - 0.3f)));
            }
            return c;
        }

        public Color Wings(Vector2 p)
        {
            Color c = Color.clear;
            var mirrored = new Vector2(-Mathf.Abs(p.x), p.y);
            for (int k = 0; k < 3; k++)
            {
                var q = mirrored + new Vector2(0f, k * 0.17f);
                float scale = 1f - k * 0.14f;
                float w = Poly(new Vector2(q.x / scale, q.y), _wing);
                c = Over(c, Color.Lerp(White, _main, 0.35f * k), Cover(w));
                c = Over(c, _dark, Cover(Mathf.Abs(w) - 0.01f), 0.8f);
            }
            float disc = p.magnitude - 0.3f;
            c = Over(c, _gold, Cover(disc));
            c = Over(c, _main, Cover(disc + 0.045f));
            c = Over(c, White, Cover(Poly(p / 0.19f, Bit(2) ? _star5 : _star8) * 0.19f));
            return c;
        }

        public Color Crescent(Vector2 p)
        {
            Color c = Color.clear;
            float r = p.magnitude;
            c = Over(c, _dark, Cover(r - 0.95f), 0.85f);
            c = Over(c, _gold, Cover(Mathf.Abs(r - 0.9f) - 0.02f));
            var m = Rot(p, Bit(4) ? 20f : -20f);
            float moon = Mathf.Max(m.magnitude - 0.7f, 0.58f - (m - new Vector2(0.3f, 0.12f)).magnitude);
            c = Over(c, _main, Cover(moon));
            c = Over(c, White, Cover(Poly((m - new Vector2(0.28f, 0.1f)) / 0.22f, Bit(5) ? _star5 : _star8) * 0.22f));
            return c;
        }

        // ---- frames with a shared centre motif (eight frames x eight motifs) ----

        // The jet silhouette and the bolt, built once.
        private static readonly Vector2[] JetShape =
        {
            new(0f, 0.95f), new(0.07f, 0.55f), new(0.08f, 0.2f), new(0.62f, -0.18f), new(0.62f, -0.3f), new(0.09f, -0.18f),
            new(0.08f, -0.55f), new(0.28f, -0.72f), new(0.28f, -0.82f), new(0f, -0.74f), new(-0.28f, -0.82f), new(-0.28f, -0.72f),
            new(-0.08f, -0.55f), new(-0.09f, -0.18f), new(-0.62f, -0.3f), new(-0.62f, -0.18f), new(-0.08f, 0.2f), new(-0.07f, 0.55f),
        };
        private static readonly Vector2[] BoltShape =
        {
            new(0.18f, 0.95f), new(-0.42f, 0.02f), new(-0.04f, 0.02f), new(-0.22f, -0.95f), new(0.44f, 0.12f), new(0.06f, 0.12f),
        };

        private static readonly Vector2[] Star4 = Star(4, 1f, 0.28f);
        private static readonly Vector2[] ArrowHead = { new(0f, 0.96f), new(0.62f, -0.44f), new(0f, -0.14f), new(-0.62f, -0.44f) };

        /// <summary>
        /// One of sixteen centre motifs (picked by the seed's bits 8-11), at the given scale, over c. The first eight
        /// keep their old numbers, so squadrons from before 1.5 keep their emblems.
        /// </summary>
        private Color Motif(Color c, Vector2 p, float s, Color ink, Color accent)
        {
            var q = p / s;
            switch ((_seed >> 8) & 15)
            {
                case 8: // crown
                {
                    var crown = new Vector2[] { new(-0.78f, -0.38f), new(-0.78f, 0.58f), new(-0.4f, 0.12f), new(0f, 0.8f), new(0.4f, 0.12f), new(0.78f, 0.58f), new(0.78f, -0.38f) };
                    c = Over(c, ink, Cover(Poly(q, crown) * s));
                    c = Over(c, accent, Cover(Box(q - new Vector2(0f, -0.5f), new Vector2(0.82f, 0.16f)) * s));
                    for (int k = -1; k <= 1; k++)
                        c = Over(c, accent, Cover(((q - new Vector2(k * 0.78f, k == 0 ? 0.88f : 0.66f)).magnitude - 0.11f) * s));
                    return c;
                }
                case 9: // flame
                {
                    float outer = Mathf.Min((q - new Vector2(0f, -0.32f)).magnitude - 0.56f, Poly(q, new Vector2[] { new(0.08f, 0.98f), new(0.52f, -0.2f), new(-0.5f, -0.2f) }));
                    c = Over(c, ink, Cover(outer * s));
                    var iq = (q - new Vector2(0f, -0.42f)) / 0.5f;
                    float inner = Mathf.Min((iq - new Vector2(0f, -0.32f)).magnitude - 0.56f, Poly(iq, new Vector2[] { new(-0.05f, 0.98f), new(0.52f, -0.2f), new(-0.5f, -0.2f) }));
                    return Over(c, accent, Cover(inner * 0.5f * s));
                }
                case 10: // a sheaf of three arrows
                    for (int k = -1; k <= 1; k++)
                    {
                        var v = Rot(q - new Vector2(0f, -0.5f), k * 30f) + new Vector2(0f, -0.5f);
                        c = Over(c, ink, Cover(Box(v - new Vector2(0f, -0.05f), new Vector2(0.06f, 0.72f)) * s));
                        c = Over(c, k == 0 ? accent : ink, Cover(Poly((v - new Vector2(0f, 0.62f)) / 0.32f, ArrowHead) * 0.32f * s));
                    }
                    return c;
                case 11: // eye
                {
                    float lens = Mathf.Max((q - new Vector2(0f, -0.6f)).magnitude - 1.02f, (q - new Vector2(0f, 0.6f)).magnitude - 1.02f);
                    c = Over(c, ink, Cover(lens * s));
                    c = Over(c, accent, Cover((q.magnitude - 0.36f) * s));
                    return Over(c, _dark, Cover((q.magnitude - 0.15f) * s));
                }
                case 12: // three-bladed propeller
                    for (int k = 0; k < 3; k++)
                    {
                        var v = Rot(q, k * 120f + 20f);
                        c = Over(c, ink, Cover(Ellipse(v - new Vector2(0.06f, 0.52f), new Vector2(0.2f, 0.44f)) * s));
                    }
                    return Over(c, accent, Cover((q.magnitude - 0.2f) * s));
                case 13: // crosshair
                {
                    float r = q.magnitude;
                    c = Over(c, ink, Cover((Mathf.Abs(r - 0.62f) - 0.08f) * s));
                    float ticks = Mathf.Min(Box(q - new Vector2(0f, 0f), new Vector2(0.06f, 0.98f)), Box(q, new Vector2(0.98f, 0.06f)));
                    c = Over(c, ink, Cover(Mathf.Max(ticks, 0.3f - Mathf.Max(Mathf.Abs(q.x), Mathf.Abs(q.y))) * s));
                    return Over(c, accent, Cover((r - 0.12f) * s));
                }
                case 14: // skull
                {
                    float head = Mathf.Min((q - new Vector2(0f, 0.16f)).magnitude - 0.66f, Box(q - new Vector2(0f, -0.48f), new Vector2(0.36f, 0.26f)) - 0.04f);
                    c = Over(c, ink, Cover(head * s));
                    for (int sd = -1; sd <= 1; sd += 2)
                        c = Over(c, accent, Cover(((q - new Vector2(sd * 0.26f, 0.08f)).magnitude - 0.17f) * s));
                    c = Over(c, accent, Cover(Poly((q - new Vector2(0f, -0.2f)) / 0.12f, new Vector2[] { new(0f, 1f), new(0.8f, -0.6f), new(-0.8f, -0.6f) }) * 0.12f * s));
                    for (int k = -1; k <= 1; k++)
                        c = Over(c, accent, Cover(Box(q - new Vector2(k * 0.14f, -0.6f), new Vector2(0.025f, 0.14f)) * s));
                    return c;
                }
                case 15: // four-point star
                    c = Over(c, ink, Cover(Poly(q, Star4) * s));
                    return Over(c, accent, Cover(Poly(Rot(q, 45f) / 0.45f, Star4) * 0.45f * s));
                case 0: return Over(c, ink, Cover(Poly(q, _star5) * s));
                case 1: return Over(c, ink, Cover(Poly(q, _star8) * s));
                case 2:
                    for (int k = 0; k < 3; k++)
                    {
                        var v = q - new Vector2(0f, 0.45f - k * 0.45f);
                        float chev = Mathf.Abs(Mathf.Abs(v.x) * 0.8f + v.y) - 0.1f;
                        c = Over(c, k == 0 ? accent : ink, Cover(Mathf.Max(chev, Mathf.Abs(v.x) - 0.85f) * s));
                    }
                    return c;
                case 3: return Over(c, ink, Cover(Poly(q, BoltShape) * s));
                case 4: // crossed swords
                    for (int side = -1; side <= 1; side += 2)
                    {
                        var v = Rot(q, side * 38f);
                        c = Over(c, ink, Cover(Box(v - new Vector2(0f, 0.1f), new Vector2(0.06f, 0.8f)) * s));
                        c = Over(c, accent, Cover(Box(v - new Vector2(0f, -0.52f), new Vector2(0.24f, 0.05f)) * s));
                    }
                    return c;
                case 5: return Over(c, ink, Cover(Poly(q, JetShape) * s));
                case 6:
                {
                    float moon = Mathf.Max(q.magnitude - 0.85f, 0.7f - (q - new Vector2(0.32f, 0.16f)).magnitude);
                    c = Over(c, ink, Cover(moon * s));
                    return Over(c, accent, Cover(Poly((q - new Vector2(0.3f, 0.14f)) / 0.3f, _star5) * 0.3f * s));
                }
                default:
                {
                    float r = q.magnitude;
                    c = Over(c, ink, Cover((Mathf.Abs(r - 0.7f) - 0.12f) * s));
                    return Over(c, accent, Cover((r - 0.28f) * s));
                }
            }
        }

        public Color Diamond(Vector2 p)
        {
            Color c = Color.clear;
            float d = (Mathf.Abs(p.x) / 0.78f + Mathf.Abs(p.y) / 0.96f - 1f) * 0.6f;
            c = Over(c, _gold, Cover(d));
            c = Over(c, _dark, Cover(d + 0.04f));
            float inner = (Mathf.Abs(p.x) / 0.62f + Mathf.Abs(p.y) / 0.78f - 1f) * 0.5f;
            c = Over(c, _main, Cover(Mathf.Abs(inner) - 0.012f));
            if (Bit(6)) c = Over(c, _main, Cover(Mathf.Max(inner, Mathf.Abs(p.y) - 0.06f)), 0.5f);
            return Motif(c, p, 0.4f, White, _gold);
        }

        public Color Hexagon(Vector2 p)
        {
            Color c = Color.clear;
            var a = new Vector2(Mathf.Abs(p.x), Mathf.Abs(p.y));
            float hex = Mathf.Max(a.x * 0.866f + a.y * 0.5f, a.y) - 0.86f;
            c = Over(c, _main, Cover(hex));
            c = Over(c, Ink, Cover(hex + 0.07f));
            c = Over(c, _main, Cover(Mathf.Abs(hex + 0.16f) - 0.012f));
            if (Bit(6))
                for (int k = 0; k < 6; k++)
                {
                    float ang = k * Mathf.PI / 3f;
                    var v = p - new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 0.62f;
                    c = Over(c, _main, Cover(v.magnitude - 0.035f));
                }
            return Motif(c, p, 0.42f, White, _main);
        }

        public Color Delta(Vector2 p)
        {
            Color c = Color.clear;
            var tri = new Vector2[] { new(0f, 0.95f), new(0.86f, -0.6f), new(-0.86f, -0.6f) };
            float t = Poly(p, tri);
            c = Over(c, White, Cover(t));
            c = Over(c, _main, Cover(t + 0.05f));
            c = Over(c, _dark, Cover(Poly(p * 1.22f + new Vector2(0f, 0.08f), tri) / 1.22f));
            if (Bit(6)) c = Over(c, White, Cover(Mathf.Max(Mathf.Abs(p.y + 0.42f) - 0.03f, t + 0.08f)));
            return Motif(c, p - new Vector2(0f, -0.08f), 0.34f, White, _gold);
        }

        public Color Cross(Vector2 p)
        {
            Color c = Color.clear;
            // A cross pattee: four flared arms.
            float best = 9f;
            for (int k = 0; k < 4; k++)
            {
                var v = Rot(p, k * 90f);
                var arm = new Vector2[] { new(0f, 0.12f), new(0.42f, 0.95f), new(-0.42f, 0.95f) };
                best = Mathf.Min(best, Poly(v, arm));
            }
            float body = Mathf.Min(best, p.magnitude - 0.3f);
            c = Over(c, _gold, Cover(body));
            c = Over(c, _dark, Cover(body + 0.05f));
            c = Over(c, _main, Cover(p.magnitude - 0.34f));
            c = Over(c, _gold, Cover(Mathf.Abs(p.magnitude - 0.34f) - 0.014f));
            return Motif(c, p, 0.22f, White, _gold);
        }

        public Color Sunburst(Vector2 p)
        {
            Color c = Color.clear;
            float r = p.magnitude, ang = Mathf.Atan2(p.y, p.x);
            int rays = Bit(6) ? 16 : 12;
            float ray = Mathf.Abs(Mathf.Sin(ang * rays * 0.5f));
            float rayLen = 0.62f + (1f - ray) * 0.34f;
            c = Over(c, _main, Cover((r - rayLen) * 0.6f));
            c = Over(c, _gold, Cover(r - 0.6f));
            c = Over(c, _dark, Cover(r - 0.54f));
            return Motif(c, p, 0.36f, _gold, White);
        }

        public Color Tab(Vector2 p)
        {
            Color c = Color.clear;
            // A rounded rectangle patch with diagonal stripes behind the motif.
            float box = Box(p, new Vector2(0.86f, 0.62f)) - 0.1f;
            c = Over(c, _gold, Cover(box));
            c = Over(c, _dark, Cover(box + 0.05f));
            for (int k = -3; k <= 3; k++)
            {
                float stripe = Mathf.Abs((p.x - p.y * 0.7f) - k * 0.32f) - 0.06f;
                c = Over(c, _main, Cover(Mathf.Max(stripe, box + 0.05f)), 0.55f);
            }
            c = Over(c, _dark, Cover(p.magnitude - 0.42f));
            c = Over(c, _gold, Cover(Mathf.Abs(p.magnitude - 0.42f) - 0.014f));
            return Motif(c, p, 0.3f, White, _main);
        }

        public Color BoltRoundel(Vector2 p)
        {
            Color c = Color.clear;
            float r = p.magnitude;
            c = Over(c, Ink, Cover(r - 0.95f), 0.9f);
            c = Over(c, _main, Cover(Mathf.Abs(r - 0.86f) - 0.04f));
            var b = Rot(p, Bit(6) ? 12f : -12f) / 0.8f;
            c = Over(c, White, Cover(Poly(b, BoltShape) * 0.8f - 0.03f));
            c = Over(c, _main, Cover(Poly(b, BoltShape) * 0.8f));
            // Always a star in the corner, never the motif: a second, smaller bolt beside the big one reads as the
            // SS runes.
            var sq = (p - new Vector2(0.5f, 0.5f)) / 0.17f;
            return Over(c, White, Cover(Poly(sq, _star5) * 0.17f));
        }

        public Color Spade(Vector2 p)
        {
            Color c = Color.clear;
            // Two lobes and a point make the spade; a small foot below.
            var a = new Vector2(Mathf.Abs(p.x), p.y);
            float lobe = (a - new Vector2(0.36f, -0.08f)).magnitude - 0.38f;
            float point = Poly(p, new Vector2[] { new(0f, 0.95f), new(0.66f, 0.05f), new(-0.66f, 0.05f) });
            float foot = Poly(p, new Vector2[] { new(0f, -0.2f), new(0.26f, -0.9f), new(-0.26f, -0.9f) });
            float spade = Mathf.Min(Mathf.Min(lobe, point), foot);
            c = Over(c, _gold, Cover(spade));
            c = Over(c, Ink, Cover(spade + 0.05f));
            return Motif(c, p - new Vector2(0f, 0.12f), 0.32f, _main, _gold);
        }

        // ---- the 1.5 frames ----

        public Color StarBadge(Vector2 p)
        {
            Color c = Color.clear;
            var big = Star(5, 1f, 0.5f);
            float st = Poly((p - new Vector2(0f, -0.04f)) / 0.98f, big) * 0.98f;
            c = Over(c, _gold, Cover(st));
            c = Over(c, _main, Cover(st + 0.05f));
            // Facets: each arm lit on one side.
            float ang = Mathf.Atan2(p.y + 0.04f, p.x) - Mathf.PI * 0.5f;
            float facet = Mathf.Repeat(ang / (Mathf.PI * 2f) * 10f, 2f);
            if (facet < 1f) c = Over(c, _dark, Cover(st + 0.05f), 0.28f);
            float disc = (p - new Vector2(0f, -0.04f)).magnitude - 0.32f;
            c = Over(c, _dark, Cover(disc));
            c = Over(c, _gold, Cover(Mathf.Abs(disc) - 0.014f));
            return Motif(c, p - new Vector2(0f, -0.04f), 0.22f, White, _gold);
        }

        public Color Octagon(Vector2 p)
        {
            Color c = Color.clear;
            var a = new Vector2(Mathf.Abs(p.x), Mathf.Abs(p.y));
            float oct = Mathf.Max(Mathf.Max(a.x, a.y), (a.x + a.y) * 0.7071f) - 0.92f;
            c = Over(c, Ink, Cover(oct));
            c = Over(c, _main, Cover(Mathf.Abs(oct + 0.1f) - 0.04f));
            c = Over(c, _dark, Cover(oct + 0.16f));
            if (Bit(6))
                for (int k = 0; k < 8; k++)
                {
                    float an = (k + 0.5f) * Mathf.PI / 4f;
                    c = Over(c, _gold, Cover((p - new Vector2(Mathf.Cos(an), Mathf.Sin(an)) * 0.84f).magnitude - 0.03f));
                }
            return Motif(c, p, 0.44f, White, _gold);
        }

        public Color Gear(Vector2 p)
        {
            Color c = Color.clear;
            float r = p.magnitude, ang = Mathf.Atan2(p.y, p.x);
            int n = Bit(6) ? 12 : 10;
            float t = Mathf.Repeat(ang / (Mathf.PI * 2f) * n, 1f);
            float side = (Mathf.Abs(t - 0.5f) - 0.24f) * (Mathf.PI * 2f / n) * r;
            float gear = Mathf.Min(r - 0.8f, Mathf.Max(r - 0.96f, side));
            c = Over(c, _gold, Cover(gear));
            c = Over(c, _main, Cover(gear + 0.04f));
            c = Over(c, _dark, Cover(r - 0.66f));
            c = Over(c, _gold, Cover(Mathf.Abs(r - 0.66f) - 0.014f));
            return Motif(c, p, 0.4f, White, _gold);
        }

        public Color Chevron(Vector2 p)
        {
            Color c = Color.clear;
            var chev = new Vector2[] { new(0f, 0.92f), new(0.95f, 0.08f), new(0.95f, -0.4f), new(0f, 0.42f), new(-0.95f, -0.4f), new(-0.95f, 0.08f) };
            float ch = Poly(p, chev);
            c = Over(c, White, Cover(ch));
            c = Over(c, _main, Cover(ch + 0.045f));
            if (Bit(6)) c = Over(c, _dark, Cover(Mathf.Max(ch + 0.045f, Mathf.Abs(Mathf.Abs(p.x) * 0.885f + p.y - 0.67f) - 0.04f)), 0.6f);
            var d = p - new Vector2(0f, -0.4f);
            float disc = d.magnitude - 0.48f;
            c = Over(c, _gold, Cover(disc));
            c = Over(c, _dark, Cover(disc + 0.04f));
            return Motif(c, d, 0.3f, White, _gold);
        }

        public Color Laurel(Vector2 p)
        {
            Color c = Color.clear;
            float r = p.magnitude;
            // Two branches rising from the bottom, open at the top; drawn on the mirrored half.
            var m = new Vector2(Mathf.Abs(p.x), p.y);
            float leaves = 9f;
            for (int i = 0; i < 9; i++)
            {
                float th = (-80f + i * 17f) * Mathf.Deg2Rad;
                float rr = i % 2 == 0 ? 0.8f : 0.74f;
                var v = m - new Vector2(Mathf.Cos(th), Mathf.Sin(th)) * rr;
                v = Rot(v, -(th * Mathf.Rad2Deg + 90f + (i % 2 == 0 ? 28f : -28f)));
                leaves = Mathf.Min(leaves, Ellipse(v, new Vector2(0.06f, 0.15f)));
            }
            float stem = Mathf.Max(Mathf.Abs((m).magnitude - 0.77f) - 0.012f, m.y - 0.6f);
            c = Over(c, _gold, Cover(Mathf.Min(leaves, stem)));
            c = Over(c, _dark, Cover(Mathf.Abs(leaves) - 0.008f), 0.5f);
            float disc = r - 0.6f;
            c = Over(c, _gold, Cover(disc));
            c = Over(c, _main, Cover(disc + 0.04f));
            return Motif(c, p, 0.38f, White, _gold);
        }

        public Color Skull(Vector2 p)
        {
            Color c = Color.clear;
            float r = p.magnitude;
            c = Over(c, Ink, Cover(r - 0.96f), 0.92f);
            c = Over(c, _main, Cover(Mathf.Abs(r - 0.9f) - 0.04f));
            if (Bit(6))
                for (int sd = -1; sd <= 1; sd += 2)
                {
                    var v = Rot(p - new Vector2(0f, -0.12f), sd * 45f);
                    float bone = Mathf.Min(Box(v, new Vector2(0.06f, 0.66f)),
                        Mathf.Min(Mathf.Min((v - new Vector2(0.06f, 0.68f)).magnitude, (v - new Vector2(-0.06f, 0.68f)).magnitude),
                                  Mathf.Min((v - new Vector2(0.06f, -0.68f)).magnitude, (v - new Vector2(-0.06f, -0.68f)).magnitude)) - 0.08f);
                    c = Over(c, White, Cover(bone));
                    c = Over(c, _dark, Cover(Mathf.Abs(bone) - 0.008f), 0.7f);
                }
            float head = Mathf.Min((p - new Vector2(0f, 0.12f)).magnitude - 0.46f, Box(p - new Vector2(0f, -0.3f), new Vector2(0.25f, 0.18f)) - 0.03f);
            c = Over(c, White, Cover(head));
            c = Over(c, _dark, Cover(Mathf.Abs(head) - 0.01f), 0.7f);
            for (int sd = -1; sd <= 1; sd += 2)
                c = Over(c, Ink, Cover(Ellipse(p - new Vector2(sd * 0.18f, 0.06f), new Vector2(0.13f, 0.11f))));
            c = Over(c, Ink, Cover(Poly((p - new Vector2(0f, -0.13f)) / 0.07f, new Vector2[] { new(0f, 1f), new(0.8f, -0.6f), new(-0.8f, -0.6f) }) * 0.07f));
            for (int k = -2; k <= 2; k++)
                c = Over(c, Ink, Cover(Box(p - new Vector2(k * 0.09f, -0.37f), new Vector2(0.012f, 0.09f))), 0.8f);
            // The squadron colour in the eyes.
            for (int sd = -1; sd <= 1; sd += 2)
                c = Over(c, _main, Cover((p - new Vector2(sd * 0.18f, 0.06f)).magnitude - 0.04f));
            return c;
        }

        public Color Compass(Vector2 p)
        {
            Color c = Color.clear;
            float r = p.magnitude;
            c = Over(c, _dark, Cover(r - 0.86f), 0.92f);
            c = Over(c, _gold, Cover(Mathf.Abs(r - 0.86f) - 0.02f));
            c = Over(c, _gold, Cover(Mathf.Abs(r - 0.7f) - 0.008f), 0.7f);
            float minor = Poly(Rot(p, 45f) / 0.72f, Star4) * 0.72f;
            c = Over(c, _main, Cover(minor));
            float major = Poly(p / 0.98f, Star4) * 0.98f;
            c = Over(c, White, Cover(major));
            // Half of each point shaded, as on a chart's compass rose.
            if (p.x * p.y > 0f) c = Over(c, _main, Cover(major + 0.02f), 0.55f);
            c = Over(c, _dark, Cover(r - 0.2f));
            c = Over(c, _gold, Cover(Mathf.Abs(r - 0.2f) - 0.012f));
            return Motif(c, p, 0.13f, White, _gold);
        }

        public Color Banner(Vector2 p)
        {
            Color c = Color.clear;
            var d = p - new Vector2(0f, 0.16f);
            float disc = d.magnitude - 0.7f;
            c = Over(c, _gold, Cover(disc));
            c = Over(c, _main, Cover(disc + 0.045f));
            c = Over(c, _gold, Cover(Mathf.Abs(disc + 0.1f) - 0.01f), 0.8f);
            // A ribbon across the bottom with notched, folded-back tails.
            for (int sd = -1; sd <= 1; sd += 2)
            {
                var tail = new Vector2[] { new(sd * 0.62f, -0.48f), new(sd * 0.98f, -0.48f), new(sd * 0.86f, -0.64f), new(sd * 0.98f, -0.8f), new(sd * 0.62f, -0.8f) };
                float t = Poly(p, tail);
                c = Over(c, Color.Lerp(_gold, Color.black, 0.35f), Cover(t));
            }
            float band = Box(p - new Vector2(0f, -0.56f), new Vector2(0.76f, 0.14f));
            c = Over(c, _gold, Cover(band));
            c = Over(c, _dark, Cover(Mathf.Max(band + 0.03f, Mathf.Abs(p.y + 0.56f) - 0.012f)), 0.6f);
            return Motif(c, d, 0.4f, White, _gold);
        }

        public Color Aviator(Vector2 p)
        {
            Color c = Color.clear;
            var m = new Vector2(-Mathf.Abs(p.x), p.y);
            float wing = 9f;
            for (int k = 0; k < 6; k++)
                wing = Mathf.Min(wing, Seg(m, new Vector2(-0.26f, 0.2f - k * 0.08f), new Vector2(-0.96f + k * 0.09f, 0.52f - k * 0.17f)) - (0.075f - k * 0.004f));
            c = Over(c, Color.Lerp(White, _gold, 0.25f), Cover(wing));
            c = Over(c, _dark, Cover(Mathf.Abs(wing) - 0.01f), 0.75f);
            var s = (p - new Vector2(0f, 0.02f)) / 0.56f;
            float shield = Poly(s, _shield) * 0.56f;
            c = Over(c, _gold, Cover(shield));
            c = Over(c, _main, Cover(shield + 0.04f));
            return Motif(c, p - new Vector2(0f, 0.06f), 0.26f, White, _gold);
        }

        public Color Propeller(Vector2 p)
        {
            Color c = Color.clear;
            float r = p.magnitude;
            c = Over(c, Ink, Cover(r - 0.96f), 0.9f);
            c = Over(c, _main, Cover(Mathf.Abs(r - 0.9f) - 0.03f));
            int n = Bit(6) ? 4 : 3;
            float blades = 9f;
            for (int k = 0; k < n; k++)
            {
                var v = Rot(p, k * 360f / n + 10f);
                blades = Mathf.Min(blades, Ellipse(v - new Vector2(0.05f, 0.47f), new Vector2(0.15f, 0.38f)));
            }
            c = Over(c, White, Cover(blades));
            c = Over(c, _main, Cover(blades + 0.035f));
            // Yellow-tipped blades.
            c = Over(c, _gold, Cover(Mathf.Max(blades + 0.035f, 0.72f - r)));
            float spinner = r - 0.2f;
            c = Over(c, _gold, Cover(spinner));
            float light = Mathf.Clamp01(0.5f + Vector2.Dot(p, new Vector2(-0.6f, 0.6f)) * 2.5f);
            return Over(c, Color.Lerp(_dark, White, light * 0.6f), Cover(spinner + 0.03f), 0.7f);
        }

        public Color Reticle(Vector2 p)
        {
            Color c = Color.clear;
            float r = p.magnitude;
            c = Over(c, _dark, Cover(r - 0.95f), 0.92f);
            c = Over(c, _main, Cover(Mathf.Abs(r - 0.88f) - 0.035f));
            c = Over(c, White, Cover(Mathf.Abs(r - 0.58f) - 0.014f), 0.85f);
            float ticks = Mathf.Min(Box(p, new Vector2(0.025f, 0.84f)), Box(p, new Vector2(0.84f, 0.025f)));
            c = Over(c, White, Cover(Mathf.Max(ticks, 0.38f - Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.y)))));
            for (int k = 0; k < 4; k++)
            {
                var v = Rot(p, k * 90f + 45f) - new Vector2(0f, 0.72f);
                c = Over(c, _main, Cover(Poly(v / 0.09f, new Vector2[] { new(0f, -1f), new(0.8f, 0.6f), new(-0.8f, 0.6f) }) * 0.09f));
            }
            return Motif(c, p, 0.24f, _main, _gold);
        }

        public Color Dagger(Vector2 p)
        {
            Color c = Color.clear;
            float r = p.magnitude;
            c = Over(c, _gold, Cover(Mathf.Abs(r - 0.66f) - 0.11f));
            c = Over(c, _main, Cover(Mathf.Abs(r - 0.66f) - 0.08f));
            c = Over(c, _dark, Cover(r - 0.57f), 0.85f);
            var q = Rot(p, Bit(6) ? 30f : 0f);
            float blade = Poly(q, new Vector2[] { new(0f, -0.97f), new(0.12f, -0.62f), new(0.12f, 0.3f), new(-0.12f, 0.3f), new(-0.12f, -0.62f) });
            c = Over(c, Ink, Cover(blade - 0.03f));
            c = Over(c, White, Cover(blade));
            c = Over(c, Color.Lerp(White, Ink, 0.3f), Cover(Mathf.Max(blade, q.x)));
            float hilt = Mathf.Min(Mathf.Min(Box(q - new Vector2(0f, 0.36f), new Vector2(0.38f, 0.05f)), Box(q - new Vector2(0f, 0.58f), new Vector2(0.055f, 0.18f))),
                (q - new Vector2(0f, 0.82f)).magnitude - 0.08f);
            c = Over(c, Ink, Cover(hilt - 0.03f));
            return Over(c, _gold, Cover(hilt));
        }

        public Color Comet(Vector2 p)
        {
            Color c = Color.clear;
            var head = new Vector2(0.34f, 0.34f);
            for (int k = 0; k < 3; k++)
            {
                float w = 0.34f - k * 0.08f;
                var dir = new Vector2(0.7071f, -0.7071f) * w;
                var tail = new Vector2[] { head + dir, new(-0.94f + k * 0.12f, -0.94f + k * 0.12f), head - dir };
                c = Over(c, k == 0 ? _main : k == 1 ? _gold : White, Cover(Poly(p, tail)), k == 0 ? 0.9f : 1f);
            }
            float h = (p - head).magnitude - 0.4f;
            c = Over(c, White, Cover(h));
            c = Over(c, _main, Cover(h + 0.04f));
            return Motif(c, p - head, 0.24f, White, _gold);
        }

        public Color Anchor(Vector2 p)
        {
            Color c = Color.clear;
            float r = p.magnitude;
            c = Over(c, _gold, Cover(r - 0.96f));
            c = Over(c, _navy, Cover(r - 0.92f));
            c = Over(c, _main, Cover(Mathf.Abs(r - 0.84f) - 0.025f));
            float ring = Mathf.Abs((p - new Vector2(0f, 0.6f)).magnitude - 0.1f) - 0.035f;
            float shank = Box(p - new Vector2(0f, 0.02f), new Vector2(0.05f, 0.5f));
            float stock = Box(p - new Vector2(0f, 0.36f), new Vector2(0.3f, 0.045f)) - 0.01f;
            float arc = Mathf.Max(Mathf.Abs((p - new Vector2(0f, 0.02f)).magnitude - 0.5f) - 0.05f, p.y + 0.08f);
            float flukes = 9f;
            for (int sd = -1; sd <= 1; sd += 2)
                flukes = Mathf.Min(flukes, Poly(p, new Vector2[] { new(sd * 0.36f, -0.3f), new(sd * 0.6f, -0.06f), new(sd * 0.48f, -0.4f) }));
            float anchor = Mathf.Min(Mathf.Min(Mathf.Min(ring, shank), Mathf.Min(stock, arc)), flukes);
            c = Over(c, _main, Cover(anchor - 0.03f));
            return Over(c, White, Cover(anchor));
        }

        // ---- helpers ----

        /// <summary>Approximate signed distance to an axis-aligned ellipse.</summary>
        internal static float Ellipse(Vector2 p, Vector2 radii) =>
            (new Vector2(p.x / radii.x, p.y / radii.y).magnitude - 1f) * Mathf.Min(radii.x, radii.y);

        private float Cover(float sdf) => Mathf.Clamp01(0.5f - sdf / _edge);

        internal static Color Over(Color under, Color over, float alpha, float opacity = 1f)
        {
            alpha *= opacity;
            if (alpha <= 0f) return under;
            float a = alpha + under.a * (1f - alpha);
            if (a <= 0f) return Color.clear;
            Color rgb = (over * alpha + under * under.a * (1f - alpha)) / a;
            rgb.a = a;
            return rgb;
        }

        internal static float Box(Vector2 p, Vector2 half)
        {
            var d = new Vector2(Mathf.Abs(p.x) - half.x, Mathf.Abs(p.y) - half.y);
            return new Vector2(Mathf.Max(d.x, 0f), Mathf.Max(d.y, 0f)).magnitude + Mathf.Min(Mathf.Max(d.x, d.y), 0f);
        }

        internal static float Seg(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 pa = p - a, ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Vector2.Dot(ba, ba));
            return (pa - ba * h).magnitude;
        }

        internal static Vector2 Rot(Vector2 p, float degrees)
        {
            float a = degrees * Mathf.Deg2Rad, cs = Mathf.Cos(a), sn = Mathf.Sin(a);
            return new Vector2(cs * p.x + sn * p.y, -sn * p.x + cs * p.y);
        }

        /// <summary>Signed distance to a closed polygon (negative inside).</summary>
        internal static float Poly(Vector2 p, Vector2[] v)
        {
            float d = Vector2.Dot(p - v[0], p - v[0]);
            float s = 1f;
            for (int i = 0, j = v.Length - 1; i < v.Length; j = i, i++)
            {
                Vector2 e = v[j] - v[i], w = p - v[i];
                Vector2 b = w - e * Mathf.Clamp01(Vector2.Dot(w, e) / Vector2.Dot(e, e));
                d = Mathf.Min(d, Vector2.Dot(b, b));
                bool c1 = p.y >= v[i].y, c2 = p.y < v[j].y, c3 = e.x * w.y > e.y * w.x;
                if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) s = -s;
            }
            return s * Mathf.Sqrt(d);
        }

        internal static Vector2[] Star(int points, float outer, float inner)
        {
            var v = new Vector2[points * 2];
            for (int k = 0; k < v.Length; k++)
            {
                float a = Mathf.PI * 0.5f + k * Mathf.PI / points;
                float r = k % 2 == 0 ? outer : inner;
                v[k] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            }
            return v;
        }
    }
}
