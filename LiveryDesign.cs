using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NOAcesHigh;

/// <summary>One pilot's marks: what is written on their aircraft.</summary>
internal struct LiveryPilot { public string Callsign; public int Number; public bool Lead; }

/// <summary>A sheet with the crest, some pilots' numbers and a patch of gold; one material draws all of an aircraft's marks.</summary>
internal sealed class LiveryAtlas
{
    public LiveryImage Image;
    public List<Color32[]> Mips;
    public readonly Dictionary<string, (Rect number, Rect callsign)> Cells = new();
}

/// <summary>
/// A squadron's livery on one aircraft type: the painted skin, the places of its marks and the patches they are cut to.
/// Made on a worker thread from plain data; LiveryForge and the studio turn it into textures and meshes.
/// </summary>
internal sealed class LiveryDesign
{
    public LiveryRecipe Recipe;
    public LiverySurface Surface;
    public byte[] Skin;               // the painted livery, packed (LiveryImage.Pack); null: the aircraft's paint is fixed
    private Color32[] _paint;         // while it is being made
    public int SkinSize;
    public readonly List<LiverySpot> EmblemSpots = new(), NumberSpots = new(), CallsignSpots = new();
    public List<LiveryVerdict> Report;
    public readonly List<string> Warnings = new();
    public LiveryPlacement Placement;
    public long PaintMs, PlaceMs;

    private readonly List<LiveryPatch> _emblem = new(), _number = new(), _callsign = new(); // number and callsign: 0..1 across their cell
    private List<LiveryPatch> _cap = new();
    private LiveryImage _crest;
    private Rect _crestShows;
    private RectInt _crestCell;
    private float _callsignAspect = 4f;

    private const int Width = 1024, CrestSize = 496, Inset = 10;
    private int Height => Recipe.Callsigns ? 2048 : 1024;
    private static readonly RectInt GoldCell = new(500, 500, 24, 24);
    private static readonly Color32 Gold = new(222, 172, 58, 255), Light = new(236, 238, 240, 255), Dark = new(26, 29, 34, 255);

    internal static LiveryDesign Build(LiveryAirframe airframe, LiveryRecipe recipe, LiveryImage crest, List<LiveryProfiles.Source> profiles, IEnumerable<string> callsigns)
    {
        var d = new LiveryDesign { Recipe = recipe, _crest = crest };
        d.Surface = airframe.Surface.Without(profiles.Where(p => p.Profile.Exclude != null).SelectMany(p => p.Profile.Exclude));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool fins = d.Surface.FinSpan(out float low, out float high);
        var place = d.Placement = new LiveryPlacement(d.Surface);
        void Warn(string w) { if (!d.Warnings.Contains(w)) d.Warnings.Add(w); }
        if (crest != null)
        {
            d._crestShows = crest.VisibleBounds();
            var shape = LiveryMarkShape.Of(crest, d._crestShows, recipe.Scale);
            int w = shape.Aspect >= 1f ? CrestSize : Mathf.RoundToInt(CrestSize * shape.Aspect), h = shape.Aspect >= 1f ? Mathf.RoundToInt(CrestSize / shape.Aspect) : CrestSize;
            d._crestCell = new RectInt(0, 0, Mathf.Max(w, 32), Mathf.Max(h, 32));
            d.EmblemSpots.AddRange(place.Put("emblem", shape, recipe.EmblemPlacement, recipe.Sides, profiles, Warn));
        }
        // Paint that cannot be changed nearly always has a number of its own, which another would only blur.
        bool ownNumber = d.Surface.FixedPaint && recipe.NumberPlacement.Contains("auto");
        if (recipe.Numbers && ownNumber) place.Report.Add(new LiveryVerdict { Id = "number", Why = "the aircraft's paint is fixed and may have its own number; name a place in the squadron file to have one all the same" });
        else if (recipe.Numbers)
        {
            var shape = new LiveryMarkShape { Aspect = LiveryGlyphs.Aspect(recipe.Write(88)) };
            d.NumberSpots.AddRange(place.Put("number", shape, recipe.NumberPlacement, "both", profiles, Warn));
        }
        if (recipe.Callsigns)
        {
            d._callsignAspect = Mathf.Clamp(callsigns.Select(c => LiveryGlyphs.Aspect(LiveryGlyphs.Clean(c))).DefaultIfEmpty(4f).Max(), 3f, 9f);
            d.CallsignSpots.AddRange(place.Put("callsign", new LiveryMarkShape { Aspect = d._callsignAspect, Usual = 0.2f }, new[] { "auto" }, "both", profiles, Warn));
        }
        d.CutAll();
        if (recipe.LeaderStyle == "goldFinCap" && fins)
            d._cap = LiveryDecals.FinCap(d.Surface, high - Mathf.Min((high - low) * 0.12f, 0.6f), d.Uv(GoldCell).center);
        d.Report = place.Report;
        d.PlaceMs = clock.ElapsedMilliseconds;
        clock.Restart();
        if (airframe.Detail != null)
        {
            // The band round the nose keeps clear of the number: just ahead of it, or behind if the nose is too short.
            float band = 0.86f, tail = d.Surface.Bounds.min.z, len = Mathf.Max(d.Surface.Bounds.size.z, 1f);
            foreach (var n in d.NumberSpots.Where(x => x.Id.StartsWith("nose")))
            {
                float at = (n.Frame.At.z - tail) / len, half = n.Frame.Width * 0.5f / len + 0.03f;
                if (Mathf.Abs(band - at) < half) band = at + half < 0.93f ? at + half : at - half;
            }
            d.SkinSize = airframe.DetailSize;
            var px = LiveryPaint.Paint(d.Surface, airframe.Detail, d.SkinSize, recipe.Style, low, high, band);
            d._paint = px;
            d.Skin = LiveryImage.Pack(new LiveryImage(d.SkinSize, d.SkinSize, px).Mips(), d.SkinSize, d.SkinSize);
        }
        d._inkNumber = d.Ink(d.NumberSpots); d._inkCallsign = d.Ink(d.CallsignSpots);
        d._underCrest = d.EmblemSpots.Count > 0 ? d.Under(d.EmblemSpots[0], out _, out _) : Color.grey;
        d._paint = null;
        d.PaintMs = clock.ElapsedMilliseconds;
        return d;
    }

    private void CutAll()
    {
        _emblem.Clear(); _number.Clear(); _callsign.Clear();
        foreach (var s in EmblemSpots)
        {
            var uv = Uv(_crestCell);
            // "forward": the crest faces the way the aircraft flies. Seen from outside, the nose is to the left on the left side.
            bool noseLeft = s.Frame.Right.z < 0f, right = s.Id.EndsWith("right");
            bool flip = Recipe.Orientation == "mirrored" ? right : Recipe.Orientation == "forward" && noseLeft == (Recipe.Facing == "right");
            if (flip) uv = new Rect(uv.xMax, uv.y, -uv.width, uv.height);
            _emblem.AddRange(Cut(s, uv, _crestCell));
        }
        foreach (var s in NumberSpots) _number.AddRange(Cut(s, new Rect(0f, 0f, 1f, 1f), NumberSize));
        foreach (var s in CallsignSpots) _callsign.AddRange(Cut(s, new Rect(0f, 0f, 1f, 1f), CallsignSize));
    }

    internal IEnumerable<(string mark, LiverySpot spot)> AllSpots() =>
        EmblemSpots.Select(s => ("crest", s)).Concat(NumberSpots.Select(s => ("number", s))).Concat(CallsignSpots.Select(s => ("callsign", s)));

    /// <summary>Puts one mark somewhere else by hand; false if there is no skin there.</summary>
    internal bool Move(string id, LiveryFrame f)
    {
        var s = AllSpots().FirstOrDefault(x => x.spot.Id == id).spot;
        if (s == null || !Placement.Stands(ref f, out int rend)) return false;
        s.Frame = f; s.Rend = rend; s.Source = "moved by hand (not saved) profile";
        CutAll();
        return true;
    }

    private RectInt NumberSize => new(0, 0, 240, Mathf.Clamp(Mathf.RoundToInt(240f / LiveryGlyphs.Aspect(Recipe.Write(88))), 40, 160));
    private RectInt CallsignSize => new(0, 0, 500, Mathf.Clamp(Mathf.RoundToInt(500f / _callsignAspect), 40, 160));

    private Rect Uv(RectInt c) => new(c.x / (float)Width, c.y / (float)Height, c.width / (float)Width, c.height / (float)Height);

    /// <summary>The mark's patches at a spot. Its cell has a rim for the outline, so the frame grows by as much.</summary>
    private List<LiveryPatch> Cut(LiverySpot s, Rect uv, RectInt cell)
    {
        var f = s.Frame;
        f.Width *= cell.width / (float)(cell.width - 2 * Inset);
        f.Height *= cell.height / (float)(cell.height - 2 * Inset);
        return LiveryDecals.Project(Surface, f, uv, new Color32(255, 255, 255, 255), out _, s.Source.Contains("profile"));
    }

    // ---- what the marks look like ------------------------------------------------------------------------------

    /// <summary>The paint under a spot; a middling grey where the aircraft's paint is not ours.</summary>
    internal Color Under(LiverySpot s, out float darkest, out float lightest)
    {
        var f = s.Frame;
        darkest = lightest = 0.52f;
        if (_paint == null) return new Color(0.5f, 0.52f, 0.54f);
        float r = 0f, g = 0f, b = 0f; int n = 0;
        darkest = 1f; lightest = 0f;
        for (int y = -2; y <= 2; y++)
            for (int x = -2; x <= 2; x++)
            {
                Vector3 p = f.At + f.Right * (x * 0.2f * f.Width) + f.Up * (y * 0.2f * f.Height) + f.Normal * 1.2f;
                float t = Surface.Rays.Cast(p, -f.Normal, 0f, 2.4f, out int id);
                if (!Surface.IsSkin(id)) continue;
                var tri = Surface.Skin[id];
                Vector3 q = p - f.Normal * t, e0 = tri.B - tri.A, e1 = tri.C - tri.A, e2 = q - tri.A;
                float d00 = Vector3.Dot(e0, e0), d01 = Vector3.Dot(e0, e1), d11 = Vector3.Dot(e1, e1), d20 = Vector3.Dot(e2, e0), d21 = Vector3.Dot(e2, e1), den = d00 * d11 - d01 * d01;
                if (Mathf.Abs(den) < 1e-12f) continue;
                float v = (d11 * d20 - d01 * d21) / den, w = (d00 * d21 - d01 * d20) / den;
                Vector2 at = tri.A0 * (1f - v - w) + tri.B0 * v + tri.C0 * w;
                int px = Mathf.Clamp((int)(Mathf.Repeat(at.x, 1f) * SkinSize), 0, SkinSize - 1), py = Mathf.Clamp((int)(Mathf.Repeat(at.y, 1f) * SkinSize), 0, SkinSize - 1);
                var c = _paint[py * SkinSize + px];
                r += c.r; g += c.g; b += c.b; n++;
                darkest = Mathf.Min(darkest, Lum(c)); lightest = Mathf.Max(lightest, Lum(c));
            }
        return n == 0 ? new Color(0.5f, 0.52f, 0.54f) : new Color(r / n / 255f, g / n / 255f, b / n / 255f);
    }

    private static float Lum(Color c) => 0.3f * c.r + 0.59f * c.g + 0.11f * c.b;

    private (Color32 ink, Color32 rim, bool outline) _inkNumber, _inkCallsign;
    private Color _underCrest;

    /// <summary>Dark or light lettering, whichever stands out more from the worst of the paint under it; outlined if that is little.</summary>
    private (Color32 ink, Color32 rim, bool outline) Ink(List<LiverySpot> spots)
    {
        if (spots.Count == 0) return (Dark, Light, false);
        Color on = Under(spots[0], out float low, out float high);
        float dark = low - Lum(Dark), light = Lum(Light) - high;
        bool useDark = dark > light;
        Color ink = useDark ? Dark : Light;
        bool rim = Surface.FixedPaint || Recipe.Style.Bold || Mathf.Max(dark, light) < 0.28f;
        return (rim ? ink : Color.Lerp(on, ink, 0.85f), useDark ? Light : Dark, rim);
    }

    /// <summary>Draws a sheet for these pilots (worker thread). Pilots who do not fit are left out.</summary>
    internal LiveryAtlas Draw(IReadOnlyList<LiveryPilot> pilots)
    {
        var a = new LiveryAtlas { Image = new LiveryImage(Width, Height) };
        var img = a.Image;
        for (int y = GoldCell.yMin; y < GoldCell.yMax; y++) for (int x = GoldCell.xMin; x < GoldCell.xMax; x++) img.Px[y * Width + x] = Gold;
        if (_crest != null && EmblemSpots.Count > 0)
        {
            var under = _underCrest;
            // How far the crest as a whole stands out from the paint.
            float lum = 0f, weight = 0f;
            for (int i = 0; i < _crest.Px.Length; i += 7) { var c = _crest.Px[i]; lum += Lum(c) * c.a; weight += c.a; }
            bool faint = weight > 0f && Mathf.Abs(lum / weight - Lum(under)) < 0.16f;
            Func<Color32, Color32> treat = null;
            if (Recipe.Treatment == "subdued")
                treat = c =>
                {
                    // Two steps of tone from the paint itself, by how light the crest is there.
                    float l = Lum(c), dark = Lum(under) > 0.32f ? -1f : 1f;
                    Color t = Color.Lerp(under, dark < 0f ? Color.black : Color.white, 0.12f + 0.42f * (dark < 0f ? 1f - l : l));
                    t.a = c.a / 255f;
                    return t;
                };
            var inner = new RectInt(_crestCell.x + Inset, _crestCell.y + Inset, _crestCell.width - 2 * Inset, _crestCell.height - 2 * Inset);
            img.Draw(_crest, _crestShows, inner, false, treat);
            if (Recipe.Treatment == "contrast" || Recipe.Treatment == "auto" && faint) img.Outline(_crestCell, 5f, Lum(under) > 0.45f ? Dark : Light);
        }
        // Numbers: two rows of cells beside the crest, then rows above it.
        var free = new Queue<Vector2Int>();
        for (int y = 0; y + NumberSize.height <= 496; y += NumberSize.height + 4) { free.Enqueue(new Vector2Int(528, y)); free.Enqueue(new Vector2Int(776, y)); }
        for (int y = 528; y + NumberSize.height <= 1024; y += NumberSize.height + 4) for (int x = 0; x + 240 <= Width; x += 248) free.Enqueue(new Vector2Int(x, y));
        var number = _inkNumber; var letters = _inkCallsign;
        int k = 0;
        foreach (var p in pilots)
        {
            if (a.Cells.ContainsKey(p.Callsign ?? "") || free.Count == 0) continue;
            Rect numberAt = default, sign = default;
            if (NumberSpots.Count > 0)
            {
                var at = free.Dequeue();
                var cell = new RectInt(at.x, at.y, NumberSize.width, NumberSize.height);
                var inner = new RectInt(cell.x + Inset, cell.y + Inset, cell.width - 2 * Inset, cell.height - 2 * Inset);
                // Without a fin to cap, the leader's number is the gold one.
                bool goldNumber = p.Lead && Recipe.LeaderStyle == "goldFinCap" && _cap.Count == 0;
                LiveryGlyphs.Draw(img, inner, Recipe.Write(p.Number), goldNumber ? Gold : number.ink);
                if (goldNumber) img.Outline(cell, 4f, Dark);
                else if (number.outline) img.Outline(cell, 3f, number.rim);
                numberAt = Uv(cell);
            }
            if (CallsignSpots.Count > 0 && 1040 + (k / 2 + 1) * (CallsignSize.height + 4) < Height)
            {
                var cell = new RectInt(k % 2 * 512, 1040 + k / 2 * (CallsignSize.height + 4), CallsignSize.width, CallsignSize.height);
                LiveryGlyphs.Draw(img, new RectInt(cell.x + Inset, cell.y + Inset, cell.width - 2 * Inset, cell.height - 2 * Inset), p.Callsign, letters.ink);
                if (letters.outline) img.Outline(cell, 3f, letters.rim);
                sign = Uv(cell);
            }
            a.Cells[p.Callsign ?? ""] = (numberAt, sign);
            k++;
        }
        a.Mips = img.Mips();
        return a;
    }

    /// <summary>All of one pilot's patches, one per renderer.</summary>
    internal List<LiveryPatch> For(LiveryAtlas atlas, LiveryPilot p)
    {
        IEnumerable<LiveryPatch> all = _emblem;
        if (atlas.Cells.TryGetValue(p.Callsign ?? "", out var cell))
        {
            if (cell.number.width > 0f) all = all.Concat(_number.Select(x => Into(x, cell.number)));
            if (cell.callsign.width > 0f) all = all.Concat(_callsign.Select(x => Into(x, cell.callsign)));
        }
        if (p.Lead) all = all.Concat(_cap);
        return LiveryDecals.Merge(all);
    }

    private static LiveryPatch Into(LiveryPatch p, Rect cell) => new()
    {
        Rend = p.Rend, Vertices = p.Vertices, Normals = p.Normals, Colours = p.Colours, Triangles = p.Triangles, Area = p.Area,
        Uvs = p.Uvs.Select(u => new Vector2(cell.x + u.x * cell.width, cell.y + u.y * cell.height)).ToList(),
    };
}
